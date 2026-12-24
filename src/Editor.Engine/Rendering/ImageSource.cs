using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Editor.Core;
using SkiaSharp;
using static Editor.Core.Rules;

namespace Editor.Rendering;

public sealed record ImageDetails(bool Progressive=false,bool ConvertedToSrgb=false);
public static class ImageSource
{
    public static string Formats => S.ErrorFormats;
    public static readonly SKColorSpace Srgb=SKColorSpace.CreateSrgb();
    static readonly ConditionalWeakTable<SourceInfo,ImageDetails> Metadata=new();
    public static ImageDetails Details(SourceInfo source)=>Metadata.TryGetValue(source,out var details)?details:new();
    public static SourceInfo Inspect(string file,string name,string hash)
    {
        using var input=File.OpenRead(file);
        long bytes=input.Length;
        Require(bytes is >0 and <=256*MiB,S.ErrorEncodedSize);
        bool progressive=Containers.Check(input);
        input.Position=0;
        using var c=SKCodec.Create(input)??throw new InvalidDataException(S.ErrorDecode+Formats);
        var mime=c.EncodedFormat switch {
            SKEncodedImageFormat.Jpeg=>"image/jpeg", SKEncodedImageFormat.Png=>"image/png",
            SKEncodedImageFormat.Webp=>"image/webp",SKEncodedImageFormat.Bmp=>"image/bmp",
            _=> throw new InvalidDataException(Formats)
        };
        var raw=new SizeI(c.Info.Width,c.Info.Height);
        CheckSize(raw);
        Require(c.FrameCount<=1,S.ErrorAnimation);
        int exif=(int)c.EncodedOrigin;
        var source=new SourceInfo(name,mime,bytes,hash,raw,exif,Pose.FromExif(exif).Output(raw));
        Metadata.Add(source,new(progressive,c.Info.ColorSpace is {IsSrgb:false}));
        return source;
    }
    public static SKImageInfo Format(SizeI size) => new(size.W,size.H,SKColorType.Bgra8888,SKAlphaType.Premul,Srgb);
    public static SKBitmap Allocate(SizeI size)
    {
        var bitmap=new SKBitmap();
        if(!bitmap.TryAllocPixels(Format(size))) {bitmap.Dispose(); throw new InsufficientMemoryException(S.ErrorAllocation);}
        return bitmap;
    }
}

public static class MemoryPlan
{
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length,Load;
        public ulong Total,Free,PageTotal,PageFree,VirtualTotal,VirtualFree,Extended;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus memory);
    // glibc can retain the large freed preview buffers in multiple worker arenas.
    // Return wholly unused pages at document or large export boundaries, off the UI thread.
    // This is an optional allocator hint. It cannot release live images or collect managed objects.
    [DllImport("libc",EntryPoint="malloc_trim")]
    static extern int Trim(nuint pad);
    public static void ReleaseFreePages()
    {
        if(!OperatingSystem.IsLinux())return;
        try{_ = Trim(0);}
        catch(Exception e) when(e is EntryPointNotFoundException or DllNotFoundException){ }
    }
    public static long Limit(long total,long free) => total<=0||free<=0 ? 256*MiB : Math.Min(512*MiB,Math.Min(total/100*15,free/2));
    public static long Available()
    {
        if(OperatingSystem.IsWindows())
        {
            var m=new MemoryStatus{Length=(uint)Marshal.SizeOf<MemoryStatus>()};
            if(GlobalMemoryStatusEx(ref m))return Limit((long)m.Total,(long)m.Free);
        }
        if(OperatingSystem.IsLinux())
        {
            try {
                var lines=File.ReadAllLines("/proc/meminfo");
                long Read(string k)=>long.Parse(lines.First(l=>l.StartsWith(k,StringComparison.Ordinal)).Split(' ',StringSplitOptions.RemoveEmptyEntries)[1])*1024;
                return Limit(Read("MemTotal:"),Read("MemAvailable:"));
            } catch(Exception e) when(e is IOException or InvalidOperationException or UnauthorizedAccessException or FormatException) { }
        }
        return 256*MiB;
    }
    public static long Pixels(SizeI size) => checked((long)ImageSource.Format(size).RowBytes*size.H);
    public static void CheckEncoder(OutputOptions settings,long? cap=null)
    {
        // WebP requires a full encoder picture, working planes and analysis tables.
        // Reserve these separately even when the source decode has already been released.
        long bytesPerPixel=settings.Kind switch{OutputKind.WebpLossless=>28,OutputKind.WebpLossy=>14,_=>4};
        if(checked(bytesPerPixel*settings.Size.Area+64*MiB)>(cap??Available()))
            throw new InsufficientMemoryException(S.ErrorEncoderMemory);
    }
    internal static SizeI Sample(SKCodec codec,SizeI raw,double scale)
    {
        var sample=codec.GetScaledDimensions((float)scale);
        return sample.Width>=1&&sample.Height>=1&&sample.Width<=raw.W&&sample.Height<=raw.H
            ? new SizeI(sample.Width,sample.Height) : raw;
    }
    internal static long Reserve(SourceInfo info)=>ImageSource.Details(info).Progressive?checked(info.Raw.Area*6):0;
    // Return the requested output, an explicit smaller candidate, or no safe plan.
    // Only query native sample sizes here. Decoding must admit its real allocation again.
    public static SizeI? Propose(string path,Manifest document,OutputOptions settings,bool clipboard,
        long? budget=null,bool smaller=false)
    {
        var info=document.Source;
        var native=document.Recipe.Output(info.Upright);
        CheckOutput(settings,native);
        long cap=budget??Available();
        long reserve=Reserve(info);
        bool text=document.Recipe.Marks.Any(m=>m.Kind==MarkKind.Text);
        using var file=File.OpenRead(path);
        using var codec=SKCodec.Create(file)??throw new InvalidDataException(S.ErrorSourceOpen);
        Require(codec.Info.Width==info.Raw.W&&codec.Info.Height==info.Raw.H,S.ErrorChanged);
        var size=settings.Size;
        while(true)
        {
            if(!smaller)
            {
                double scale=Math.Max((double)size.W/native.W,(double)size.H/native.H);
                var sample=Sample(codec,info.Raw,scale);
                try
                {
                    Admit(sample,size,text,clipboard,cap-reserve);
                    if(!clipboard)CheckEncoder(settings with{Size=size},cap);
                    return size;
                }
                catch(InsufficientMemoryException){ }
            }
            if(size.Longest<=1)return null;
            smaller=false;
            size=native.Fit(size.Longest*4/5);
        }
    }
    public static void Admit(SizeI decoded,SizeI output,bool text,bool clipboard=false,long? cap=null)
    {
        long bytes=checked(Pixels(decoded)+Pixels(output)*(clipboard?3:1)+(text?32:0)*MiB+64*MiB);
        if(bytes>(cap??Available())) throw new InsufficientMemoryException(
            S.ErrorImageMemory);
    }
}
