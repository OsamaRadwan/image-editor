using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;
using Avalonia.Threading;
using Editor.Core;
using Editor.Rendering;
using SkiaSharp;

namespace Editor.Desktop.Text;

public sealed class TextRasterizer : ITextRasterizer
{
    public static readonly FontFamily Fonts=new("avares://ImageEditor/Assets/Fonts#Noto Sans, avares://ImageEditor/Assets/Fonts#Noto Sans Arabic");
    static readonly Lazy<string> Set=new(()=>
    {
        var ids=new List<string>();
        foreach(var font in new[]{"NotoSans","NotoSansArabic"})
        foreach(var style in new[]{"Regular","Bold"})
        {
            using var stream=AssetLoader.Open(new Uri($"avares://ImageEditor/Assets/Fonts/{font}-{style}.ttf"));
            ids.Add($"{font}-{style}@{Convert.ToHexString(SHA256.HashData(stream))}");
        }
        return "1:"+string.Join(",",ids);
    });
    public static string FontSet=>Set.Value;
    static readonly FontFamily Latin=new("avares://ImageEditor/Assets/Fonts#Noto Sans");
    static readonly FontFamily Arabic=new("avares://ImageEditor/Assets/Fonts#Noto Sans Arabic");
    public static bool Supported(Mark m)
    {
        var weight=m.Bold?FontWeight.Bold:FontWeight.Normal;
        var latin=new Typeface(Latin,FontStyle.Normal,weight).GlyphTypeface.CharacterToGlyphMap;
        var arabic=new Typeface(Arabic,FontStyle.Normal,weight).GlyphTypeface.CharacterToGlyphMap;
        foreach(var rune in m.Text.EnumerateRunes())
        {
            int c=rune.Value;
            // Directional and joining controls have no visible glyph.
            if(c is 9 or 10 or 13 or 0x61c or >=0x200b and <=0x200f or >=0x2028 and <=0x202e
                or 0x2060 or >=0x2066 and <=0x2069 or 0xfeff)continue;
            if(!latin.ContainsGlyph(c)&&!arabic.ContainsGlyph(c))return false;
        }
        return true;
    }
    static FlowDirection Direction(string text)
    {
        foreach(char c in text)
        {
            if(!char.IsLetter(c))continue;
            return c is >= '\u0590' and <= '\u08FF'?FlowDirection.RightToLeft:FlowDirection.LeftToRight;
        }
        return FlowDirection.LeftToRight;
    }
    static TextLayout Layout(Mark m)
    {
        Rules.Require(Supported(m),S.GlyphProblem);
        var color=Renderer.Color(m.Rgb,m.Opacity);
        var face=new Typeface(Fonts,FontStyle.Normal,m.Bold?FontWeight.Bold:FontWeight.Normal);
        return new TextLayout(m.Text,face,m.FontSize,
            new SolidColorBrush(Color.FromArgb(color.Alpha,color.Red,color.Green,color.Blue)),
            textAlignment:m.Alignment switch {Justify.Right=>TextAlignment.Right,Justify.Center=>TextAlignment.Center,_=>TextAlignment.Left},
            textWrapping:TextWrapping.Wrap,flowDirection:Direction(m.Text),maxWidth:m.Width);
    }
    public static double Measure(Mark m)
    {
        using var layout=Layout(m);
        return Math.Ceiling(layout.Height);
    }
    // Layout and glyph rasterization are UI-affine. Only bounded tiles cross
    // this boundary. A worker owns the destination canvas and image encoding.
    public void Paint(SKCanvas canvas,Mark mark,double scale,CancellationToken token)
    {
        T OnUi<T>(Func<T> f) => Dispatcher.UIThread.CheckAccess()?f():Dispatcher.UIThread.Invoke(f,DispatcherPriority.Normal,token);
        using var layout=OnUi(()=>Layout(mark));
        // A package can claim a smaller box than the real line layout. Check the
        // unscaled dimensions too, so even a sampled preview rejects that input.
        Rules.Require(layout.Height is >0 and <=65536&&Math.Ceiling(mark.Width)*Math.Ceiling(layout.Height)<=64_000_000,S.ErrorTextSize);
        const int tile=1024;
        int w=(int)Math.Ceiling(mark.Width*scale),h=(int)Math.Ceiling(layout.Height*scale);
        Rules.Require(w>0&&h>0&&(long)w*h<=64_000_000,S.ErrorTextSize);
        canvas.Translate((float)(-mark.Width/2),(float)(-mark.Height/2));
        canvas.Scale((float)(1/scale));
        for(int y=0;y<h;y+=tile)
        for(int x=0;x<w;x+=tile)
        {
            token.ThrowIfCancellationRequested();
            var size=new SizeI(Math.Min(tile,w-x),Math.Min(tile,h-y));
            using var pixels=ImageSource.Allocate(size);
            OnUi(()=>
            {
                using var bmp=new RenderTargetBitmap(new PixelSize(size.W,size.H),new Vector(96,96));
                using(var ctx=bmp.CreateDrawingContext())
                using(ctx.PushTransform(Matrix.CreateScale(scale,scale)*Matrix.CreateTranslation(-x,-y)))
                    layout.Draw(ctx,new Point(0,0));
                Rules.Require(bmp.Format==PixelFormat.Bgra8888,S.ErrorTextSurface);
                bmp.CopyPixels(new PixelRect(0,0,size.W,size.H),pixels.GetPixels(),pixels.ByteCount,pixels.RowBytes);
                return true;
            });
            canvas.DrawBitmap(pixels,x,y);
        }
    }
}
