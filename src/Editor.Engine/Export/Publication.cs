using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Editor.Core;
using Editor.Persistence;
using Editor.Rendering;
using SkiaSharp;
using static Editor.Core.Rules;

namespace Editor.Export;

public readonly record struct FileIdentity(ulong Device,ulong Index)
{
    [StructLayout(LayoutKind.Sequential)]
    struct NativeInfo
    {
        public uint Attributes,CreateLow,CreateHigh,AccessLow,AccessHigh,WriteLow,WriteHigh,Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }
    [StructLayout(LayoutKind.Explicit,Size=256)]
    struct LinuxStat
    {
        [FieldOffset(0)] public ulong Device;
        [FieldOffset(8)] public ulong Inode;
        [FieldOffset(16)] public ulong Links;
        [FieldOffset(24)] public uint Mode;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file,out NativeInfo info);
    [DllImport("libc",EntryPoint="fstat",SetLastError=true)]
    static extern int Stat(int fd,out LinuxStat stat);
    public static FileIdentity Read(string path,bool singleLink=false)
    {
        using var handle=File.OpenHandle(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        return TryRead(handle,singleLink)??throw new IOException(S.ErrorOwnership);
    }
    public static FileIdentity? TryRead(SafeFileHandle handle,bool singleLink=false)
    {
        if(OperatingSystem.IsWindows()&&GetFileInformationByHandle(handle,out var win))
        {
            Require(!singleLink||win.Links==1,S.ErrorHardLinks);
            return new(win.Volume,((ulong)win.IndexHigh<<32)+win.IndexLow);
        }
        if(OperatingSystem.IsLinux()&&RuntimeInformation.ProcessArchitecture==Architecture.X64&&Stat(handle.DangerousGetHandle().ToInt32(),out var linux)==0)
        {
            Require((linux.Mode&0xf000)==0x8000,S.ErrorRegular);
            Require(!singleLink||linux.Links==1,S.ErrorHardLinks);
            return new(linux.Device,linux.Inode);
        }
        return null;
    }
}

public sealed record FileStamp(FileIdentity Identity,long Bytes,long Ticks,string Sha256)
{
    public static FileStamp Capture(string path)
    {
        var info=new FileInfo(path);
        Require(info.LinkTarget==null&&info.Exists,S.ErrorSymlink);
        Require(info.Length<=600*MiB,S.ErrorLargeExisting);
        using var stream=File.OpenRead(path);
        var identity=FileIdentity.TryRead(stream.SafeFileHandle,true)??throw new IOException(S.ErrorDestination);
        long bytes=stream.Length;
        long time=File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks;
        Require(bytes<=600*MiB,S.ErrorLargeExisting);
        string sha=Storage.Transfer(stream,Stream.Null,600*MiB);
        Require(stream.Length==bytes&&File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks==time&&FileIdentity.Read(path,true)==identity,
            S.ErrorFileChanged);
        return new(identity,bytes,time,sha);
    }
}
// Distinguished from an interrupted/ambiguous publication. This error always
// means the editor still needs a fresh explicit choice from the user.
public sealed class DestinationConflictException(string message):IOException(message);

public sealed record Destination(string Path,FileStamp? Expected)
{
    internal bool IsTransfer {get;init;}
    public static Destination Prepare(string output,bool replace,Locations locations,params string?[] protectedFiles)
    {
        string path=LocalPath.Output(output,locations);
        string key=Storage.PathKey(path);
        bool exists=File.Exists(path);
        foreach(string? original in protectedFiles)
        {
            if(string.IsNullOrEmpty(original))continue;
            Require(key!=Storage.PathKey(original),S.ErrorSourceActive);
            if(File.Exists(original))
            {
                Require(key!=Storage.PathKey(LocalPath.Resolve(original)),S.ErrorAliasName);
                if(exists)Require(FileIdentity.Read(path)!=FileIdentity.Read(original),S.ErrorAlias);
            }
        }
        if(exists&&!replace)throw new DestinationConflictException(S.ErrorExisting);
        return new(path,exists?FileStamp.Capture(path):null);
    }
    public void Protect(Draft draft)
    {
        Require(Expected==null||Expected.Identity!=draft.ImportedId,S.ErrorImported);
    }
    public void CheckUnchanged()
    {
        if(Storage.PathKey(LocalPath.Resolve(Path))!=Storage.PathKey(Path))
            throw new DestinationConflictException(S.ErrorFolderChanged);
        if(Expected==null)
        {
            if(File.Exists(Path)||Directory.Exists(Path)||new FileInfo(Path).LinkTarget!=null)
                throw new DestinationConflictException(S.ErrorAppeared);
        }
        else if(!File.Exists(Path)||Expected!=FileStamp.Capture(Path))
            throw new DestinationConflictException(S.ErrorProjectConflict);
    }
}

public enum Stage { Preparing,Rendering,Encoding,Publishing,Succeeded,Failed,Canceled,Interrupted,Unknown }
public sealed record Receipt(Guid Id,long Revision,string Target,string Temporary,OutputOptions? Options,Stage Status,long Bytes,string? Hash,
    string? ProviderId=null,bool Verified=true);
public sealed partial class Publisher(Locations locations)
{
    string PathFor(Guid id)=>Path.Combine(locations.Journal,id.ToString("N")+".json");
    public Receipt Publish(Destination dest,long revision,OutputOptions? settings,Action<Stream> write,
        Action<string> verify,CancellationToken ct,IProgress<Stage>? progress=null)
    {
        using var access=ProjectLease.Acquire(locations,"publish:"+dest.Path)
            ??throw new DestinationConflictException(S.ErrorOutputBusy);
        dest.CheckUnchanged();
        Guid id=Guid.NewGuid();
        string dir=Path.GetDirectoryName(dest.Path)!;
        string tmp=Path.Combine(dir,$".image-editor-{id:N}.tmp"), backup=tmp+".bak";
        var receipt=new Receipt(id,revision,dest.Path,tmp,settings,Stage.Preparing,0,null);
        string journal=PathFor(id);
        bool committed=false,created=false;
        void Report(Stage next)
        {
            receipt=receipt with{Status=next};
            if(!dest.IsTransfer)Storage.WriteJson(journal,receipt);
            progress?.Report(next);
        }
        try
        {
            Report(Stage.Preparing);ct.ThrowIfCancellationRequested();
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created=true;write(stream);stream.Flush(true);
            }
            ct.ThrowIfCancellationRequested();verify(tmp);
            receipt=receipt with{Bytes=new FileInfo(tmp).Length,Hash=Storage.HashFile(tmp)};
            Report(Stage.Publishing);
            dest.CheckUnchanged();ct.ThrowIfCancellationRequested();
            if(dest.Expected==null)
            {
                try{File.Move(tmp,dest.Path,false);}
                catch(IOException) when(File.Exists(tmp)&&(File.Exists(dest.Path)||Directory.Exists(dest.Path)))
                {throw new DestinationConflictException(S.ErrorAppeared);}
            }
            else File.Replace(tmp,dest.Path,backup);
            committed=true;
            LocalPath.FlushParent(dest.Path);
            if(!Matches(receipt))throw new IOException(S.ErrorVerify);
            receipt=receipt with {Status=Stage.Succeeded};
            if(!dest.IsTransfer)progress?.Report(Stage.Succeeded);
            Storage.TryDelete(backup);if(!dest.IsTransfer)Storage.TryDelete(journal);
            return receipt;
        }
        catch
        {
            if(!committed)
            {
                if(created)Storage.TryDelete(tmp);
                if(!dest.IsTransfer)Storage.TryDelete(journal);
                progress?.Report(ct.IsCancellationRequested?Stage.Canceled:Stage.Failed);
            }
            throw;
        }
    }
    static bool Matches(Receipt rec)
    {
        if(rec.Hash==null||rec.Bytes is <0 or > (600*MiB))return false;
        var target=new FileInfo(rec.Target);
        return target.LinkTarget==null&&target.Exists&&target.Length==rec.Bytes&&Storage.HashFile(rec.Target)==rec.Hash;
    }
    public List<Receipt> InspectInterrupted()
    {
        List<Receipt> result=[];
        if(!Directory.Exists(locations.Journal)) return result;
        foreach(string path in Directory.EnumerateFiles(locations.Journal,"*.json"))
        {
            try
            {
                var rec=Storage.ReadJson<Receipt>(path,128*1024);
                if(path!=PathFor(rec.Id))continue;
                if(rec.ProviderId!=null)
                {
                    if(rec.ProviderId.Length!=64||!rec.ProviderId.All(Uri.IsHexDigit))continue;
                    using var active=ProjectLease.Acquire(locations,"provider:"+rec.ProviderId);
                    if(active!=null)result.Add(rec with {Status=rec.Status==Stage.Succeeded&&rec.Verified?Stage.Succeeded:Stage.Unknown});
                    continue;
                }
                if(!Path.IsPathFullyQualified(rec.Target))continue;
                using var access=ProjectLease.Acquire(locations,"publish:"+rec.Target);
                if(access==null)continue;
                Stage outcome=Stage.Unknown;
                try
                {
                    if(File.Exists(rec.Target)&&Matches(rec))outcome=Stage.Succeeded;
                    else if(File.Exists(rec.Temporary)&&(!File.Exists(rec.Target)||rec.Status==Stage.Preparing))outcome=Stage.Interrupted;
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
                result.Add(rec with{Status=outcome});
            }
            catch(Exception e) when(e is IOException or JsonException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException){}
        }
        return result;
    }
    public void Acknowledge(Guid id)=>Storage.TryDelete(PathFor(id));
    public Receipt Save(Destination dest,Draft draft,Manifest snapshot,string fonts,CancellationToken token)
    {
        Require(Path.GetExtension(dest.Path).Equals(".imedproj",StringComparison.OrdinalIgnoreCase),S.ErrorProjectExtension);
        var saved=snapshot with {SavedRevision=snapshot.Revision};
        return Publish(dest,saved.Revision,null,
            stream=>Package.Write(stream,draft.FileName,saved,fonts,token),
            path=> {
                var m=Package.Read(path,null,fonts,token);
                Require(m.Id==saved.Id&&m.Revision==saved.Revision&&m.Source==saved.Source,S.ErrorProjectVerification);
            },token);
    }
    public Receipt Export(Renderer renderer,Destination dest,Draft draft,Manifest snapshot,OutputOptions settings,
        CancellationToken token,IProgress<Stage>? progress=null)
    {
        dest.Protect(draft);
        var native=snapshot.Recipe.Output(snapshot.Source.Upright);
        CheckOutput(settings,native);
        if(settings.Size.Area>=8_000_000)MemoryPlan.ReleaseFreePages();
        MemoryPlan.CheckEncoder(settings);
        string ext=Path.GetExtension(dest.Path);
        Require(ext.Equals(settings.Extension,StringComparison.OrdinalIgnoreCase)||
            (settings.Kind==OutputKind.Jpeg&&ext.Equals(".jpeg",StringComparison.OrdinalIgnoreCase)),S.ErrorFormatExtension);
        return Publish(dest,snapshot.Revision,settings,stream=>{
            progress?.Report(Stage.Rendering);
            using var result=renderer.Render(draft.FileName,snapshot.Source,snapshot.Recipe,settings.Size,token,
                settings.Kind==OutputKind.Jpeg?settings.Background:null);
            renderer.ReleaseLarge();
            progress?.Report(Stage.Encoding);
            Renderer.Encode(result,settings,stream);
        },path=>{
            var info=ImageSource.Inspect(path,"output","verification");
            Require(info.Mime==settings.Mime&&info.Raw==settings.Size&&info.Exif==1,S.ErrorEncodedFormat);
            using var input=File.OpenRead(path);
            using var verify=SKCodec.Create(input)??throw new IOException(S.ErrorReopen);
            var reduced=verify.GetScaledDimensions(Math.Min(1f,256f/settings.Size.Longest));
            var size=new SizeI(reduced.Width,reduced.Height);
            MemoryPlan.Admit(size,new(1,1),false,cap:MemoryPlan.Available()-renderer.CachedBytes);
            using var sample=ImageSource.Allocate(size);
            Require(verify.GetPixels(sample.Info,sample.GetPixels())==SKCodecResult.Success,S.ErrorIncompleteOutput);
        },token,progress);
    }
}
