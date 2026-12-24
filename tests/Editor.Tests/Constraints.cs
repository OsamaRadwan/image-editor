using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Editor.Core;
using Editor.Desktop.Text;
using Editor.Export;
using Editor.Persistence;
using Editor.Rendering;
using SkiaSharp;

internal static partial class Program
{
    static void ArchiveLimits()
    {
        var image=Import(Data(550,395));
        var m=image.Document;
        var file=FileAt("strict.imedproj");
        byte[] valid;
        using(var output=new MemoryStream())
        {
            using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true))
            {
                using(var entry=zip.CreateEntry("manifest.json",CompressionLevel.Optimal).Open())entry.Write(Package.Serialize(m,Fonts));
                using(var entry=zip.CreateEntry("source.image",CompressionLevel.NoCompression).Open())entry.Write(File.ReadAllBytes(image.FileName));
                using(var entry=zip.CreateEntry("thumbnail.png").Open())entry.Write(Data(20,20));
            }
            valid=output.ToArray();
        }
        File.WriteAllBytes(file,valid);
        Expect(Package.Read(file,null,Fonts).Source==m.Source,"optional thumbnail");
        int central=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(valid.AsSpan(valid.Length-6)));
        int second=central+46+13;
        void Invalid(Action<byte[]> change)
        {
            byte[] bytes=(byte[])valid.Clone();change(bytes);
            File.WriteAllBytes(file,bytes);
            Reject(()=>Package.Read(file,null,Fonts));
            Expect(File.ReadAllBytes(file).SequenceEqual(bytes),"bad archive remained intact");
        }
        Invalid(b=>b[^12]=240); // forged entry count
        Invalid(b=>b[^6]=0); // invalid directory offset
        Invalid(b=>b[30]=(byte)'/'); // mismatched names
        Invalid(b=>b[central+8]|=1); // encrypted bit
        Invalid(b=>b[central+10]=99); // unsupported method
        Invalid(b=>{b[central+16]^=1;b[14]^=1;}); // CRC changed in both headers
        Invalid(b=>Array.Clear(b,second+42,4)); // aliased local entry
        Invalid(b=>b[second+24+3]=0x40); // oversized expansion claim
        Invalid(b=>b[second+46]=(byte)'.');
        Reject(()=>Package.Parse(Encoding.UTF8.GetBytes("{\"schema\":1,\"schema\":1}"),Fonts));
        Reject(()=>Package.Serialize(m with{Source=m.Source with{Exif=19}},Fonts));
        Reject(()=>Package.Serialize(m with{Source=m.Source with{Sha256=new string('?',64)}},Fonts));
        var line=Mark.New(MarkKind.Text,new(200,200),12000,9000,0x222222,1) with{Text="X"};
        Reject(()=>Package.Serialize(m with{Recipe=m.Recipe.Upsert(line)},Fonts));
        var massive=Recipe.Original;
        for(int i=0;i<5;i++)massive=massive.Upsert(line with{Id=Guid.NewGuid(),Width=8000,Height=7900});
        Reject(()=>Rules.Check(massive,m.Source.Upright));
        var fake=line with{Width=12000,Height=2,Text="A\nB\nC\nD",FontSize=4096};
        Reject(()=>{using var b=Paint.Render(image.FileName,m.Source,m.Recipe.Upsert(fake),m.Source.Upright.Fit(128));});
        var other=line with{Width=450,Height=120,Text="No replacement \U0001F984"};
        Reject(()=>{using var b=Paint.Render(image.FileName,m.Source,m.Recipe.Upsert(other),m.Source.Upright.Fit(128));});
        var unchanged=Store.Open(image.Key);
        Expect(unchanged.Document.Revision==m.Revision&&unchanged.Document.Source==m.Source);
    }
    static void LayoutAndPlan()
    {
        var image=Import(Data(960,640));
        var m=image.Document;
        var source=m.Source.Upright;
        var line=Mark.New(MarkKind.Text,new(480,320),760,80,0xffffff,1) with{Text="Test",FontSize=40};
        var layout=line with{Text="Hello 2026  —  مرحبا ١٢٣\nمَرْحَبًا بالعالم   Text 42",Bold=true};
        Expect(TextRasterizer.Supported(layout));
        Expect(TextRasterizer.Measure(layout)>TextRasterizer.Measure(line));
        Expect(TextRasterizer.Measure(layout with{Width=129})>TextRasterizer.Measure(layout));
        Expect(!TextRasterizer.Supported(layout with{Text="\U0001F984"}));
        int FirstInk(Mark mark,int width)
        {
            using var baseline=Paint.Render(image.FileName,m.Source,m.Recipe,source.ByWidth(width));
            using var output=Paint.Render(image.FileName,m.Source,m.Recipe.Upsert(mark),source.ByWidth(width));
            int first=width,last=-1;
            for(int y=0;y<output.Height;y++)
            for(int x=0;x<output.Width;x++)
            {
                if(output.GetPixel(x,y)==baseline.GetPixel(x,y))continue;
                first=Math.Min(x,first);last=Math.Max(x,last);
            }
            Expect(last-first>3);
            return first;
        }
        foreach(string value in new[]{"Test 42","مرحبا ١٢٣","x ٣٤ a","١٢٣  42"})
        {
            int prev=-1;
            foreach(var align in Enum.GetValues<Justify>())
            {
                var mark=line with{Text=value,Alignment=align};
                int full=FirstInk(mark,960),reduced=FirstInk(mark,480);
                Expect(Math.Abs(2*reduced-full)<=3,"same text positions at two scales");
                Expect(full>prev,"physical left, center, right text alignment");
                prev=full;
            }
        }
        const long mb=Rules.MiB;
        var opt=new OutputOptions(OutputKind.WebpLossless,source);
        var suggested=MemoryPlan.Propose(image.FileName,m,opt,false,75*mb);
        Expect(suggested.HasValue&&suggested.Value.Longest<source.Longest,"explicit smaller WebP");
        Rules.CheckOutput(opt with{Size=suggested!.Value},source);
        Expect(MemoryPlan.Propose(image.FileName,m,opt,false,65*mb)==null,"cannot sample full PNG safely");
        Expect(MemoryPlan.Propose(image.FileName,m,opt,false,96*mb)==source);
        Expect(MemoryPlan.Propose(image.FileName,m,opt,true,96*mb,true)?.Longest<960);
        Expect(MemoryPlan.Propose(image.FileName,m,opt,false,0)==null);
        Expect(MemoryPlan.Propose(image.FileName,m,opt with{Size=new(1,1)},false,90*mb,true)==null);
        Expect(MemoryPlan.Limit(8192*mb,4096*mb)==512*mb);
        Expect(MemoryPlan.Limit(4096*mb,480*mb)==240*mb);
        Expect(m.Export.Size==source&&m.Revision==0);
    }
    static void RemovedMedium()
    {
        if(!OperatingSystem.IsLinux()||Environment.GetEnvironmentVariable("IE_REMOVABLE_TEST")!="disposable"
            ||!File.Exists("/qa/flags"))return;
        string device="/mnt/removable",prior=Path.Combine(device,"result.png");
        File.WriteAllText(prior,"last good image");
        var path=Path.Combine(device,"source.png");
        File.WriteAllBytes(path,Data(720,540));
        Draft draft;
        using(var input=File.OpenRead(path))draft=Store.Import(input,"source.png",path,false);
        var dest=Destination.Prepare(prior,true,Loc,path,draft.FileName);
        bool detached=false;
        var status=new List<Stage>();
        Reject(()=>Publish.Publish(dest,1,null,s=>s.Write(Data()),_=>{
            File.WriteAllText("/tmp/results/removal-request","detach");
            detached=SpinWait.SpinUntil(()=>File.Exists("/run/editor-test-removed"),10000);
        },default,new Inline<Stage>(s=>status.Add(s))));
        Expect(detached&&!File.Exists(path)&&!File.Exists(prior));
        Expect(!status.Contains(Stage.Succeeded)&&status.Contains(Stage.Failed),"no false success");
        Expect(File.ReadAllText("/mnt/backing/result.png")=="last good image");
        var recovered=Store.Open(draft.Key);
        Expect(recovered.Document.Source==draft.Document.Source);
        using var b=Paint.Render(draft.FileName,draft.Document.Source,Recipe.Original,new(720,540));
        Expect(b.Width==720);
        var plan=Destination.Prepare(Path.Combine(device,"new.png"),false,Loc);
        Reject(()=>Publish.Publish(plan,1,null,s=>s.WriteByte(1),_=>{},default));
        Expect(!File.Exists(plan.Path)&&Store.Open(draft.Key).Document.Source==draft.Document.Source);
        Console.WriteLine("  removable filesystem detached between verification and publish, read-only path and recovery passed");
    }
}
