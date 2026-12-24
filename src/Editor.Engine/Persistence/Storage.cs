using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Editor.Core;
using static Editor.Core.Rules;

namespace Editor.Persistence;

public sealed record Locations(string Data,string Settings,string State,string Cache)
{
    public static Locations User()
    {
        if(OperatingSystem.IsWindows())
        {
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ImageEditor");
            return Under(root);
        }
        string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string Xdg(string variable,string fallback)
        {
            string? dir=Environment.GetEnvironmentVariable(variable);
            return Path.Combine(!string.IsNullOrWhiteSpace(dir)&&Path.IsPathFullyQualified(dir)?dir:Path.Combine(home,fallback),"image-editor");
        }
        return new(Xdg("XDG_DATA_HOME",".local/share"),Xdg("XDG_CONFIG_HOME",".config"),
            Xdg("XDG_STATE_HOME",".local/state"),Xdg("XDG_CACHE_HOME",".cache"));
    }
    public static Locations Under(string root)=>new(Path.Combine(root,"Data"),Path.Combine(root,"Settings"),Path.Combine(root,"State"),Path.Combine(root,"Cache"));
    public string Drafts=>Path.Combine(Data,"Drafts");
    public string Journal=>Path.Combine(State,"Exports");
}

public static class Storage
{
    public static string Transfer(Stream input,Stream output,long limit,CancellationToken token=default,uint? crc32=null)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer=new byte[65536];long count=0;uint crc=uint.MaxValue;
        while(true)
        {
            token.ThrowIfCancellationRequested();
            int n=input.Read(buffer); if(n==0)break;
            count+=n;
            Require(count<=limit,S.ErrorFileSize);
            if(crc32.HasValue)crc=Rendering.Containers.Crc(crc,buffer.AsSpan(0,n));
            hash.AppendData(buffer,0,n);output.Write(buffer,0,n);
        }
        if(crc32.HasValue)Require(count==limit&&~crc==crc32.Value,S.ErrorIllegalEntry);
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    public static string HashFile(string path)
    {
        using var stream=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    public static byte[] ReadBytes(Stream input, long limit)
    {
        using var copy=new MemoryStream();
        Transfer(input,copy,limit);
        return copy.ToArray();
    }
    public static void ClearPreviews(Locations locations)
    {
        string path=locations.Cache;
        if(!Directory.Exists(path))return;
        Require((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,S.ErrorCacheFolder);
        foreach(string file in Directory.EnumerateFiles(path,"preview-*.tmp"))
        {
            string stem=Path.GetFileNameWithoutExtension(file);
            if(stem.StartsWith("preview-",StringComparison.Ordinal)&&Guid.TryParseExact(stem[8..],"N",out _)&&
                (File.GetAttributes(file)&FileAttributes.ReparsePoint)==0)File.Delete(file);
        }
    }
    public static void TryDelete(string path)
    {
        try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public static void WriteAtomic(string path,byte[] bytes,string? backup=null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        bool created=false;
        try
        {
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created=true;stream.Write(bytes);stream.Flush(true);
            }
            if(File.Exists(path)) File.Replace(tmp,path,backup);
            else File.Move(tmp,path,false);
            created=false;
            LocalPath.FlushParent(path);
        }
        finally {if(created)TryDelete(tmp);}
    }
    public static void WriteJson<T>(string path,T record,string? backup=null)=>WriteAtomic(path,JsonSerializer.SerializeToUtf8Bytes(record,Json),backup);
    public static T ReadJson<T>(string path,long max=16*MiB)
    {
        using var stream=File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(ReadBytes(stream,max),Json)??throw new InvalidDataException(S.ErrorMissingProject);
    }
    public static string PathKey(string path)
    {
        path=Path.GetFullPath(path);
        if(OperatingSystem.IsWindows()) path=path.ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
    }
}

public sealed class ProjectLease : IDisposable
{
    readonly FileStream handle;
    ProjectLease(FileStream stream)=>handle=stream;
    public static ProjectLease? TryOpen(Locations loc,string path)=>Acquire(loc,LocalPath.Resolve(path));
    public static ProjectLease? Acquire(Locations loc,string key)
    {
        string dir=Path.Combine(loc.State,"Locks"); Directory.CreateDirectory(dir);
        try {return new(new FileStream(Path.Combine(dir,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(OperatingSystem.IsWindows()?key.ToUpperInvariant():key)))+".lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None));}
        catch(IOException){return null;}
    }
    public void Dispose()=>handle.Dispose();
}
