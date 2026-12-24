using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Editor.Core;
using Editor.Desktop.Text;
using Editor.Export;
using Editor.Persistence;
using Editor.Rendering;
using SkiaSharp;

namespace Editor.Desktop;

public sealed partial class MainWindow
{
    string? probeFolder;
    internal static MainWindow CreateProbe(string[] args)
    {
        var folder=Directory.CreateTempSubdirectory("ImageEditorProbe-").FullName;
        return new MainWindow(args,Locations.Under(Path.Combine(folder,"Profile")))
            {probeFolder=folder,ShowInTaskbar=false,Opacity=0};
    }
    // Exercise the deployed native backend, bundled fonts and encoders in a
    // temporary profile. No clipboard, file associations or user drafts are touched.
    async void Probe()
    {
        int status=1;
        string root=probeFolder!;
        try
        {
            Console.WriteLine(FormattableString.Invariant($"Native display scale {RenderScaling:0.##}"));
            string original=Path.Combine(root,"source.png");
            using(var b=ImageSource.Allocate(new(800,600)))
            {
                b.Erase(new SKColor(26,57,100,190));
                using var file=File.Create(original);
                Renderer.Encode(b,new(OutputKind.Png,new(800,600)),file);
            }
            await OpenPaths([original]);var doc=Doc;
            var text=Mark.New(MarkKind.Text,new(400,300),580,135,0xFFFFFF,1) with{Text="Hello, world\nمرحبا ١٢٣",FontSize=44,Bold=true,Alignment=Justify.Center};
            var r=Recipe.Original.Upsert(text) with{Pose=new(1,true),Filter=new(Preset.Warm,50)};
            Commit(r);
            Picture.Actual();Picture.Pan(new Vec(12,-15));
            var center=new Point(Picture.Bounds.Width/2,Picture.Bounds.Height/2);
            var focus=Picture.ToSource(center,false);
            Picture.Zoom(1.25,center);
            Rules.Require((Picture.ToSource(center,false)-focus).Length()<.0001&&
                Math.Abs(Picture.Scale*Picture.Device-1.25)<.001&&History.Current==r,"Display-scale check failed.");
            Picture.Fit();
            Rules.Require(await doc.Flush(),"Recovery failed.");
            string path=Path.Combine(root,"test.imedproj");
            await Task.Run(()=>publisher.Save(Destination.Prepare(path,false,locations,original),doc.Draft,doc.Document,TextRasterizer.FontSet,default));
            var recovered=await Task.Run(()=>drafts.Open(doc.Draft.Key));
            Rules.Require(recovered.Document.Recipe.Marks.Length==1,"Recovery is missing an object.");
            await using(var package=File.OpenRead(path))
            {
                var reopened=await Task.Run(()=>drafts.Import(package,"test.imedproj",path,true));
                Rules.Require(reopened.Document.Recipe.Pose==r.Pose,"The saved rotation changed.");
            }
            foreach(var kind in Enum.GetValues<OutputKind>())
            {
                var options=new OutputOptions(kind,new SizeI(300,400));
                var dest=Destination.Prepare(Path.Combine(root,"test"+kind+options.Extension),false,locations,original);
                var receipt=await Heavy(()=>publisher.Export(renderer,dest,doc.Draft,doc.Document,options,default),default);
                Rules.Require(receipt.Bytes>0,"Empty export.");
            }
            if(arguments.Length==2)
            {
                using var sample=File.OpenRead(arguments[1]);
                var cross=await Task.Run(()=>drafts.Import(sample,"cross.imedproj",arguments[1],true));
                using var frame=await Heavy(()=>renderer.Render(cross.FileName,cross.Document.Source,cross.Document.Recipe,
                    cross.Document.Recipe.Output(cross.Document.Source.Upright).Fit(1024)),default);
                Rules.Require(frame.Width>0&&cross.Document.Recipe.Marks.Any(m=>m.Kind==MarkKind.Text),"Missing transfer text.");
                Console.WriteLine("Cross-platform project opened and rendered.");
            }
            Console.WriteLine("Desktop startup, image, text, recovery, project and four output modes passed.");
            status=0;
        }
        catch(Exception ex){Console.Error.WriteLine($"Probe failed at {ex.TargetSite?.Name} ({ex.GetType().Name}).");}
        finally
        {
            CancelPreview();await Heavy(()=>{renderer.Dispose();return true;},default);
            try
            {
                if(Path.GetDirectoryName(root)==Path.TrimEndingDirectorySeparator(Path.GetTempPath())&&Path.GetFileName(root).StartsWith("ImageEditorProbe-",StringComparison.Ordinal))
                    Directory.Delete(root,true);
            }
            catch(IOException){status=1;}
            canClose=true;
            if(Application.Current!.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)desktop.Shutdown(status);
        }
    }
}
