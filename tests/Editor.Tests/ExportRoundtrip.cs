using Editor.Core;
using Editor.Desktop.Text;
using Editor.Export;
using Editor.Persistence;
using Editor.Rendering;
using SkiaSharp;

internal static partial class Program
{
    // The regular suite checks all EXIF transforms in memory. This suite goes through
    // actual publication and reopening for every encoding and for a crop through text.
    static void ExportOrientations()
    {
        byte[] first=Data(160,100,true);
        var exchange=Environment.GetEnvironmentVariable("IE_TEST_EXCHANGE")??Root;
        string dir=Path.Combine(exchange,"orientations");
        Directory.CreateDirectory(dir);
        for(int orientation=1;orientation<=8;orientation++)
        {
            var draft=Import(WithOrientation(first,orientation),"camera.jpg");
            var doc=draft.Document;
            string hash=Storage.HashFile(draft.FileName);
            SizeI size=orientation>=5?new(100,160):new(160,100);
            Expect(doc.Source.Exif==orientation&&doc.Source.Upright==size);
            foreach(var format in Enum.GetValues<OutputKind>())
            {
                var settings=new OutputOptions(format,size,95);
                string path=Path.Combine(dir,$"exif-{orientation}-{format}{settings.Extension}");
                var stored=Publish.Export(Paint,Destination.Prepare(path,true,Loc),draft,doc,settings,default);
                Expect(stored.Status==Stage.Succeeded&&stored.Bytes==new FileInfo(path).Length);
                using var fs=File.OpenRead(path);
                var reopened=Store.Import(fs,Path.GetFileName(path),path,false);
                var input=reopened.Document.Source;
                Expect(input.Raw==size&&input.Exif==1&&input.Mime==settings.Mime);
                using var shown=Paint.Render(reopened.FileName,input,Recipe.Original,size);
                Expect(shown.Width==size.W&&shown.Height==size.H);
                Paint.Dispose();Store.Delete(reopened.Key);
            }
            Expect(Storage.HashFile(draft.FileName)==hash);
            Store.Delete(draft.Key);
        }
    }
    static void EditedCrop()
    {
        var draft=Import(Data(800,600),"scene.png");
        var doc=draft.Document;
        var mark=Mark.New(MarkKind.Text,new(400,300),680,160,0xFFFFFF,1) with{
            Text="Across the crop\nعبر حدود الصورة ١٢٣",FontSize=48,Alignment=Justify.Center,Bold=true};
        mark=mark with{Height=TextRasterizer.Measure(mark)};
        var recipe=Recipe.Original.Upsert(mark);
        var history=new History(recipe,doc.Source.Upright);
        var box=new Box(400,170,311,265);
        var clipped=recipe with{Crop=Crop.From(box,doc.Source.Upright)};
        Expect(history.Commit(clipped));
        var cropDoc=doc.Update(history.Current,1);
        Expect(cropDoc.Export.Size==box.Size);
        var output=FileAt("text-crop.png");
        var receipt=Publish.Export(Paint,Destination.Prepare(output,false,Loc),draft,cropDoc,cropDoc.Export,default);
        Expect(receipt.Status==Stage.Succeeded);
        using var cropped=SKBitmap.Decode(output);
        using var full=Paint.Render(draft.FileName,doc.Source,recipe,doc.Source.Upright);
        Expect(cropped.Width==box.W&&cropped.Height==box.H);
        int ink=0,left=0,maxDifference=0;
        static bool White(SKColor c)=>c.Red>245&&c.Green>245&&c.Blue>245;
        for(int y=0;y<box.H;y++)
        for(int x=0;x<box.W;x++)
        {
            var a=cropped.GetPixel(x,y);
            var b=full.GetPixel(x+box.X,y+box.Y);
            maxDifference=Math.Max(maxDifference,Math.Abs(a.Alpha-b.Alpha));
            if(a.Alpha==255&&b.Alpha==255)
            {
                maxDifference=Math.Max(maxDifference,Math.Abs(a.Red-b.Red));
                maxDifference=Math.Max(maxDifference,Math.Abs(a.Green-b.Green));
                maxDifference=Math.Max(maxDifference,Math.Abs(a.Blue-b.Blue));
            }
            if(White(a))ink++;
            if(White(full.GetPixel(box.X-1-x,y+box.Y)))left++;
        }
        Expect(ink>250&&left>250&&maxDifference<=1,"Text must span and align across the crop edge");
        string saved=FileAt("cropped.imedproj");
        Publish.Save(Destination.Prepare(saved,false,Loc),draft,cropDoc,Fonts,default);
        var imported=Package.Read(saved,null,Fonts);
        Expect(imported.Recipe.Crop==clipped.Crop&&imported.Recipe.Marks[0].Text==mark.Text);
        Expect(history.Undo()&&history.Current==recipe&&history.Redo()&&history.Current==clipped);
        var expanded=imported.Recipe with{Crop=Crop.All};
        using var restored=Paint.Render(draft.FileName,doc.Source,expanded,doc.Source.Upright);
        Expect(full.GetPixelSpan().SequenceEqual(restored.GetPixelSpan()),"Expanded text must match the pre-crop pixels");
        var revised=expanded.Upsert(expanded.Marks[0] with{Text="Still editable"});
        Expect(revised.Marks.Length==1&&revised.Marks[0].Id==mark.Id&&revised.Marks[0].Text=="Still editable");
    }
}
