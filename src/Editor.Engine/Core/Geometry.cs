using System.Text.Json.Serialization;

namespace Editor.Core;

public readonly record struct Vec(double X, double Y)
{
    public static Vec operator +(Vec a, Vec b) => new(a.X+b.X, a.Y+b.Y);
    public static Vec operator -(Vec a, Vec b) => new(a.X-b.X, a.Y-b.Y);
    public static Vec operator *(Vec a, double k) => new(a.X*k, a.Y*k);
    public double Length() => Math.Sqrt(X*X + Y*Y);
    public Vec Rotate(double degrees)
    {
        var (s,c) = Math.SinCos(degrees*Math.PI/180);
        return new(X*c-Y*s,X*s+Y*c);
    }
    public Vec Clamp(SizeI size) => new(Math.Clamp(X,0,size.W),Math.Clamp(Y,0,size.H));
}

public readonly record struct SizeI(int W, int H)
{
    [JsonIgnore] public long Area => checked((long)W*H);
    [JsonIgnore] public int Longest => Math.Max(W,H);
    public SizeI Swap() => new(H,W);
    public SizeI Fit(int edge) => Longest <= edge ? this : Scale((double)edge / Longest);
    public SizeI Scale(double k) => new(Math.Max(1, Round(W*k)),Math.Max(1,Round(H*k)));
    public SizeI ByWidth(int w) => Scale((double)Math.Clamp(w,1,W)/W);
    public SizeI ByHeight(int h) => Scale((double)Math.Clamp(h,1,H)/H);
    public static int Round(double x) => checked((int)Math.Floor(x+0.5));
    public override string ToString() => $"{W} × {H}";
}

public readonly record struct Box(int X, int Y, int W, int H)
{
    [JsonIgnore] public SizeI Size => new(W,H);
    [JsonIgnore] public Vec Origin => new(X,Y);
    public static Box Full(SizeI s) => new(0,0,s.W,s.H);
    public static Box Snap(Vec a, Vec b, SizeI bounds)
    {
        var x = Math.Clamp(SizeI.Round(Math.Min(a.X,b.X)),0,bounds.W-1);
        var y = Math.Clamp(SizeI.Round(Math.Min(a.Y,b.Y)),0,bounds.H-1);
        var right = Math.Clamp(SizeI.Round(Math.Max(a.X,b.X)),x+1,bounds.W);
        var bottom = Math.Clamp(SizeI.Round(Math.Max(a.Y,b.Y)),y+1,bounds.H);
        return new(x,y,right-x,bottom-y);
    }
    public Box Centered(double ratio)
    {
        if (ratio<=0) return this;
        var w=Math.Clamp(SizeI.Round(Math.Min(W,H*ratio)),1,W);
        var h=Math.Clamp(SizeI.Round(Math.Min(H,W/ratio)),1,H);
        return new(X+SizeI.Round((W-w)*.5),Y+SizeI.Round((H-h)*.5),w,h);
    }
}

// Crop coordinates are fractions of the upright image. Convert to pixels only at the boundary.
public readonly record struct Crop(double Left, double Top, double Right, double Bottom)
{
    public static Crop All => new(0,0,1,1);
    public static Crop From(Box b, SizeI s) => new((double)b.X/s.W,(double)b.Y/s.H,(double)(b.X+b.W)/s.W,(double)(b.Y+b.H)/s.H);
    public Box Pixels(SizeI s) => Box.Snap(new(Left*s.W,Top*s.H),new(Right*s.W,Bottom*s.H),s);
}

// Horizontal reflection in source space followed by clockwise quarter turns.
public readonly record struct Pose(int Turns, bool Mirror)
{
    public SizeI Output(SizeI source) => Turns%2 == 1 ? source.Swap() : source;
    public Pose Rotate(int turns) => new((Turns+turns+4)%4,Mirror);
    public Pose FlipX() => new((4-Turns)%4,!Mirror);
    public Pose FlipY() => new((6-Turns)%4,!Mirror);
    public Pose Inverse() => Mirror ? this : new((4-Turns)%4,false);
    public Vec Forward(Vec p, SizeI s)
    {
        double x=Mirror ? s.W-p.X : p.X, y=p.Y;
        return Turns switch { 0=>new(x,y), 1=>new(s.H-y,x), 2=>new(s.W-x,s.H-y), 3=>new(y,s.W-x), _=>throw new InvalidDataException(S.ErrorRotation) };
    }
    public Vec Back(Vec v, SizeI s) => Inverse().Forward(v,Output(s));
    public Box Forward(Box b,SizeI s) => Box.Snap(Forward(b.Origin,s),Forward(new Vec(b.X+b.W,b.Y+b.H),s),Output(s));
    public Box Back(Box b, SizeI s) => Inverse().Forward(b,Output(s));
    public Vec VisibleDelta(Vec v) => Back(v,default)-Back(default(Vec),default);
    public static Pose FromExif(int origin) => origin switch {
        1 => default, 2 => new(0,true), 3 => new(2,false), 4 => new(2,true),
        5 => new(3,true), 6 => new(1,false), 7 => new(1,true), 8 => new(3,false),
        _ => throw new InvalidDataException(S.ErrorExif)
    };
}
