using System.Diagnostics;
using Editor.Core;
using Editor.Desktop.Text;
using Editor.Persistence;
using Editor.Rendering;
using SkiaSharp;

internal static partial class Program
{
    // Compare the optimized preview against the ordinary single-canvas renderer.
    // Every byte is checked, including alpha, rows along partitions and hidden RGB.
    static void PreviewPixels()
    {
        var jpeg=Data(1173,853,true);
        long pixels=0;
        int renders=0;
        void Compare(Draft d,Recipe r,SizeI size)
        {
            var s=d.Document.Source;
            using var expected=Paint.Render(d.FileName,s,r,size);
            using var actual=Paint.Render(d.FileName,s,r,size,preview:true);
            var a=expected.GetPixelSpan();var b=actual.GetPixelSpan();
            if(!a.SequenceEqual(b))
            {
                int changed=0,peak=0;
                for(int j=0;j<a.Length;j++)if(a[j]!=b[j]){changed++;peak=Math.Max(peak,Math.Abs((int)a[j]-b[j]));}
                throw new Exception($"EXIF {s.Exif} {r.Pose} {size} {changed} differing bytes, maximum error {peak}");
            }
            Expect(actual.Width==size.W&&actual.Height==size.H&&size.Area>=400_000);
            pixels+=size.Area;renders++;
        }
        for(int i=0;i<=8;i++)
        {
            var d=i==0?Import(Data(1173,853)):Import(WithOrientation(jpeg,i),"preview.jpg");
            SizeI raw=d.Document.Source.Upright;
            var crop=Crop.From(new Box(51,29,raw.W-113,raw.H-61),raw);
            var ink=Mark.New(MarkKind.Ellipse,new(raw.W*.5,raw.H*.5),525,435,0xf33d29,17)
                with{Opacity=57,Angle=23,Fill=true};
            for(int turn=0;turn<8;turn++)
            {
                var r=Recipe.Original with{Adjust=new(39,-22,7,13,-18),
                    Filter=new((Preset)(turn%6),75),Pose=new Pose(turn%4,turn>=4),
                    Crop=turn%2==1?crop:Crop.All,Marks=[ink]};
                Compare(d,r,r.Output(raw).Fit(turn<4?987:2048));
            }
            Paint.Dispose();
            Store.Delete(d.Key);
        }
        string name=MakeReference(4000);
        using var stream=File.OpenRead(name);
        var source=Store.Import(stream,"Preview.imedproj",name,true);
        var recipe=source.Document.Recipe;
        var info=source.Document.Source;
        foreach(int edge in new[]{1024,2048,1024,2048})Compare(source,recipe,info.Upright.Fit(edge));
        var plain=recipe with{Marks=[]};
        int canceled=0;
        for(int i=0;i<8;i++)
        {
            using var stop=new CancellationTokenSource();
            if(i==0)stop.Cancel();else stop.CancelAfter(i);
            try
            {
                using var frame=Paint.Render(source.FileName,info,plain,info.Upright.Fit(2048),stop.Token,preview:true);
                Expect(frame.Width==2048);
            }
            catch(OperationCanceledException) when(stop.IsCancellationRequested){canceled++;}
        }
        Expect(canceled>0);
        Compare(source,plain,info.Upright.Fit(2048));
        Paint.Dispose();Expect(Paint.CachedBytes==0);
        Console.WriteLine($"PREVIEW-CHECK renders={renders} pixels={pixels} canceled={canceled} errors=0");
    }

    // Measure rendering cost with identical cached pixels, alternating the order
    // on every iteration. This test excludes application startup and presentation.
    static void PreviewProfile()
    {
        var path=MakeReference(4000);
        using var file=File.OpenRead(path);
        var draft=Store.Import(file,"Reference.imedproj",path,true);
        var source=draft.Document.Source;
        var recipe=draft.Document.Recipe;
        using var first=Paint.Render(draft.FileName,source,recipe,source.Upright.Fit(2048));
        foreach(int edge in new[]{1024,2048})
        {
            var size=source.Upright.Fit(edge);
            var serial=new List<double>();
            var preview=new List<double>();
            SKBitmap Draw(bool fast,int index)
            {
                long start=Stopwatch.GetTimestamp();
                var bitmap=Paint.Render(draft.FileName,source,recipe,size,preview:fast);
                if(index>=2)(fast?preview:serial).Add(Elapsed(start,Stopwatch.GetTimestamp()));
                return bitmap;
            }
            for(int i=0;i<22;i++)
            {
                using var a=Draw(i%2==0,i);
                using var b=Draw(i%2!=0,i);
                Expect(a.GetPixelSpan().SequenceEqual(b.GetPixelSpan()),"Matched preview pixels");
            }
            Console.WriteLine($"PROFILE {edge} coreCount={Environment.ProcessorCount} serialMedian={serial.Order().ElementAt(9):F2} previewMedian={preview.Order().ElementAt(9):F2} serialP95={P95(serial):F2} previewP95={P95(preview):F2}");
        }
    }
}
