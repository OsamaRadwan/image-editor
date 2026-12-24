using SkiaSharp;

internal static partial class Program
{
    // Generate the app's native icon from the same geometry at each shell scale.
    static void WriteIcon()
    {
        const string folder="src/Editor.Desktop/Assets";
        if(!Directory.Exists(folder))throw new DirectoryNotFoundException("Run from the repository root.");
        byte[] Draw(int size)
        {
            using var b=new SKBitmap(size,size);using var c=new SKCanvas(b);
            c.Clear(SKColors.Transparent);c.Scale(size/256f);
            using var p=new SKPaint{IsAntialias=true};
            using var grad=SKShader.CreateLinearGradient(new(25,12),new(229,220),[new SKColor(136,240,204),new SKColor(31,168,175)],SKShaderTileMode.Clamp);
            p.Shader=grad;c.DrawRoundRect(SKRect.Create(10,10,236,236),56,56,p);
            p.Shader=null;p.Color=new SKColor(14,58,74);c.DrawRoundRect(SKRect.Create(39,48,178,158),25,25,p);
            p.Color=new SKColor(255,207,115);c.DrawCircle(162,92,20,p);
            void Shape(string data,uint color)
            {
                using var path=SKPath.ParseSvgPathData(data);p.Color=new SKColor(color);c.DrawPath(path,p);
            }
            Shape("M52 164 L94 101 Q99 95 105 102 L156 175 L55 175 Q48 174 52 164Z",0xff72dfc0);
            Shape("M107 175 L148 127 Q154 119 160 126 L198 175 Z",0xff42a9b2);
            c.Translate(191,187);c.RotateDegrees(42);
            p.Color=new SKColor(8,70,78);c.DrawRoundRect(SKRect.Create(-22,-68,44,116),12,12,p);
            Shape("M-21 40 H21 L5 73 Q0 82 -5 73 Z",0xff08464e);
            p.Color=SKColors.White;c.DrawRoundRect(SKRect.Create(-15,-62,30,100),7,7,p);
            Shape("M-15 37 H15 L0 66 Z",0xffffdc98);
            Shape("M-7 54 H7 L0 66 Z",0xff102c40);
            p.Color=new SKColor(8,70,78);c.DrawRect(-17,-45,34,6,p);
            using var png=b.Encode(SKEncodedImageFormat.Png,100);return png.ToArray();
        }
        int[] sizes=[16,24,32,48,64,128,256];var files=sizes.Select(Draw).ToArray();
        File.WriteAllBytes(Path.Combine(folder,"ImageEditor.png"),files[^1]);
        using var writer=new BinaryWriter(File.Create(Path.Combine(folder,"ImageEditor.ico")));
        writer.Write((short)0);writer.Write((short)1);writer.Write((short)sizes.Length);
        int offset=6+sizes.Length*16;
        for(int i=0;i<sizes.Length;i++)
        {
            writer.Write((byte)sizes[i]);writer.Write((byte)sizes[i]);writer.Write((short)0);
            writer.Write((short)1);writer.Write((short)32);
            writer.Write(files[i].Length);writer.Write(offset);offset+=files[i].Length;
        }
        foreach(var png in files)writer.Write(png);
    }
}
