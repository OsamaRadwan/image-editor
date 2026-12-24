using System.Text;
using System.Text.Json;
using Editor.Core;
using Editor.Desktop.Text;
using Editor.Export;
using Editor.Persistence;
using Editor.Rendering;
using SkiaSharp;
using static Editor.Core.Rules;

internal static partial class Program
{
    static string Fixtures=>Environment.GetEnvironmentVariable("IE_FIXTURES")??Path.Combine(AppContext.BaseDirectory,"Fixtures");
    static void Compatibility()
    {
        // Golden file written by the earlier Windows preview. Never generate a replacement
        // with the current writer, which could conceal an incompatible schema change.
        string previewPath=Path.Combine(Fixtures,"preview-v0.1.imedproj");
        const string previewHash="642E1AD2066B90AE0F4A8A782A44C7ECAD85388055D71FDE2F5963A573F37CCA";
        Expect(Storage.HashFile(previewPath)==previewHash,"preview fixture changed");
        using(var previewFile=File.OpenRead(previewPath))
        {
            var draft=Store.Import(previewFile,"preview.imedproj",previewPath,true);
            var manifest=draft.Document;
            var original=manifest.Recipe;
            Expect(original.Output(manifest.Source.Upright)==new SizeI(800,600));
            Expect(original.Marks is [{Kind:MarkKind.Text},{Kind:MarkKind.Rectangle}]);
            Expect(original.Marks[0].Text.Contains("١٢٣"));
            var edited=manifest.Update(original with{Pose=new Pose(1,false)},manifest.Revision+1);
            string updated=FileAt("updated.imedproj");
            Publish.Save(Destination.Prepare(updated,false,Loc,previewPath),draft,edited,Fonts,default);
            var next=Package.Read(updated,null,Fonts);
            Expect(next.Recipe.Output(next.Source.Upright)==new SizeI(600,800)&&next.Source.Sha256==manifest.Source.Sha256);
            Expect(next.Recipe.Marks[0].Text==original.Marks[0].Text);
            Expect(Storage.HashFile(previewPath)==previewHash,"preview source must stay intact");
            Store.Delete(draft.Key);
        }
        using var table=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Fixtures,"reference.json")));
        var root=table.RootElement;
        foreach(var pair in root.GetProperty("sha256").EnumerateObject())
        {
            string file=Path.Combine(Fixtures,pair.Name);
            Expect(string.Equals(pair.Value.GetString(),Storage.HashFile(file),StringComparison.OrdinalIgnoreCase),pair.Name);
            Draft Read()
            {
                using var f=File.OpenRead(file);
                return Store.Import(f,pair.Name,file,false);
            }
            try
            {
                if(pair.Name.StartsWith("reject-",StringComparison.Ordinal))
                {
                    int count=Store.List().Count;
                    Reject(()=>Read());
                    Expect(Store.List().Count==count,pair.Name);
                    continue;
                }
                var draft=Read();
                var m=draft.Document;
                Expect(m.Source.Raw==new SizeI(192,120),pair.Name);
                using var output=Paint.Render(draft.FileName,m.Source,m.Recipe,m.Source.Upright);
                var info=ImageSource.Details(m.Source);
                bool p3=pair.Name.StartsWith("display-p3",StringComparison.Ordinal);
                if(pair.Name=="progressive.jpg")Expect(info.Progressive);
                if(p3)
                {
                    Expect(info.ConvertedToSrgb,"P3 disclosure "+pair.Name);
                    Expect(ImageSource.Details(Store.Open(draft.Key).Document.Source).ConvertedToSrgb);
                }
                if(p3||pair.Name is "progressive.jpg" or "srgb.png" or "srgb-cicp.png" or "rgb24.bmp")
                {
                    var expected=root.GetProperty(p3?"p3":"raw");
                    for(int n=0;n<4;n++)
                    {
                        SKColor patch=output.GetPixel(n*48+24,30);
                        var e=expected[n];int tolerance=pair.Name.EndsWith(".jpg",StringComparison.Ordinal)?6:2;
                        Expect(Math.Abs(patch.Red-e[0].GetInt32())<=tolerance&&Math.Abs(patch.Green-e[1].GetInt32())<=tolerance
                            &&Math.Abs(patch.Blue-e[2].GetInt32())<=tolerance,pair.Name+" "+patch+" expected "+e);
                    }
                }
                Paint.Dispose();Store.Delete(draft.Key);
            }
            catch(Exception e){throw new InvalidOperationException("Fixture "+pair.Name,e);}
        }
        var dir=Environment.GetEnvironmentVariable("IE_TEST_EXCHANGE")??Root;
        Directory.CreateDirectory(dir);
        foreach(string name in new[]{"edges.png","progressive.jpg","display-p3.png"})
        {
            var f=Path.Combine(Fixtures,name);
            using var input=File.OpenRead(f);
            var draft=Store.Import(input,name,f,false);
            var doc=draft.Document;
            foreach(var format in Enum.GetValues<OutputKind>())
            {
                var opt=new OutputOptions(format,doc.Source.Raw,96,0xf3e1c7);
                string path=Path.Combine(dir,Path.GetFileNameWithoutExtension(name)+"-"+format+opt.Extension);
                var dst=Destination.Prepare(path,true,Loc,f);
                var receipt=Publish.Export(Paint,dst,draft,doc,opt,default);
                var bytes=File.ReadAllBytes(receipt.Target);
                Expect(bytes.AsSpan().IndexOf("v1 synthetic camera"u8)<0&&bytes.AsSpan().IndexOf("private-location-test"u8)<0);
                using var file=File.OpenRead(path);
                using var result=SKBitmap.Decode(file);
                Expect(result.Width==192&&result.Height==120&&receipt.Bytes==bytes.Length);
                if(name=="edges.png")
                    Expect(result.GetPixel(0,0).Alpha==(format==OutputKind.Jpeg?255:0));
                if(name=="display-p3.png")Expect(result.GetPixel(24,30).Red is >=178 and <=190);
            }
            Paint.Dispose();Store.Delete(draft.Key);
        }
        var panorama=Import(Data(16000,256,true));
        using(var result=Paint.Render(panorama.FileName,panorama.Document.Source,panorama.Document.Recipe,new SizeI(1024,16)))
            Expect(result.Width==1024&&result.Height==16);
        Paint.Dispose();
        Reject(()=>MemoryPlan.CheckEncoder(new OutputOptions(OutputKind.WebpLossless,new(8000,6000))));
    }
}
