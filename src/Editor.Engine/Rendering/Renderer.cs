using Editor.Core;
using SkiaSharp;
using static Editor.Core.Rules;

namespace Editor.Rendering;

public interface ITextRasterizer
{
    void Paint(SKCanvas canvas,Mark mark,double scale,CancellationToken token);
}

// Use one serialized renderer per workspace. The immutable decode cache is never a UI bitmap.
public sealed class Renderer(ITextRasterizer? text=null) : IDisposable
{
    SKBitmap? decoded;
    string? cachedFile;
    double cachedScale;
    public long CachedBytes=>decoded==null?0:(long)decoded.RowBytes*decoded.Height;
    public void ReleaseLarge(){if(CachedBytes>32*MiB)Dispose();}
    static readonly SKSamplingOptions Linear=new(SKFilterMode.Linear,SKMipmapMode.None);
    public void Dispose(){decoded?.Dispose();decoded=null;cachedFile=null;}
    public static SKColor Color(uint rgb,int opacity=100) => new((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,(byte)SizeI.Round(opacity*2.55));
    public SKBitmap Render(string path,SourceInfo info,Recipe recipe,SizeI size,CancellationToken token=default,uint? matte=null,bool clipboard=false,bool preview=false)
    {
        Check(recipe,info.Upright);
        SizeI native=recipe.Output(info.Upright);
        Require(size.W>=1&&size.H>=1&&size.W<=native.W&&size.H<=native.H,S.ErrorOutputSize);
        bool hasText=recipe.Marks.Any(m=>m.Kind==MarkKind.Text);
        double scale=Math.Max((double)size.W/native.W,(double)size.H/native.H);
        token.ThrowIfCancellationRequested();
        var crop=recipe.Pose.Forward(recipe.Crop.Pixels(info.Upright),info.Upright);
        bool filtered=recipe.Adjust!=default||recipe.Filter.Strength!=0;
        int workers=preview&&filtered&&!clipboard&&matte==null&&size.Area>=400_000&&size.Longest<=2048
            ?Math.Clamp(Environment.ProcessorCount-1,1,6):1;
        var background=matte is uint rgb?Color(rgb):SKColors.Transparent;
        var matrix=filtered?PhotoColor.Matrix(recipe.Filter,recipe.Adjust):null;
        void Position(SKCanvas canvas)
        {
            canvas.Scale((float)size.W/native.W,(float)size.H/native.H);
            canvas.Translate(-crop.X,-crop.Y);
            Transform(canvas,recipe.Pose,info.Upright);
        }
        void DrawPhoto(SKCanvas canvas,SKImage image,SKRect bounds)
        {
            canvas.Save();
            Transform(canvas,Pose.FromExif(info.Exif),info.Raw);
            using var filter=matrix==null?null:SKColorFilter.CreateColorMatrix(matrix);
            using var paint=new SKPaint{ColorFilter=filter};
            canvas.DrawImage(image,bounds,Linear,paint);
            canvas.Restore();
        }
        // Only native integer geometry can be split without sampler overlap.
        // Keep the same admission limits and full output surface as other exports.
        SKBitmap? photo=!preview&&!clipboard&&info.Mime=="image/jpeg"&&native==size
            ?JpegRows(path,info,size,hasText,background,Position,DrawPhoto,token):null;
        using var image=photo==null
            ?SKImage.FromBitmap(Decode(path,info,size,scale,hasText,clipboard,token))??throw new InsufficientMemoryException(S.ErrorImageMemory)
            :null;
        var target=photo??ImageSource.Allocate(size);
        try
        {
            var rect=SKRect.Create(info.Raw.W,info.Raw.H);
            if(image!=null&&workers>1)
            {
                target.Erase(background);
                DrawRows(target,size,workers,token,canvas=>{Position(canvas);DrawPhoto(canvas,image,rect);});
            }
            using var c=new SKCanvas(target);
            if(image!=null&&workers==1)c.Clear(background);
            Position(c);
            if(image!=null&&workers==1)DrawPhoto(c,image,rect);
            foreach(var m in recipe.Marks)
            {
                token.ThrowIfCancellationRequested();
                c.Save(); c.Translate((float)m.Center.X,(float)m.Center.Y); c.RotateDegrees((float)m.Angle);
                if(m.Mirror)c.Scale(-1,1);
                if(m.Kind==MarkKind.Text)
                {
                    if(text==null)throw new InvalidOperationException(S.ErrorTextRender);
                    text.Paint(c,m,scale,token);
                }
                else DrawInk(c,m);
                c.Restore();
            }
            c.Flush();token.ThrowIfCancellationRequested();
            return target;
        }
        catch {target.Dispose();throw;}
    }
    // Decode up to 1 MiB of input rows at a time into a reusable block. Draw
    // them immediately into the CPU output. No partially decoded photo is returned.
    SKBitmap? JpegRows(string path,SourceInfo info,SizeI size,bool text,SKColor background,
        Action<SKCanvas> position,Action<SKCanvas,SKImage,SKRect> draw,CancellationToken token)
    {
        Dispose();
        using var input=File.OpenRead(path);
        using var codec=SKCodec.Create(input)??throw new InvalidDataException(S.ErrorSourceOpen);
        var raw=info.Raw;
        Require(codec.Info.Width==raw.W&&codec.Info.Height==raw.H&&codec.EncodedFormat==SKEncodedImageFormat.Jpeg,S.ErrorChanged);
        MemoryPlan.Admit(raw,size,text,cap:MemoryPlan.Available()-MemoryPlan.Reserve(info));
        var status=codec.StartScanlineDecode(ImageSource.Format(raw));
        if(status is SKCodecResult.Unimplemented or SKCodecResult.InvalidConversion)return null;
        Require(status==SKCodecResult.Success,S.ErrorDecodeData+status+").");
        if(codec.ScanlineOrder!=SKCodecScanlineOrder.TopDown)return null;
        int rows=Math.Clamp((int)MiB/(raw.W*4),1,Math.Min(256,raw.H));
        using var block=ImageSource.Allocate(new(raw.W,rows));
        var target=ImageSource.Allocate(size);
        try
        {
            using var canvas=new SKCanvas(target);
            canvas.Clear(background);
            position(canvas);
            for(int y=0;y<raw.H;y+=rows)
            {
                token.ThrowIfCancellationRequested();
                int count=Math.Min(rows,raw.H-y);
                int read=codec.GetScanlines(block.GetPixels(),count,block.RowBytes);
                Require(read==count,S.ErrorDecodeData+SKCodecResult.IncompleteInput+").");
                using var band=SKImage.FromPixels(ImageSource.Format(new(raw.W,count)),block.GetPixels(),block.RowBytes)
                    ??throw new InsufficientMemoryException(S.ErrorImageMemory);
                draw(canvas,band,SKRect.Create(0,y,raw.W,count));
                canvas.Flush();
            }
            return target;
        }
        catch{target.Dispose();throw;}
    }
    // Each CPU canvas wraps the same newly allocated output with a disjoint
    // integer clip. Keep global coordinates for identical sampling at every seam.
    // The source is immutable. All workers finish before any annotation or UI use.
    static void DrawRows(SKBitmap target,SizeI size,int workers,CancellationToken token,Action<SKCanvas> draw)
    {
        var pixels=target.GetPixels();
        int stride=target.RowBytes;
        var spec=ImageSource.Format(size);
        var options=new ParallelOptions{MaxDegreeOfParallelism=workers,CancellationToken=token};
        try
        {
            Parallel.For(0,workers,options,i=>{
                token.ThrowIfCancellationRequested();
                using var part=SKSurface.Create(spec,pixels,stride)??throw new InsufficientMemoryException(S.ErrorImageMemory);
                var canvas=part.Canvas;
                canvas.ClipRect(new SKRect(0,i*size.H/workers,size.W,(i+1)*size.H/workers),SKClipOperation.Intersect,false);
                draw(canvas);
                canvas.Flush();
            });
        }
        catch(AggregateException e) when(e.InnerExceptions.All(x=>x is OutOfMemoryException))
        {throw new InsufficientMemoryException(S.ErrorImageMemory,e);}
        finally{GC.KeepAlive(target);}
    }
    SKBitmap Decode(string path,SourceInfo info,SizeI output,double scale,bool textNeeded,bool clipboard,CancellationToken ct)
    {
        if(decoded!=null&&cachedFile==path&&cachedScale>=scale)
        {
            try {MemoryPlan.Admit(new(decoded.Width,decoded.Height),output,textNeeded,clipboard);return decoded;}
            catch(InsufficientMemoryException){Dispose();}
        }
        Dispose();
        using var input=File.OpenRead(path);
        using var codec=SKCodec.Create(input)??throw new InvalidDataException(S.ErrorSourceOpen);
        Require(codec.Info.Width==info.Raw.W&&codec.Info.Height==info.Raw.H,S.ErrorChanged);
        SizeI wanted=MemoryPlan.Sample(codec,info.Raw,scale);
        for(;;)
        {
            ct.ThrowIfCancellationRequested();
            // Progressive libjpeg can retain DCT coefficients for the entire encoded size.
            long reserve=MemoryPlan.Reserve(info);
            MemoryPlan.Admit(wanted,output,textNeeded,clipboard,MemoryPlan.Available()-reserve);
            var pixels=ImageSource.Allocate(wanted);
            try
            {
                var result=codec.GetPixels(pixels.Info,pixels.GetPixels(),pixels.RowBytes,SKCodecOptions.Default);
                if(result==SKCodecResult.InvalidScale&&wanted!=info.Raw){pixels.Dispose();wanted=info.Raw;continue;}
                Require(result==SKCodecResult.Success,S.ErrorDecodeData+result+").");
                pixels.SetImmutable();cachedFile=path;cachedScale=wanted==info.Raw?1:scale;decoded=pixels;return pixels;
            }
            catch {pixels.Dispose();throw;}
        }
    }
    static void Transform(SKCanvas canvas,Pose pose,SizeI size)
    {
        var zero=pose.Forward(default(Vec),size);
        canvas.Translate((float)zero.X,(float)zero.Y);
        canvas.RotateDegrees(90*pose.Turns);
        if(pose.Mirror)canvas.Scale(-1,1);
    }
    static void DrawInk(SKCanvas canvas,Mark m)
    {
        using var paint=new SKPaint{IsAntialias=true,Color=Color(m.Rgb,m.Opacity),StrokeWidth=(float)m.Stroke,
            StrokeCap=SKStrokeCap.Round,StrokeJoin=SKStrokeJoin.Round,Style=m.Fill&&m.Kind is MarkKind.Rectangle or MarkKind.Ellipse ? SKPaintStyle.Fill:SKPaintStyle.Stroke};
        var rect=SKRect.Create((float)(-m.Width/2),(float)(-m.Height/2),(float)m.Width,(float)m.Height);
        if(m.Kind==MarkKind.Rectangle)canvas.DrawRect(rect,paint);
        else if(m.Kind==MarkKind.Ellipse)canvas.DrawOval(rect,paint);
        else
        {
            var a=m.Points[0];
            if(m.Points.Length==1){paint.Style=SKPaintStyle.Fill;canvas.DrawCircle((float)a.X,(float)a.Y,(float)m.Stroke/2,paint);return;}
            using var path=new SKPath();path.MoveTo((float)a.X,(float)a.Y);
            foreach(var p in m.Points.AsSpan()[1..])path.LineTo((float)p.X,(float)p.Y);
            if(m.Kind==MarkKind.Arrow)
            {
                var end=m.Points[1];var d=a-end;double len=d.Length();
                var head=d*(Math.Min(len*.45,Math.Max(5*m.Stroke,8))/Math.Max(len,.001));
                var left=end+head.Rotate(28);var right=end+head.Rotate(-28);
                path.MoveTo((float)left.X,(float)left.Y);path.LineTo((float)end.X,(float)end.Y);path.LineTo((float)right.X,(float)right.Y);
            }
            canvas.DrawPath(path,paint);
        }
    }
    public static void Encode(SKBitmap bitmap,OutputOptions opt,Stream destination)
    {
        Require(bitmap.Width==opt.Size.W&&bitmap.Height==opt.Size.H,S.ErrorOutputChanged);
        using var pix=bitmap.PeekPixels()??throw new InvalidOperationException(S.ErrorReadPixels);
        bool ok=opt.Kind switch {
            OutputKind.Png=>pix.Encode(destination,SKEncodedImageFormat.Png,100),
            OutputKind.Jpeg=>pix.Encode(destination,new SKJpegEncoderOptions(opt.Quality)),
            OutputKind.WebpLossless=>pix.Encode(destination,new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless,75)),
            OutputKind.WebpLossy=>pix.Encode(destination,new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy,opt.Quality)),
            _=>false
        };
        if(!ok)throw new IOException(S.ErrorEncoding);
    }
}
