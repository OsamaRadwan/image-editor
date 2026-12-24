using Editor.Core;
using System.Security.Cryptography;
using System.Text;
using Editor.Persistence;
using static Editor.Core.Rules;

namespace Editor.Export;

// A provider may only grant access for the lifetime of the file picker item.
// Never persist access tokens or use a provider path as a filesystem path.
public sealed record StreamTarget(Uri Location,string Name,Func<Task<Stream>> OpenWrite,
    Func<Task<ulong?>> Size,Func<Task<Stream>>? OpenRead=null)
{
    public static string Identity(Uri uri)
    {
        Require(uri.IsAbsoluteUri&&!uri.IsFile&&!uri.IsUnc&&
            uri.Scheme is not ("http" or "https" or "ftp" or "data" or "javascript"),
            S.ErrorSelectProvider);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
    }
    public string Id=>Identity(Location);
    public async Task EnsureNew(string? original)
    {
        Require(Id!=original,S.ErrorProtected);
        Require(Name is {Length:>0 and <=1024}&&!Name.Any(char.IsControl),S.ErrorFilename);
        ulong? size=await Size();
        Require(size is not >0,S.ErrorProviderReplacement);
        if(size==null&&OpenRead!=null)
        {
            // Some providers omit Size on an existing item. Probe before requesting a
            // writer, which may truncate immediately. The chosen name must be empty.
            try
            {
                await using var stream=await OpenRead();
                var probe=new byte[1];
                Require(await stream.ReadAsync(probe)==0,S.ErrorProviderReplacement);
            }
            catch(FileNotFoundException){ } // New name, no item yet.
            catch(NotSupportedException){ } // Write-only provider. Requires explicit confirmation.
        }
    }
}

public sealed partial class Publisher
{
    public async Task<Receipt> SendAsync(StreamTarget target,string? protectedId,
        Func<Destination,Task<Receipt>> prepare,CancellationToken token,IProgress<Stage>? progress=null)
    {
        token.ThrowIfCancellationRequested();
        await target.EnsureNew(protectedId);
        string ext=Path.GetExtension(target.Name).ToLowerInvariant();
        Require(ext is ".jpeg" or ".jpg" or ".png" or ".webp" or ".imedproj",S.Extension);
        Guid id=Guid.NewGuid();
        using var access=ProjectLease.Acquire(locations,"provider:"+target.Id)
            ??throw new IOException(S.ErrorBusy);
        var folder=Path.Combine(locations.State,"Transfers");
        Directory.CreateDirectory(folder);
        string stage=Path.Combine(folder,id.ToString("N")+ext);
        string journal=PathFor(id);
        bool started=false,owned=false;
        try
        {
            var local=await prepare(new Destination(stage,null){IsTransfer=true});
            owned=true;
            token.ThrowIfCancellationRequested();
            Require(local.Target==stage&&local.Hash!=null&&local.Status==Stage.Succeeded,
                S.ErrorLocalCopy);
            Receipt record=local with {Id=id,Target=target.Name,Temporary=stage,Status=Stage.Publishing,ProviderId=target.Id};
            await Task.Run(()=>Storage.WriteJson(journal,record),token);
            await target.EnsureNew(protectedId);
            progress?.Report(Stage.Publishing);
            token.ThrowIfCancellationRequested();
            await using(var source=new FileStream(stage,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true))
            {
                // A provider can truncate as soon as it grants a writer. From here an error is ambiguous.
                started=true;
                await using var stream=await target.OpenWrite();
                if(stream.CanSeek)
                    Require(stream.Length==0&&stream.Position==0,S.ErrorOccupied);
                await source.CopyToAsync(stream,65536,token);
                await stream.FlushAsync(CancellationToken.None);
            }
            // From successful close onwards cancellation cannot undo publication.
            ulong? length=await target.Size();
            Require(length==null||length==(ulong)record.Bytes,S.ErrorLengthMismatch);
            bool checkedBytes=false;
            if(target.OpenRead!=null)
            {
                Stream? read=null;
                try{read=await target.OpenRead();}
                catch(Exception error) when(error is NotSupportedException or UnauthorizedAccessException){ }
                if(read!=null)
                {
                    await using(read)
                    {
                        string actual=await Task.Run(()=>Storage.Transfer(read,Stream.Null,record.Bytes));
                        Require(actual==record.Hash,S.ErrorProviderMismatch);
                        checkedBytes=true;
                    }
                }
            }
            record=record with{Status=Stage.Succeeded,Verified=checkedBytes};
            try {await Task.Run(()=>Storage.WriteJson(journal,record));}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){ }
            Storage.TryDelete(journal);
            progress?.Report(Stage.Succeeded);
            return record;
        }
        catch(Exception error) when(started)
        {
            progress?.Report(Stage.Unknown);
            throw new IOException(S.ErrorProviderInterrupted,error);
        }
        catch
        {
            Storage.TryDelete(journal);
            throw;
        }
        finally{if(owned)Storage.TryDelete(stage);}
    }
}
