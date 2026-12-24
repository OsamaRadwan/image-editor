using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Editor.Core;
using Editor.Export;
using Editor.Persistence;
using Editor.Rendering;

internal static partial class Program
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateHardLinkW(string path,string existing,IntPtr reserved);
    [DllImport("libc",SetLastError=true)]
    static extern int link(string existing,string path);
    sealed class FaultStream(byte[] content,int limit):MemoryStream(content)
    {
        public override int Read(byte[] buffer,int offset,int count)
        {
            if(Position>=limit)throw new IOException("Media removed");
            return base.Read(buffer,offset,Math.Min(count,limit));
        }
    }
    sealed class Inline<T>(Action<T> signal):IProgress<T>{public void Report(T value)=>signal(value);}
    static void MoreSafety()
    {
        var file=FileAt("protected # ١.png");File.WriteAllBytes(file,Data());
        var data=Storage.HashFile(file);
        Draft d;
        using(var f=File.OpenRead(file))d=Store.Import(f,"مُصَوَّر.png",file,false);
        Expect(d.ImportedId!=null&&Store.Open(d.Key).ImportedId==d.ImportedId);
        string hard=FileAt("link.png");
        Expect(OperatingSystem.IsWindows()?CreateHardLinkW(hard,file,IntPtr.Zero):link(file,hard)==0,"hardlink setup");
        Expect(FileIdentity.Read(file)==FileIdentity.Read(hard));
        Reject(()=>Destination.Prepare(hard,true,Loc,file,d.FileName));
        Reject(()=>Destination.Prepare(Path.Combine(Root,".","profile","..",Path.GetFileName(file)),true,Loc,file));
        File.Delete(file);
        var moved=Destination.Prepare(hard,true,Loc,file,d.FileName);
        Reject(()=>Publish.Export(Paint,moved,d,d.Document,d.Document.Export,default));
        Expect(Storage.HashFile(hard)==data);
        var sym=FileAt("symlink.png");var alias=FileAt("app-link");
        try
        {
            File.CreateSymbolicLink(sym,hard);
            Reject(()=>Destination.Prepare(sym,true,Loc));
            Directory.CreateSymbolicLink(alias,Loc.Data);
            Reject(()=>Destination.Prepare(Path.Combine(alias,"tempting.png"),false,Loc));
            var through=FileAt("through");
            string real=FileAt("folder");Directory.CreateDirectory(real);
            Directory.CreateSymbolicLink(through,real);
            var a=Path.Combine(through,"test.imedproj");var b=Path.Combine(real,"test.imedproj");
            using var first=ProjectLease.TryOpen(Loc,b);
            Expect(first!=null);
            using var second=ProjectLease.TryOpen(Loc,a);Expect(second==null);
            Directory.Delete(through);
            Console.WriteLine("  real symbolic file and directory link tests passed");
        }
        catch(Exception e) when(OperatingSystem.IsWindows()&&
            (e is UnauthorizedAccessException||e is IOException&&(e.HResult&0xffff)==1314))
        {
            Console.WriteLine("  Windows link privilege unavailable. Testing an NTFS junction and using Linux for symlinks.");
            var shell=new ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true};
            shell.Environment["IE_TEST_FOLDER"]=alias;
            shell.Environment["IE_TEST_TARGET"]=Loc.Data;
            shell.ArgumentList.Add("-NoProfile");shell.ArgumentList.Add("-NonInteractive");
            shell.ArgumentList.Add("-Command");
            shell.ArgumentList.Add("New-Item -ItemType Junction -Path $env:IE_TEST_FOLDER -Target $env:IE_TEST_TARGET -ErrorAction Stop | Out-Null");
            using var setup=Process.Start(shell)!;
            Expect(setup.WaitForExit(30000)&&setup.ExitCode==0&&Directory.Exists(alias),"isolated test junction");
            Reject(()=>Destination.Prepare(Path.Combine(alias,"tempting.png"),false,Loc));
        }
        finally
        {
            if(Directory.Exists(alias))Directory.Delete(alias);
            if(new FileInfo(sym).LinkTarget!=null)File.Delete(sym);
        }
        File.SetAttributes(hard,FileAttributes.ReadOnly);
        try{Reject(()=>Destination.Prepare(hard,true,Loc));}
        finally{File.SetAttributes(hard,FileAttributes.Normal);}
        string destination=FileAt("no failure.png");
        var existing=FileAt("locked.png");File.WriteAllText(existing,"do not replace");
        var target=Destination.Prepare(existing,true,Loc);
        using(var access=new FileStream(existing,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Reject(()=>Publish.Publish(target,2,null,s=>s.WriteByte(1),_=>{},default));
        Expect(File.ReadAllText(existing)=="do not replace");
        var folder=Path.Combine(Root,"removed");Directory.CreateDirectory(folder);
        var removed=Destination.Prepare(Path.Combine(folder,"out.png"),false,Loc);
        Directory.Delete(folder);
        Reject(()=>Publish.Publish(removed,1,null,s=>s.WriteByte(1),_=>{},default));
        Expect(!Directory.Exists(folder));
        string big=Root;
        for(int i=0;i<6;i++)big=Path.Combine(big,new string('م',50));
        Directory.CreateDirectory(big);
        var name=Path.Combine(big,"photo #100%.png");
        Publish.Export(Paint,Destination.Prepare(name,false,Loc),d,d.Document,d.Document.Export,default);
        Expect(File.Exists(name)&&ImageSource.Inspect(name,"ignored","ignored").Mime=="image/png");
        var count=Store.List().Count;
        using(var stream=new FaultStream(Data(),37))Reject(()=>Store.Import(stream,"device.png",null,false));
        Expect(Store.List().Count==count);
        var before=d.Document;
        Store.Save(d,before.Update(before.Recipe,1));File.WriteAllText(Path.Combine(d.Folder,"manifest.json"),"bad");
        var fromBackup=Store.Open(d.Key);Expect(fromBackup.FromBackup);
        Store.Save(fromBackup,before.Update(before.Recipe,2));Store.Save(fromBackup,before.Update(before.Recipe,1));
        Expect(Store.Open(d.Key).Document.Revision==2);
        File.WriteAllText(Path.Combine(d.Folder,"manifest.json."+Guid.NewGuid().ToString("N")+".tmp"),"stale");
        Store.Delete(d.Key);Expect(!Directory.Exists(d.Folder)&&Storage.HashFile(hard)==data);
        if(OperatingSystem.IsLinux()&&Environment.GetEnvironmentVariable("IE_LIMITED_FS") is {} small)
        {
            var path=Path.Combine(small,"prior.png");File.WriteAllText(path,"previous");
            var current=Destination.Prepare(path,true,Loc);
            Reject(()=>Publish.Publish(current,1,null,s=>s.Write(new byte[2*1024*1024]),_=>{},default));
            Expect(File.ReadAllText(path)=="previous");
            Expect(!Directory.EnumerateFiles(small,"*.tmp").Any());
            Console.WriteLine("  real ENOSPC on isolated 1 MiB filesystem passed");
        }
        using var cancel=new CancellationTokenSource();
        var fresh=Destination.Prepare(destination,false,Loc);
        var late=Publish.Publish(fresh,2,null,s=>s.WriteByte(49),_=>{},cancel.Token,
            new Inline<Stage>(stage=>{if(stage==Stage.Succeeded)cancel.Cancel();}));
        Expect(late.Status==Stage.Succeeded&&File.ReadAllText(destination)=="1");
        var saved=FileAt("protected-current.imedproj");
        File.WriteAllText(saved,"earlier");
        var savedTarget=Destination.Prepare(saved,true,Loc);
        var source=Import(Data());
        File.AppendAllText(source.FileName,"tamper");
        Reject(()=>Publish.Save(savedTarget,source,source.Document,Fonts,default));
        Expect(File.ReadAllText(saved)=="earlier");
    }
    sealed class FailingSink:MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> bytes,CancellationToken token=default)
        {
            Write(bytes.Span[..Math.Min(10,bytes.Length)]);
            return ValueTask.FromException(new IOException("Device removed during copy."));
        }
    }
    sealed class LateSink(Action complete):MemoryStream
    {
        public override ValueTask DisposeAsync(){complete();return base.DisposeAsync();}
    }
    static async Task Providers()
    {
        var d=Import(Data());
        int calls=0;
        var sink=new MemoryStream();
        StreamTarget target=new(new Uri("test-provider://archive/first.png"),"first.png",
            ()=>{calls++;return Task.FromResult<Stream>(sink);},
            ()=>Task.FromResult<ulong?>((ulong)sink.ToArray().Length),
            ()=>Task.FromResult<Stream>(new MemoryStream(sink.ToArray())));
        Task<Receipt> Render(Destination dest)=>Task.Run(()=>Publish.Export(Paint,dest,d,d.Document,d.Document.Export,default));
        async Task RejectAsync(Func<Task> operation)
        {
            try{await operation();throw new Exception("The save should have failed.");}
            catch(Exception e) when(e is InvalidDataException or IOException or OperationCanceledException){Expect(true);}
        }
        await RejectAsync(()=>Publish.SendAsync(target,target.Id,Render,default));
        await RejectAsync(()=>Publish.SendAsync(target with{Size=()=>Task.FromResult<ulong?>(null),
            OpenRead=()=>Task.FromResult<Stream>(new MemoryStream([5]))},null,Render,default));
        Expect(calls==0,"no truncating writer for existing provider content without reported length");
        await RejectAsync(()=>Publish.SendAsync(target,null,_=>throw new InvalidDataException("Rejected stage."),default));
        Expect(calls==0);
        var result=await Publish.SendAsync(target,null,Render,default);
        Expect(result.Verified&&result.Status==Stage.Succeeded&&result.Bytes==sink.ToArray().Length&&calls==1);
        Expect(sink.ToArray().AsSpan(1,3).SequenceEqual("PNG"u8));
        await RejectAsync(()=>Publish.SendAsync(target,null,Render,default));Expect(calls==1);
        sink=new FailingSink();
        await RejectAsync(()=>Publish.SendAsync(target,null,Render,default));
        Expect(sink.ToArray().Length==10);
        var open=Publish.InspectInterrupted().Single();
        Expect(open.Status==Stage.Unknown&&open.ProviderId==target.Id);
        Publish.Acknowledge(open.Id);
        sink=new MemoryStream();
        await RejectAsync(()=>Publish.SendAsync(target with{OpenRead=()=>Task.FromResult<Stream>(new MemoryStream([4,2]))},null,Render,default));
        Publish.Acknowledge(Publish.InspectInterrupted().Single().Id);
        using var cts=new CancellationTokenSource();
        sink=new LateSink(cts.Cancel);
        result=await Publish.SendAsync(target with{Name="archive.imedproj"},null,
            dest=>Task.Run(()=>Publish.Save(dest,d,d.Document,Fonts,default)),cts.Token);
        Expect(cts.IsCancellationRequested&&result.Status==Stage.Succeeded&&result.Verified);
        using(var bytes=new MemoryStream(sink.ToArray()))
            Expect(Store.Import(bytes,"archive.imedproj",null,true).Document.Source==d.Document.Source);
        sink=new MemoryStream();
        result=await Publish.SendAsync(target with{OpenRead=null},null,Render,default);
        Expect(!result.Verified&&result.Status==Stage.Succeeded);
        Expect(!Directory.EnumerateFiles(Path.Combine(Loc.State,"Transfers")).Any());
        Expect(Publish.InspectInterrupted().Count==0);
    }
    static int CrashChild(string root,string point)
    {
        if(!Path.GetFileName(root).StartsWith("crash-",StringComparison.Ordinal)||!Directory.Exists(root))return 2;
        var loc=Locations.Under(Path.Combine(root,"profile"));
        var store=new DraftStore(loc,Fonts);var publisher=new Publisher(loc);
        var src=Path.Combine(root,"original.png");File.WriteAllBytes(src,Data());
        Draft draft;
        using(var file=File.OpenRead(src))draft=store.Import(file,"original.png",src,false);
        var image=draft.Document;
        image=image.Update(image.Recipe with {Pose=new(1,false)},1);
        store.Save(draft,image);File.Delete(src);
        using var held=ProjectLease.TryOpen(loc,Path.Combine(root,"held.imedproj"));
        void Ready(string stage)
        {
            if(stage!=point)return;
            Console.WriteLine("READY");Console.Out.Flush();
            Thread.Sleep(60000);
        }
        Ready("recovery");
        var output=Destination.Prepare(Path.Combine(root,"target.png"),false,loc);
        publisher.Export(Paint,output,draft,image,image.Export,default,
            new Inline<Stage>(state=>Ready(state.ToString())));
        return 3;
    }
    static void ProcessRecovery()
    {
        foreach(string point in new[]{"recovery","Publishing","Succeeded"})
        {
            string dir=FileAt("crash-"+point);Directory.CreateDirectory(dir);
            var info=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
            if(Path.GetFileNameWithoutExtension(Environment.ProcessPath)=="dotnet")info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
            info.ArgumentList.Add("--interrupt");info.ArgumentList.Add(dir);info.ArgumentList.Add(point);
            using var child=Process.Start(info)??throw new IOException("Cannot start recovery child");
            var locations=Locations.Under(Path.Combine(dir,"profile"));
            var target=Path.Combine(dir,"held.imedproj");
            try
            {
                Expect(child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(40)).GetAwaiter().GetResult()=="READY",point);
                using var writer=ProjectLease.TryOpen(locations,target);Expect(writer==null);
            }
            finally
            {
                if(!child.HasExited)child.Kill();
                child.WaitForExit(15000);
            }
            Expect(child.HasExited);
            using var newWriter=ProjectLease.TryOpen(locations,target);Expect(newWriter!=null);
            var store=new DraftStore(locations,Fonts);
            var d=store.Open(store.List().Single().Key);
            Expect(d.Document.Revision==1&&d.Document.Recipe.Pose.Turns==1&&File.Exists(d.FileName));
            Expect(!new History(d.Document.Recipe,d.Document.Source.Upright).CanUndo);
            var journals=new Publisher(locations).InspectInterrupted();
            if(point=="recovery")Expect(journals.Count==0);
            else
            {
                var journal=journals.Single();
                Expect(journal.Status==(point=="Publishing"?Stage.Interrupted:Stage.Succeeded),point+" "+journal.Status);
                Expect(File.Exists(journal.Target)==(point=="Succeeded"));
            }
        }
    }
}
