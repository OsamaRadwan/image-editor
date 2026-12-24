using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Editor.Core;
using Editor.Rendering;

namespace Editor.Desktop;

public sealed partial class MainWindow
{
    static async Task<Bitmap?> ReadPasteImage(IClipboard clipboard)
    {
        if(!OperatingSystem.IsWindows())return await clipboard.TryGetBitmapAsync();

        // Stay on the same OLE data object even if another application copies a
        // new image while we are reading a delayed clipboard representation.
        using var transfer=await clipboard.TryGetDataAsync();
        return transfer==null?null:await ReadWindowsTransfer(transfer);
    }

    internal static async Task<Bitmap?> ReadWindowsTransfer(IAsyncDataTransfer transfer)
    {
        var dib=DataFormat.CreateBytesPlatformFormat("CF_DIBV5");
        if(!transfer.Formats.Contains(dib))return await transfer.TryGetBitmapAsync();

        // Prefer PNG with explicit transparency. Some programs offer only a
        // packed DIBV5 (no BMP file header), which the normal bitmap reader can
        // reject. In that case validate the packed data before creating pixels.
        bool png=transfer.Formats.Any(x=>x.Identifier is "PNG" or "image/png");
        if(png)
        {
            try
            {
                var result=await transfer.TryGetBitmapAsync();
                if(result!=null)return result;
            }
            catch(Exception ex) when(ex is ArgumentException or InvalidDataException or NotSupportedException){ }
        }
        var bytes=await transfer.TryGetValueAsync(dib);
        if(bytes==null)return png?null:await transfer.TryGetBitmapAsync();
        if(bytes.Length>=124&&BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(52))==0&&
            transfer.Formats.Any(x=>x.Identifier=="CF_DIB"))
            return await transfer.TryGetBitmapAsync();
        return await Task.Run(()=>DecodeDibV5(bytes));
    }

    internal static Bitmap DecodeDibV5(byte[] bytes,long? budget=null)
    {
        const int header=124;
        uint Field(int offset)=>BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset,4));
        void Validate(bool condition)=>Rules.Require(condition,S.ErrorDecode);
        Validate(bytes.Length>=header&&Field(0)==header&&Field(12)==0x00200001&&Field(16) is 3 or 6);
        int width=(int)Field(4),height=(int)Field(8);
        Validate(height!=int.MinValue);
        var size=new SizeI(width,Math.Abs(height));
        Rules.CheckSize(size);
        MemoryPlan.Admit(size,size,false,true,budget);
        int stride=checked(width*4),length=checked(stride*size.H);
        // Only contiguous 32-bit BGRA, sRGB or Windows color space, explicit
        // alpha, no palette, linked profile, extra image or custom offsets.
        Validate(Field(32)==0&&Field(40)==0x00ff0000&&Field(44)==0x0000ff00&&
            Field(48)==0x000000ff&&Field(52)==0xff000000&&Field(56) is 0x73524742 or 0x57696e20&&
            Field(112)==0&&Field(116)==0&&Field(120)==0&&
            (Field(20)==0||Field(20)==length)&&bytes.Length-header>=length&&bytes.Length-header-length<4096);

        // Windows drawing surfaces normally carry premultiplied colors. If a
        // color channel exceeds alpha, the producer supplied straight pixels.
        bool straight=false;
        var payload=bytes.AsSpan(header,length);
        for(int i=0;i<payload.Length;i+=4)
        {
            byte a=payload[i+3];
            if(payload[i]>a||payload[i+1]>a||payload[i+2]>a){straight=true;break;}
        }
        var bitmap=new WriteableBitmap(new PixelSize(width,size.H),new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Premul);
        try
        {
            using var target=bitmap.Lock();
            var row=straight?new byte[stride]:null;
            for(int y=0;y<size.H;y++)
            {
                int start=header+(height<0?y:size.H-1-y)*stride;
                nint output=target.Address+target.RowBytes*y;
                if(row==null){Marshal.Copy(bytes,start,output,stride);continue;}
                bytes.AsSpan(start,stride).CopyTo(row);
                for(int i=0;i<stride;i+=4)
                {
                    int a=row[i+3];
                    for(int c=i;c<i+3;c++)row[c]=(byte)((row[c]*a+127)/255);
                }
                Marshal.Copy(row,0,output,stride);
            }
            return bitmap;
        }
        catch{bitmap.Dispose();throw;}
    }

    sealed class ClipboardPixels(SkiaSharp.SKBitmap pixels) : Avalonia.Platform.ILockedFramebuffer
    {
        public IntPtr Address=>pixels.GetPixels();
        public PixelSize Size=>new(pixels.Width,pixels.Height);
        public int RowBytes=>pixels.RowBytes;
        public Vector Dpi=>new(96,96);
        public Avalonia.Platform.PixelFormat Format=>Avalonia.Platform.PixelFormat.Bgra8888;
        public Avalonia.Platform.AlphaFormat AlphaFormat=>Avalonia.Platform.AlphaFormat.Premul;
        public void Dispose(){ } // The enclosing scope owns the SKBitmap.
    }
    internal static void ReadClipboardBitmap(Bitmap image,SkiaSharp.SKBitmap pixels)
    {
        var size=image.PixelSize;
        if(size.Width!=pixels.Width||size.Height!=pixels.Height||
            pixels.ColorType!=SkiaSharp.SKColorType.Bgra8888||pixels.AlphaType!=SkiaSharp.SKAlphaType.Premul)
            throw new InvalidDataException(S.ErrorDecode);

        // A 24-bit Windows DIB can arrive as BGRX with a zero padding byte.
        // Its alpha is explicitly opaque. Premultiplying by the padding byte
        // would erase the colors before we could restore opacity.
        bool swap=image.Format==Avalonia.Platform.PixelFormat.Rgba8888;
        if(image.AlphaFormat==Avalonia.Platform.AlphaFormat.Opaque&&
            (image.Format==Avalonia.Platform.PixelFormat.Bgra8888||swap))
        {
            int stride=pixels.RowBytes;
            image.CopyPixels(new PixelRect(size),pixels.GetPixels(),checked(stride*size.Height),stride);
            var destination=pixels.GetPixelSpan();
            for(int y=0;y<size.Height;y++)
            {
                var row=destination.Slice(y*stride,size.Width*4);
                if(swap)
                    for(int i=0;i<row.Length;i+=4)(row[i],row[i+2])=(row[i+2],row[i]);
                for(int i=3;i<row.Length;i+=4)row[i]=255;
            }
            return;
        }
        using var target=new ClipboardPixels(pixels);
        image.CopyPixels(target);
    }
}
