using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Editor.Core;
using Editor.Desktop.Text;
using Editor.Export;
using Editor.Persistence;
using Editor.Rendering;
using SkiaSharp;

internal static partial class Program
{
    static string FileAt(string name)=>Path.Combine(Root,name);
    static void Persistence()
    {
        string path=FileAt("original صورة.png");File.WriteAllBytes(path,Data());
        Draft d;
        using(var file=File.OpenRead(path))d=Store.Import(file,"image.png",path,false);
        File.Delete(path);var m=d.Document;
        var edited=m.Update(m.Recipe with{Pose=new(1,true),Filter=new(Preset.Warm,55)},1);
        Store.Save(d,edited);Store.Save(d,m);
        Expect(Store.Open(d.Key).Document.Revision==1);
        var project=FileAt("قابل للتحرير.imedproj");
        var target=Destination.Prepare(project,false,Loc,d.Original,d.FileName);
        Publish.Save(target,d,edited,Fonts,default);
        using(var other=File.OpenRead(project))
        {
            var copy=Store.Import(other,"test.imedproj",project,true);
            Expect(copy.Document.Recipe.Pose==edited.Recipe.Pose&&copy.Document.SavedRevision==1);
            Expect(copy.Document.Source==m.Source);
            Store.Delete(copy.Key);Expect(File.Exists(project));
        }
        using(var a=ProjectLease.TryOpen(Loc,project))
        {
            Expect(a!=null);
            using var b=ProjectLease.TryOpen(Loc,project);Expect(b==null);
        }
        var again=Destination.Prepare(project,true,Loc,d.FileName);
        File.AppendAllText(project,"change");Reject(again.CheckUnchanged);
        File.WriteAllText(Path.Combine(d.Folder,"manifest.json"),"broken");
        var restored=Store.Open(d.Key);Expect(restored.FromBackup&&restored.Document.Revision==0);
        Store.Rename(d.Key,"New draft");Expect(Store.Open(d.Key).Document.Name=="New draft");
        Store.Delete(d.Key);Expect(File.Exists(project));
    }
    static void BadInputs()
    {
        int before=Store.List().Count;
        Reject(()=>Import(new byte[40]));Reject(()=>Import(Data()[..60]));
        var png=Data();png[24]=16;Reject(()=>Import(png));
        var apng=Data();"acTL"u8.CopyTo(apng.AsSpan(37));Reject(()=>Import(apng));
        var webp=new byte[32];"RIFF"u8.CopyTo(webp);"WEBPANIM"u8.CopyTo(webp.AsSpan(8));Reject(()=>Import(webp));
        Reject(()=>Rules.CheckSize(new(32769,1)));
        Reject(()=>Rules.CheckSize(new(20000,20000)));
        Reject(()=>Package.Parse("{\"schema\":900}"u8.ToArray(),Fonts));
        Reject(()=>Storage.Transfer(new MemoryStream(new byte[200]),Stream.Null,80));
        Expect(before==Store.List().Count);
        foreach(var name in new[]{"../outside","manifest.json","source.image","C:/sample"})
        {
            using var ms=new MemoryStream();
            using(var zip=new ZipArchive(ms,ZipArchiveMode.Create,true))
                foreach(var n in new[]{"manifest.json","source.image",name})
                {using var s=zip.CreateEntry(n).Open();s.WriteByte(1);}
            ms.Position=0;
            Reject(()=>Store.Import(ms,"broken.imedproj",null,true));
            Expect(!File.Exists(FileAt("outside")));
        }
        var d=Import(Data());
        Reject(()=>Package.Serialize(d.Document,"wrong font"));
        var m=d.Document with{SavedRevision=0};
        using var pack=new MemoryStream();
        using(var z=new ZipArchive(pack,ZipArchiveMode.Create,true))
        {
            using(var x=z.CreateEntry("manifest.json").Open())x.Write(Package.Serialize(m,Fonts));
            var bad=Data();bad[^1]^=1;
            using(var s=z.CreateEntry("source.image").Open())s.Write(bad);
        }
        pack.Position=0;Reject(()=>Store.Import(pack,"bad.imedproj",null,true));
    }
    static void Safety()
    {
        string dst=FileAt("conflict.png");var fresh=Destination.Prepare(dst,false,Loc);
        Reject(()=>Publish.Publish(fresh,0,null,s=>s.WriteByte(97),_=>File.WriteAllText(dst,"other"),default));
        Expect(File.ReadAllText(dst)=="other");Reject(()=>Destination.Prepare(dst,true,Loc,dst));
        var existing=Destination.Prepare(dst,true,Loc);
        Reject(()=>Publish.Publish(existing,0,null,s=>s.WriteByte(1),_=>throw new IOException("disk full"),default));
        Expect(File.ReadAllText(dst)=="other");
        Reject(()=>Publish.Publish(existing,0,null,s=>s.WriteByte(1),_=>File.WriteAllText(dst,"changed externally"),default));
        Expect(File.ReadAllText(dst)=="changed externally");
        existing=Destination.Prepare(dst,true,Loc);
        using var cts=new CancellationTokenSource();
        Reject(()=>Publish.Publish(existing,0,null,s=>s.WriteByte(2),_=>cts.Cancel(),cts.Token));
        Expect(File.ReadAllText(dst)=="changed externally");
        var receipt=Publish.Publish(existing,1,null,s=>s.WriteByte(3),_=>{},default);
        Expect(File.ReadAllBytes(dst).SequenceEqual(new byte[]{3}));
        Expect(Publish.InspectInterrupted().Count==0);
        Storage.WriteJson(Path.Combine(Loc.Journal,receipt.Id.ToString("N")+".json"),receipt with{Status=Stage.Publishing});
        Expect(Publish.InspectInterrupted().Single().Status==Stage.Succeeded);
        File.Delete(dst);Expect(Publish.InspectInterrupted().Single().Status==Stage.Unknown);Publish.Acknowledge(receipt.Id);
        Reject(()=>MemoryPlan.Admit(new(16000,10000),new(400,100),false,false,512*Rules.MiB));
        Expect(MemoryPlan.Limit(4096*Rules.MiB,240*Rules.MiB)==120*Rules.MiB);
    }
    static void TextAndInk()
    {
        var d=Import(Data(800,600));var m=d.Document;
        var text=Mark.New(MarkKind.Text,new(400,300),620,180,0xFFFFFF,4) with {Text="Hello world 123\nمَرْحَبًا بالعالم ١٢٣",FontSize=52,Bold=true,Alignment=Justify.Center};
        var mark=Mark.New(MarkKind.Rectangle,new(100,100),100,80,0x00FF00,8) with{Fill=true};
        var r=m.Recipe.Upsert(text).Upsert(mark) with{Filter=new(Preset.Monochrome,100)};
        Expect(TextRasterizer.Measure(text)>100);Expect(r.Reorder(text.Id,1).Marks[^1]==text);
        var opt=m.Export;
        var result=Task.Run(()=>Publish.Export(Paint,Destination.Prepare(FileAt("mixed.png"),false,Loc),d,m with{Recipe=r},opt,default));
        Pump(result);
        using var bitmap=SKBitmap.Decode(result.Result.Target);
        Expect(bitmap.GetPixel(100,100)==SKColors.Lime);
        int ink=0;
        for(int y=190;y<450;y++)for(int x=200;x<600;x++)if(bitmap.GetPixel(x,y).Red>240)ink++;
        Expect(ink>500,"text raster");
        var crop=r with{Crop=Crop.From(new(0,0,100,150),m.Source.Upright)};
        Expect(crop.Marks.Length==2);Expect((crop with{Crop=Crop.All})==r);
        var project=FileAt("marks.imedproj");
        Publish.Save(Destination.Prepare(project,false,Loc),d,m with{Recipe=r},Fonts,default);
        var saved=Package.Read(project,null,Fonts);Expect(saved.Recipe.Marks.Single(x=>x.Kind==MarkKind.Text).Text==text.Text);
        if(Environment.GetEnvironmentVariable("IE_TEST_EXCHANGE") is {} exchange)
            File.Copy(project,Path.Combine(exchange,"cross.imedproj"),true);
    }
    static void ReadTransfer(string path)
    {
        // Match the synthetic TextAndInk project across platforms without requiring
        // identical compressed bytes or antialiasing from different desktop backends.
        using var f=File.OpenRead(path);
        var draft=Store.Import(f,"transfer.imedproj",path,true);
        var doc=draft.Document;var recipe=doc.Recipe;var size=recipe.Output(doc.Source.Upright);
        Expect(Storage.HashFile(draft.FileName)==doc.Source.Sha256,"retained source hash");
        Expect(size==new SizeI(800,600)&&recipe.Filter==new Look(Preset.Monochrome,100));
        Expect(recipe.Marks is [{Kind:MarkKind.Text},{Kind:MarkKind.Rectangle}]);
        var text=recipe.Marks[0];
        Expect(text is {Bold:true,FontSize:52,Alignment:Justify.Center}&&text.Center==new Vec(400,300)&&
               text.Text=="Hello world 123\nمَرْحَبًا بالعالم ١٢٣");
        var opt=new OutputOptions(OutputKind.Png,size);
        var receipt=Publish.Export(Paint,Destination.Prepare(FileAt("cross-result.png"),false,Loc),draft,doc,opt,default);
        using var frame=SKBitmap.Decode(receipt.Target);
        Expect(frame.Width==800&&frame.Height==600&&frame.GetPixel(100,100)==SKColors.Lime);
        int x0=frame.Width,y0=frame.Height,x1=0,y1=0,count=0;
        for(int y=150;y<450;y++)for(int x=60;x<740;x++)
        {
            if(frame.GetPixel(x,y) is not {Red:>240,Green:>240,Blue:>240})continue;
            x0=Math.Min(x,x0);y0=Math.Min(y,y0);x1=Math.Max(x,x1);y1=Math.Max(y,y1);count++;
        }
        Expect(count>500&&x0<400&&x1>400&&y0<300&&y1>300);
        Console.WriteLine($"CROSS layoutHeight={TextRasterizer.Measure(text)} inkBounds={x0},{y0},{x1},{y1} output=800x600");
    }
    static void Large()
    {
        foreach(int w in new[]{4000,8000})
        {
            var d=Import(Data(w,w*3/4,true));var m=d.Document;
            var sw=System.Diagnostics.Stopwatch.StartNew();
            using(var b=Paint.Render(d.FileName,m.Source,m.Recipe,m.Source.Upright.Fit(1024)))Expect(b.Width==1024);
            long preview=sw.ElapsedMilliseconds;
            var opt=new OutputOptions(OutputKind.Jpeg,m.Source.Upright);
            var receipt=Publish.Export(Paint,Destination.Prepare(FileAt("large"+w+".jpg"),false,Loc),d,m,opt,default);
            Expect(receipt.Bytes>1000);
            Console.WriteLine($"{w} px: {preview} ms preview, {sw.ElapsedMilliseconds-preview} ms export, {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64/Rules.MiB} MiB process peak");
            Paint.Dispose();Store.Delete(d.Key);
        }
    }
}
