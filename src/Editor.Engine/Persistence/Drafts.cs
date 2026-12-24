using System.Text.Json;
using Editor.Core;
using Editor.Export;
using Editor.Rendering;
using static Editor.Core.Rules;

namespace Editor.Persistence;

public record Draft(Guid Key,string Folder,Manifest Document,string? Original,bool FromBackup=false,FileIdentity? ImportedId=null,string? ProviderId=null)
{
    public string FileName=>Path.Combine(Folder,"source.image");
}
public record DraftInfo(Guid Key,string Name,DateTimeOffset Modified,long Bytes,bool Backup);
record PrivateSource(string? Original,FileIdentity? Identity=null,string? ProviderId=null);

// Each import owns a private immutable source. Never use a path supplied by a manifest as an extraction path.
public sealed class DraftStore(Locations locations,string fonts)
{
    readonly object writer=new();
    readonly Dictionary<Guid,long> written=[];
    string Folder(Guid key)=>Path.Combine(locations.Drafts,key.ToString("N"));
    public Draft Import(Stream input,string name,string? original,bool package,CancellationToken token=default,string? providerId=null)
    {
        var key=Guid.NewGuid();
        string folder=Folder(key);
        Directory.CreateDirectory(folder);
        if(!OperatingSystem.IsWindows())File.SetUnixFileMode(folder,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        string source=Path.Combine(folder,"source.image"), archive=Path.Combine(folder,"inbound.tmp");
        try
        {
            string hash;
            using(var output=new FileStream(package?archive:source,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                hash=Storage.Transfer(input,output,(package?300:256)*MiB,token);
                output.Flush(true);
            }
            Manifest m;
            if(package)
            {
                m=Package.Read(archive,source,fonts,token); File.Delete(archive);
                Require(m.SavedRevision==m.Revision,S.ErrorIncompleteSave);
            }
            else
                m=Manifest.Create(ImageSource.Inspect(source,name,hash),fonts);
            FileIdentity? identity=null;
            if(input is FileStream imported) identity=FileIdentity.TryRead(imported.SafeFileHandle);
            if(identity==null&&original!=null&&File.Exists(original))
                try {identity=FileIdentity.Read(original);}catch(IOException){}catch(UnauthorizedAccessException){}
            var draft=new Draft(key,folder,m,original,false,identity,providerId);
            Storage.WriteJson(Path.Combine(folder,"location.json"),new PrivateSource(original,identity,providerId));
            token.ThrowIfCancellationRequested();
            Save(draft,m);return draft;
        }
        catch {Delete(key);throw;}
    }
    public void Save(Draft draft,Manifest snapshot)
    {
        var bytes=Package.Serialize(snapshot,fonts);
        lock(writer)
        {
            if(written.TryGetValue(draft.Key,out long latest)&&latest>snapshot.Revision)return;
            var folder=Folder(draft.Key);
            if(!File.Exists(Path.Combine(folder,"source.image"))||
                (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)throw new IOException(S.ErrorDraftMissing);
            string active=Path.Combine(folder,"manifest.json"),previous=Path.Combine(folder,"previous.json");
            bool backup=File.Exists(active);
            if(backup)
            {
                try{ReadManifest(active);}
                catch(Exception ex) when(ex is JsonException or InvalidDataException or IOException){backup=false;}
            }
            Storage.WriteAtomic(active,bytes,backup?previous:null);
            written[draft.Key]=snapshot.Revision;
        }
    }
    Manifest ReadManifest(string file)
    {
        using var stream=File.OpenRead(file);
        return Package.Parse(Storage.ReadBytes(stream,16*MiB),fonts);
    }
    Draft Read(Guid key)
    {
        string dir=Folder(key);
        Require((File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0,S.ErrorDraftDirectory);
        Manifest m; bool backup=false;
        try{m=ReadManifest(Path.Combine(dir,"manifest.json"));}
        catch(Exception e) when(e is JsonException or InvalidDataException or IOException)
        {
            m=ReadManifest(Path.Combine(dir,"previous.json"));backup=true;
        }
        var location=Storage.ReadJson<PrivateSource>(Path.Combine(dir,"location.json"),128*1024);
        return new(key,dir,m,location.Original,backup,location.Identity,location.ProviderId);
    }
    public Draft Open(Guid key)
    {
        Draft draft;
        lock(writer)
        {
            draft=Read(key);
            // A damaged active manifest may be newer than its last readable backup.
            // Only an explicit restore resets the queue's floor. A stale callback cannot do this.
            written[key]=draft.Document.Revision;
        }
        var s=draft.Document.Source;
        var inspected=ImageSource.Inspect(draft.FileName,s.Name,s.Sha256);
        Require(inspected==s&&Storage.HashFile(draft.FileName)==s.Sha256,S.ErrorDraftChanged);
        return draft with{Document=draft.Document with{Source=inspected}};
    }
    public List<DraftInfo> List()
    {
        var result=new List<DraftInfo>();
        if(!Directory.Exists(locations.Drafts))return result;
        foreach(string path in Directory.EnumerateDirectories(locations.Drafts))
        {
            if(!Guid.TryParseExact(Path.GetFileName(path),"N",out var key))continue;
            try
            {
                var d=Read(key);
                result.Add(new(key,d.Document.Name,d.Document.Modified,d.Document.Source.Bytes,d.FromBackup));
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ProjectVersionException)
            {
                result.Add(new(key,S.Unusable,DateTimeOffset.MinValue,0,false));
            }
        }
        return result.OrderByDescending(x=>x.Modified).ToList();
    }
    public void Rename(Guid key,string name)
    {
        lock(writer)
        {
            var d=Read(key);
            written[key]=d.Document.Revision;
            Save(d,d.Document with{Name=name,Modified=DateTimeOffset.UtcNow});
        }
    }
    public void Delete(Guid key)
    {
        lock(writer)
        {
            string dir=Folder(key);
            if(!Directory.Exists(dir))return;
            Require((File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0,S.ErrorDraftDirectory);
            foreach(string leaf in new[]{"manifest.json","previous.json","source.image","location.json","inbound.tmp"})
                File.Delete(Path.Combine(dir,leaf));
            foreach(var path in Directory.EnumerateFiles(dir,"*.tmp"))
            {
                string[] parts=Path.GetFileName(path).Split('.');
                if(parts.Length==4&&parts[0] is "manifest" or "location"&&parts[1]=="json"&&
                    Guid.TryParseExact(parts[2],"N",out _)&&parts[3]=="tmp")File.Delete(path);
            }
            if(!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir,false);
            written.Remove(key);
        }
    }
}

// Chain writes in commit order. Save errors remain observable by both the status bar and close path.
public sealed class RecoveryQueue(DraftStore store,Draft draft)
{
    public Task Last { get; private set; }=Task.CompletedTask;
    public Task Enqueue(Manifest snapshot) => Last=Last.ContinueWith(_=>store.Save(draft,snapshot),
        CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
}
