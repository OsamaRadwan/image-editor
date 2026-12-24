namespace Editor.Core;

public enum Preset { None, Monochrome, Sepia, Warm, Cool, Soft }
public readonly record struct Adjustments(int Brightness=0, int Contrast=0, int Saturation=0, int Warmth=0, int Tint=0)
{
    public int[] Values() => [Brightness,Contrast,Saturation,Warmth,Tint];
}
public readonly record struct Look(Preset Id,int Strength)
{
    public static Look Neutral => new(Preset.None,0);
}

public static class PhotoColor
{
    // Evaluate in 0..255 with one final clamp. SkiaSharp 3 uses normalized
    // translation terms in its 4 x 5 matrix, so only the offsets are scaled.
    public static (double R,double G,double B) Apply(double r, double g, double b, Look look, Adjustments a)
    {
        double l=.2126*r+.7152*g+.0722*b, f=look.Strength/100d;
        var (fr,fg,fb) = look.Id switch {
            Preset.Monochrome => (l,l,l),
            Preset.Sepia => (.393*r+.769*g+.189*b,.349*r+.686*g+.168*b,.272*r+.534*g+.131*b),
            Preset.Warm => (1.06*r+4,g,.94*b-4),
            Preset.Cool => (.94*r-4,g,1.06*b+4),
            Preset.Soft => (.9*r+12.75,.9*g+12.75,.9*b+12.75),
            _ => (r,g,b)
        };
        r+=(fr-r)*f; g+=(fg-g)*f; b+=(fb-b)*f;
        l=.2126*r+.7152*g+.0722*b;
        double s=1+a.Saturation/100d, w=a.Warmth/100d, t=a.Tint/100d;
        double Finish(double v)=>127.5+(v-127.5)*(1+a.Contrast/100d)+1.275*a.Brightness;
        return (Finish(l+s*(r-l)+20*w+10*t),Finish(l+s*(g-l)-20*t),Finish(l+s*(b-l)-20*w+10*t));
    }
    public static float[] Matrix(Look look,Adjustments a)
    {
        var o=Apply(0,0,0,look,a); var r=Apply(1,0,0,look,a);
        var g=Apply(0,1,0,look,a); var b=Apply(0,0,1,look,a);
        return [(float)(r.R-o.R),(float)(g.R-o.R),(float)(b.R-o.R),0,(float)(o.R/255),
                (float)(r.G-o.G),(float)(g.G-o.G),(float)(b.G-o.G),0,(float)(o.G/255),
                (float)(r.B-o.B),(float)(g.B-o.B),(float)(b.B-o.B),0,(float)(o.B/255),
                0,0,0,1,0];
    }
}
