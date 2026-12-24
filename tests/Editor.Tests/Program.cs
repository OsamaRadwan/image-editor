using System.Collections.Immutable;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Editor.Core;
using Editor.Desktop;
using Editor.Desktop.Text;
using Editor.Export;
using Editor.Persistence;
using Editor.Rendering;
using SkiaSharp;

internal static partial class Program
{
    static int checks,failed;
    static readonly string Root=Path.Combine(Path.GetTempPath(),"image-editor-test-"+Guid.NewGuid().ToString("N"));
    static readonly Locations Loc=Locations.Under(Path.Combine(Root,"profile"));
    static readonly Publisher Publish=new(Loc);
    static readonly Renderer Paint=new(new TextRasterizer());
    static DraftStore Store=null!;
    static string Fonts=>TextRasterizer.FontSet;

    static void Expect(bool condition,string message="")
    {
        checks++;
        if(!condition)throw new Exception("Check failed: "+message);
    }
    static void Reject(Action a)
    {
        checks++;
        try {a();}
        catch(Exception e) when(e is InvalidDataException or IOException or ProjectVersionException or JsonException or OperationCanceledException or InsufficientMemoryException or UnauthorizedAccessException){return;}
        throw new Exception("Expected rejection");
    }
    static void Test(string name,Action test)
    {
        try{test(); Console.WriteLine("PASS "+name);}
        catch(Exception ex){Console.WriteLine($"FAIL {name} {ex}");failed++;}
        finally{Paint.Dispose();}
    }
    static void Pump(Task work)
    {
        using var done=new CancellationTokenSource(TimeSpan.FromSeconds(40));
        _=work.ContinueWith(_=>Dispatcher.UIThread.Post(done.Cancel));
        Dispatcher.UIThread.MainLoop(done.Token);
        if(!work.IsCompleted)throw new TimeoutException("Dispatcher stalled.");
        work.GetAwaiter().GetResult();
    }
    [STAThread]
    public static int Main(string[] args)
    {
        Directory.CreateDirectory(Root);
        try
        {
            if(OperatingSystem.IsWindows()&&args.Contains("--windows-ui"))return PrivateDesktop.Run(args.Contains("--software"));
            if(args.Contains("--benchmark"))return Benchmark(args);
            AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions {UseHeadlessDrawing=false}).UseSkia().SetupWithoutStarting();
            Store=new DraftStore(Loc,Fonts);
            if(args is ["--interrupt",var directory,var point])return CrashChild(directory,point);
            if(args.Contains("--lifetime")){Test("detached recovery cards and live theme",RecoveryListLifetime);return failed;}
            if(args.Contains("--jpeg-profile")){Test("native JPEG profiling",()=>JpegProfile(args.Contains("--48")));return failed;}
            if(args is ["--jpeg-measure",var method,var subject]){Test("single JPEG measurement",()=>JpegMeasure(method,subject));return failed;}
            if(args.Contains("--native-pixels")){Test("native JPEG rows and cancellation",NativePixels);return failed;}
            if(args.Contains("--preview-pixels")){Test("serial and parallel preview pixels and cancellation",PreviewPixels);return failed;}
            if(args.Contains("--render-profile")){Test("preview cost isolation",PreviewProfile);return failed;}
            if(args.Contains("--roundtrip"))
            {
                Test("all eight EXIF orientations through four export modes and reimport",ExportOrientations);
                Test("cropped text export, undo, project expansion and editing",EditedCrop);
                Console.WriteLine($"{checks} export round-trip checks, {failed} failed groups");
                return failed;
            }
            if(args is ["--cross",var transferred]){Test("portable cross-platform rendering",()=>ReadTransfer(transferred));return failed;}
            if(args.Contains("--transfer")&&OperatingSystem.IsWindows()){Test("Windows OLE bitmap transfer",WindowsTransfer);return failed;}
            if(args.Contains("--make-icon")){WriteIcon();return 0;}
            if(args.Contains("--recovery-ui")){Test("recovery failure, retry and project conflict dialogs",RecoveryInteraction);return failed;}
            if(args.Contains("--access")){Test("keyboard, contrast, 200% text, RTL, reset and retention",Access);return failed;}
            if(args.Contains("--paths")){Test("direct paths",DirectPathFlow);return failed;}
            if(args.Contains("--flow")){Test("save, export dialog, clipboard and close",Flow);return failed;}
            if(args.Contains("--ui")) {Test("desktop workspace",Desktop);return failed;}
            Test("crop mapping, D4 transforms, visible-axis flips and rounded dimensions",Geometry);
            Test("sessions, commit limits, undo, redo and complexity rejection",HistoryTests);
            Test("all eight encoded JPEG orientations",Orientation);
            Test("color matrices, clamp order, filters and alpha",Colors);
            Test("JPEG, BMP, PNG, lossy and lossless WebP",Codecs);
            Test("retained source, project integrity, conflicts, locks and corrupt recovery",Persistence);
            Test("archive names, malformed content, future schemas, animation and oversized inputs",BadInputs);
            Test("destination races, rejection, cancellation and journal",Safety);
            Test("archive directory, CRC, complexity, text and integrity limits",ArchiveLimits);
            Test("bilingual layout, alignment, zoom-independent text and memory suggestions",LayoutAndPlan);
            if(Environment.GetEnvironmentVariable("IE_REMOVABLE_TEST")=="disposable")Test("unmounted volume",RemovedMedium);
            Test("multiline English and Arabic, off-thread rendering and editable objects",TextAndInk);
            Test("progressive JPEG, P3, PNG, BMP variants, metadata, malformed and animated files",Compatibility);
            Test("confirmed replacements, real locks, aliases and interrupted imports",MoreSafety);
            Test("provider staging, stream failure, verification and late cancellation",()=>Pump(Providers()));
            Test("forced process termination during recovery and publication",ProcessRecovery);
            if(args.Contains("--large")) Test("12 MP and 48 MP bounded export",Large);
            Console.WriteLine($"{checks} checks, {failed} failed groups");
            return failed==0?0:1;
        }
        finally
        {
            Paint.Dispose();
            if(Path.GetDirectoryName(Root)==Path.TrimEndingDirectorySeparator(Path.GetTempPath())&&Path.GetFileName(Root).StartsWith("image-editor-test-"))
                Directory.Delete(Root,true);
        }
    }
    static void Geometry()
    {
        var s=new SizeI(501,303);
        var rect=Box.Snap(new Vec(2.5,5.4),new Vec(133.6,112.5),s);
        Expect(rect==new Box(3,5,131,108));
        Expect(Crop.From(rect,s).Pixels(s)==rect);
        Expect(Box.Snap(new(-20,-20),new(999,999),s)==Box.Full(s));
        Expect(Box.Snap(new(900,900),new(900,900),s)==new Box(500,302,1,1));
        Expect(s.ByWidth(250)==new SizeI(250,151)); Expect(s.ByWidth(1000)==s);
        for(int ex=1;ex<=8;ex++)
        {
            var p=Pose.FromExif(ex);var to=p.Output(s);var v=new Vec(10,12);
            Expect(p.Back(p.Forward(v,s),s)==v);
            Expect(p.Back(p.Forward(rect,s),s)==rect);
            var xy=p.Forward(v,s);
            Expect(p.FlipX().Forward(v,s)==new Vec(to.W-xy.X,xy.Y));
            Expect(p.FlipY().Forward(v,s)==new Vec(xy.X,to.H-xy.Y));
            Expect(p.Forward(v+p.VisibleDelta(new(1,0)),s)==xy+new Vec(1,0));
        }
    }
    static void HistoryTests()
    {
        var h=new History(Recipe.Original,new(1000,1000));h.Begin();
        for(int i=1;i<=50;i++)h.Preview(h.Current with{Adjust=new(i)});
        Expect(!h.Undo()&&!h.Redo()&&h.Current.Adjust==default);h.Cancel();
        Expect(h.Count==0);h.Begin();h.Preview(h.Current with{Adjust=new(40)});h.Apply();
        Expect(h.Count==1&&h.Undo()&&h.Current==Recipe.Original&&h.Redo());
        h.Undo();h.Commit(h.Current with{Pose=new(1,false)});
        Expect(!h.CanRedo);
        for(int i=0;i<130;i++)h.Commit(h.Current with{Pose=h.Current.Pose.Rotate(1)});
        Expect(h.Count==100);
        var last=h.Current;Reject(()=>h.Commit(last with{Crop=new Crop(0,double.NaN,1,1)}));
        Reject(()=>h.Commit(last with{Adjust=new(101)}));Expect(h.Current==last);
        Reject(()=>h.Commit(last with{Marks=Enumerable.Repeat(Mark.New(MarkKind.Pen,default,1,1,1,2),2050).ToImmutableArray()}));
        Expect(h.Current==last);
    }
    static byte[] Data(int w=160,int h=100,bool jpeg=false)
    {
        using var b=ImageSource.Allocate(new(w,h));using var c=new SKCanvas(b);
        c.Clear(new SKColor(80,140,200,0));
        using var paint=new SKPaint();
        foreach(var (x,y,color) in new[]{(0,0,SKColors.Red),(w/2,0,SKColors.Blue),(0,h/2,SKColors.Yellow),(w/2,h/2,jpeg?SKColors.Lime:new SKColor(30,200,100,128))})
        {
            paint.Color=color;c.DrawRect(x,y,w/2,h/2,paint);
        }
        using var data=b.Encode(jpeg?SKEncodedImageFormat.Jpeg:SKEncodedImageFormat.Png,100);return data.ToArray();
    }
    static Draft Import(byte[] data,string name="صورتي.png") {using var ms=new MemoryStream(data);return Store.Import(ms,name,null,false);}
    static byte[] WithOrientation(byte[] jpeg,int orientation)
    {
        byte[] exif=[255,225,0,34,69,120,105,102,0,0,73,73,42,0,8,0,0,0,1,0,18,1,3,0,1,0,0,0,(byte)orientation,0,0,0,0,0,0,0];
        return [..jpeg[..2],..exif,..jpeg[2..]];
    }
    static void Orientation()
    {
        byte[] first=Data(160,100,true);
        // Independent corner labels in TL, TR, BL, BR order: red, blue, yellow, green.
        string[] map=["RBYG","BRGY","GYBR","YGRB","RYBG","YRGB","GBYR","BGRY"];
        for(int o=1;o<=8;o++)
        {
            var d=Import(WithOrientation(first,o),"sample.jpg");
            var s=d.Document.Source;Expect(s.Exif==o);
            using var b=Paint.Render(d.FileName,s,Recipe.Original,s.Upright);
            char Label(int x,int y)
            {
                var c=b.GetPixel(x,y);return c.Red>160?(c.Green>160?'Y':'R'):c.Green>160?'G':'B';
            }
            string corners=new([Label(10,10),Label(b.Width-10,10),Label(10,b.Height-10),Label(b.Width-10,b.Height-10)]);
            Expect(corners==map[o-1],$"origin {o} rendered {corners}");
            Expect(b.Width==(o>=5?100:160));
        }
    }
    static void Colors()
    {
        var d=Import(Data());
        foreach(var preset in Enum.GetValues<Preset>())
        foreach(var a in new[]{new Adjustments(),new Adjustments(-36,12,45,-55,67),new Adjustments(40,-33,-78,21,-33)})
        foreach(var strength in new[]{0,55,100})
        {
            var r=Recipe.Original with {Filter=new(preset,strength),Adjust=a};
            using var b=Paint.Render(d.FileName,d.Document.Source,r,new(160,100));
            var v=b.GetPixel(10,10); var z=PhotoColor.Apply(255,0,0,r.Filter,a);
            bool Close(int actual,double value)=>Math.Abs(actual-Math.Clamp(value,0,255))<=1.01;
            Expect(Close(v.Red,z.R)&&Close(v.Green,z.G)&&Close(v.Blue,z.B),$"{preset} {strength} {a} {v} {z}");Expect(b.GetPixel(140,90).Alpha==128);
        }
        Expect(PhotoColor.Apply(10,20,30,new(Preset.Sepia,0),default)==(10d,20d,30d));
        var patch=PhotoColor.Apply(100,80,60,new(Preset.Sepia,100),default);
        Expect(Math.Abs(patch.R-112.16)<.01,$"sepia {patch.R}");
    }
    static void Codecs()
    {
        var d=Import(Data());var m=d.Document;
        foreach(var kind in Enum.GetValues<OutputKind>())
        {
            var opt=new OutputOptions(kind,new(80,50));
            string dst=Path.Combine(Root,"photo"+kind+opt.Extension);
            var rec=Publish.Export(Paint,Destination.Prepare(dst,false,Loc,d.FileName),d,m,opt,default);
            Expect(rec.Status==Stage.Succeeded&&rec.Bytes>0);
            var bytes=File.ReadAllBytes(dst);
            if(kind==OutputKind.WebpLossless)Expect(bytes.AsSpan().IndexOf("VP8L"u8)>=0);
            if(kind==OutputKind.WebpLossy)Expect(bytes.AsSpan().IndexOf("VP8 "u8)>=0);
            var reopened=Import(bytes);using var b=Paint.Render(reopened.FileName,reopened.Document.Source,Recipe.Original,opt.Size);
            Expect(b.Width==80&&b.Height==50);
            var p=b.GetPixel(70,44);
            Expect(kind==OutputKind.Jpeg?p.Alpha==255&&p.Red>125&&p.Green>200:p.Alpha==128,p.ToString());
        }
        byte[] bmp=new byte[58]; bmp[0]=66;bmp[1]=77;bmp[2]=58;bmp[10]=54;bmp[14]=40;bmp[18]=1;bmp[22]=1;bmp[26]=1;bmp[28]=24;bmp[56]=255;
        var bm=Import(bmp);using var px=Paint.Render(bm.FileName,bm.Document.Source,Recipe.Original,new(1,1));
        Expect(px.GetPixel(0,0)==SKColors.Red);
        Reject(()=>Rules.CheckOutput(new(OutputKind.Png,new(500,500)),m.Source.Upright));
    }
}
