using Editor.Core;
using Editor.Persistence;
using Editor.Rendering;
using SkiaSharp;

internal static partial class Program
{
    // A clipboard render reads the complete source via GetPixels and uses the
    // original single raster canvas. Compare every channel of the two outputs.
    static void NativePixels()
    {
        int renders=0;
        long pixels=0;
        void Compare(Draft draft,Recipe recipe,uint? background=null)
        {
            var source=draft.Document.Source;
            var size=recipe.Output(source.Upright);
            Paint.Dispose();
            using var expected=Paint.Render(draft.FileName,source,recipe,size,matte:background,clipboard:true);
            Expect(Paint.CachedBytes==MemoryPlan.Pixels(source.Raw));
            using var actual=Paint.Render(draft.FileName,source,recipe,size,matte:background);
            Expect(Paint.CachedBytes==0,"JPEG scanline path was not used");
            var a=expected.GetPixelSpan();var b=actual.GetPixelSpan();
            if(!a.SequenceEqual(b))
            {
                int changed=0,peak=0,first=-1;
                for(int j=0;j<a.Length;j++)if(a[j]!=b[j])
                {
                    if(first<0)first=j;
                    changed++;peak=Math.Max(peak,Math.Abs((int)a[j]-b[j]));
                }
                throw new Exception($"EXIF {source.Exif} {recipe.Pose} size {size} {changed} differing bytes. First {first}, peak {peak}");
            }
            pixels+=size.Area;renders++;
        }
        foreach(string name in new[]{"progressive.jpg","gray.jpg","display-p3.jpg"})
        {
            var d=Import(File.ReadAllBytes(Path.Combine(Fixtures,name)),name);
            Compare(d,Recipe.Original);
            Compare(d,Recipe.Original with{Adjust=new(-11,31,-42,5,-8),Filter=new(Preset.Warm,46)},0xffedd4);
            Store.Delete(d.Key);
        }
        // The odd dimensions leave a partial final block. A rotated shape
        // spans both the crop edge and several decode blocks.
        var bytes=Data(873,717,true);
        for(int exif=1;exif<=8;exif++)
        {
            var d=Import(WithOrientation(bytes,exif),"native.jpg");
            SizeI raw=d.Document.Source.Upright;
            var crop=Crop.From(new Box(27,59,raw.W-115,raw.H-121),raw);
            var ink=Mark.New(MarkKind.Rectangle,new(raw.W*.35,raw.H*.46),525,485,0x428e71,11)
                with{Angle=17,Opacity=63,Fill=true};
            for(int turns=0;turns<8;turns++)
            {
                var r=Recipe.Original with{Adjust=new(29,-12,33,47,-5),
                    Filter=new((Preset)(turns%6),54),Pose=new Pose(turns%4,turns>=4),
                    Crop=turns%2==0?crop:Crop.All,Marks=[ink]};
                Compare(d,r,turns%3==1?0x8276e0u:null);
            }
            Store.Delete(d.Key);
        }
        string path=MakeReference(4000);
        using var file=File.OpenRead(path);
        var reference=Store.Import(file,"Full.imedproj",path,true);
        var s=reference.Document.Source;
        var recipe=reference.Document.Recipe;
        var original=Storage.HashFile(reference.FileName);
        int canceled=0;
        for(int i=0;i<5;i++)
        {
            using var stop=new CancellationTokenSource();
            if(i==0)stop.Cancel();else stop.CancelAfter(8*i);
            try
            {
                using var output=Paint.Render(reference.FileName,s,recipe,s.Upright,stop.Token);
                Expect(output.Width==4000);
            }
            catch(OperationCanceledException) when(stop.IsCancellationRequested){canceled++;}
            Expect(Paint.CachedBytes==0);
        }
        Expect(canceled>0);
        // Truncate only a disposable copy of a valid scan, leaving its header
        // intact. A missing block must not publish a padded or partial photo.
        var broken=FileAt("cut-scan.jpg");
        File.Copy(reference.FileName,broken);
        using(var cut=File.OpenWrite(broken))cut.SetLength(cut.Length/2);
        Reject(()=>{using var frame=Paint.Render(broken,s,recipe,s.Upright);});
        Expect(Paint.CachedBytes==0);
        Compare(reference,recipe,0xffffff);
        Expect(Storage.HashFile(reference.FileName)==original);
        Console.WriteLine($"NATIVE-CHECK renders={renders} pixels={pixels} canceled={canceled} errors=0");
    }
}
