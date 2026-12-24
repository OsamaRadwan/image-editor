using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Editor.Core;

namespace Editor.Desktop;

public sealed class CanvasView : Control
{
    Bitmap? image;
    internal long ImageSequence {get;private set;}
    internal event Action<PixelSize,long>? FrameDrawn;
    internal event Action<DrawingContext>? RenderProbe;
    Vec pan;
    double? manualScale;
    public bool Comparing {get;set;}
    public bool IsCrop {get;set;}
    internal bool ShowTransparency {get;set;}=true;
    public SizeI Source {get;set;}=new(1,1);
    public Recipe View {get;set;}=Recipe.Original;
    public Guid? Selected {get;set;}
    public IReadOnlyList<Vec>? Trail {get;set;}
    public IPen? TrailPen {get;set;}
    public bool ArrowTrail {get;set;}
    public Action? ViewChanged {get;set;}
    readonly IBrush checker;
    static readonly Pen Edge=new(Brushes.White,1.5);
    static readonly Pen Shadow=new(Brushes.Black,3);
    static readonly Pen GridLine=new(Brush.Parse("#B0FFFFFF"),1);
    static readonly IBrush Veil=Brush.Parse("#9C070C10");
    public CanvasView()
    {
        var group=new DrawingGroup();
        using(var context=group.Open())
        {
            context.FillRectangle(Brush.Parse("#E1E5E8"),new Rect(0,0,24,24));
            context.FillRectangle(Brush.Parse("#B7BFC4"),new Rect(0,0,12,12));
            context.FillRectangle(Brush.Parse("#B7BFC4"),new Rect(12,12,12,12));
        }
        checker=new DrawingBrush {Drawing=group,TileMode=TileMode.Tile,DestinationRect=new RelativeRect(0,0,24,24,RelativeUnit.Absolute)};
        PointerWheelChanged+=(_,e)=>{
            if(Comparing)return;
            Zoom(Math.Pow(1.15,e.Delta.Y),e.GetPosition(this));e.Handled=true;
        };
        SizeChanged+=(_,_)=>{InvalidateVisual();ViewChanged?.Invoke();};
    }
    public void SetImage(Bitmap? next)
    {
        var old=image;image=next;ImageSequence++;InvalidateVisual();old?.Dispose();
    }
    Pose Mapping=>Comparing?default:View.Pose;
    Box Area=>Comparing||IsCrop?Box.Full(Mapping.Output(Source)):Mapping.Forward(View.Crop.Pixels(Source),Source);
    public double Device=>TopLevel.GetTopLevel(this)?.RenderScaling??1;
    public double Scale
    {
        get
        {
            var b=Area;
            double fit=Math.Max(.00001,Math.Min((Bounds.Width-48)/b.W,(Bounds.Height-48)/b.H));
            return Comparing?fit:manualScale??fit;
        }
    }
    public Rect Display
    {
        get
        {
            var b=Area;double w=b.W*Scale,h=b.H*Scale;var shift=Comparing?default:pan;
            return new((Bounds.Width-w)/2+shift.X,(Bounds.Height-h)/2+shift.Y,w,h);
        }
    }
    public Vec ToSource(Point p,bool clamp=true)
    {
        var box=Display;
        var v=Mapping.Back(new Vec((p.X-box.X)/Scale+Area.X,(p.Y-box.Y)/Scale+Area.Y),Source);
        return clamp?v.Clamp(Source):v;
    }
    public Point ToScreen(Vec v)
    {
        var pt=Mapping.Forward(v,Source)-Area.Origin;
        var box=Display;
        return new(box.X+pt.X*Scale,box.Y+pt.Y*Scale);
    }
    double lastScale=1;
    public void UpdateScale()=>UpdateScale(Device);
    internal void UpdateScale(double scale)
    {
        if(!double.IsFinite(scale)||scale<=0)return;
        if(manualScale!=null&&scale!=lastScale)
        {
            double factor=lastScale/scale;
            manualScale*=factor;pan*=factor;
        }
        lastScale=scale;Changed();
    }
    public void Fit(){if(Comparing)return;pan=default;manualScale=null;lastScale=Device;Changed();}
    public void Actual(){if(Comparing)return;pan=default;lastScale=Device;manualScale=1/Device;Changed();}
    public void Zoom(double factor,Point? anchor=null)
    {
        if(Comparing)return;
        var center=new Point(Bounds.Width/2,Bounds.Height/2);var p=anchor??center;
        var v=new Vec(p.X-center.X,p.Y-center.Y);
        double before=Scale;
        manualScale=Math.Clamp(before*factor,Math.Min(16d/Area.Size.Longest,before),Math.Max(32/Device,before));
        pan=v-(v-pan)*(Scale/before);Changed();
    }
    public void Pan(Vec amount){if(Comparing)return;pan+=amount;Changed();}
    void Changed()
    {
        if(Comparing){InvalidateVisual();ViewChanged?.Invoke();return;}
        double x=Math.Max(0,(Bounds.Width+Display.Width)/2-24),y=Math.Max(0,(Bounds.Height+Display.Height)/2-24);
        pan=new(Math.Clamp(pan.X,-x,x),Math.Clamp(pan.Y,-y,y));InvalidateVisual();ViewChanged?.Invoke();
    }
    public Rect Frame(Box b)=>new(ToScreen(b.Origin),ToScreen(new Vec(b.X+b.W,b.Y+b.H)));
    public Point[] Handles(Mark mark)
    {
        var w=mark.Width/2;var h=mark.Height/2;
        Point P(double x,double y)=>ToScreen(mark.Center+new Vec(mark.Mirror?-x:x,y).Rotate(mark.Angle));
        return [P(-w,-h),P(w,-h),P(w,h),P(-w,h)];
    }
    static void Handle(DrawingContext c,Point p)=>c.DrawRectangle(Brushes.White,new Pen(Brushes.Black,1),new Rect(p.X-4,p.Y-4,8,8),2,2);
    public override void Render(DrawingContext c)
    {
        c.FillRectangle(Brushes.Transparent,new Rect(Bounds.Size));
        if(image==null||Bounds.Width<1||Bounds.Height<1)return;
        var box=Display;
        if(ShowTransparency)c.FillRectangle(checker,box);
        c.DrawImage(image,box);
        RenderProbe?.Invoke(c);
        FrameDrawn?.Invoke(image.PixelSize,ImageSequence);
        if(Comparing)return;
        if(IsCrop)
        {
            var f=Frame(View.Crop.Pixels(Source)).Normalize();
            c.FillRectangle(Veil,new Rect(box.X,box.Y,box.Width,Math.Max(0,f.Y-box.Y)));
            c.FillRectangle(Veil,new Rect(box.X,f.Bottom,box.Width,Math.Max(0,box.Bottom-f.Bottom)));
            c.FillRectangle(Veil,new Rect(box.X,f.Y,Math.Max(0,f.X-box.X),f.Height));
            c.FillRectangle(Veil,new Rect(f.Right,f.Y,Math.Max(0,box.Right-f.Right),f.Height));
            c.DrawRectangle(null,Shadow,f);c.DrawRectangle(null,Edge,f);
            for(int i=1;i<3;i++)
            {
                var x=f.X+i*f.Width/3;var y=f.Y+i*f.Height/3;
                c.DrawLine(GridLine,new Point(x,f.Top),new Point(x,f.Bottom));
                c.DrawLine(GridLine,new Point(f.Left,y),new Point(f.Right,y));
            }
            foreach(var p in new[]{f.TopLeft,f.TopRight,f.BottomRight,f.BottomLeft})Handle(c,p);
            return;
        }
        if(Trail is {Count:>0} points&&TrailPen!=null)
        {
            using var clip=c.PushClip(box);
            if(points.Count==1)c.DrawEllipse(TrailPen.Brush,null,ToScreen(points[0]),TrailPen.Thickness/2,TrailPen.Thickness/2);
            else if(ArrowTrail)c.DrawLine(TrailPen,ToScreen(points[0]),ToScreen(points[^1]));
            else for(int i=1;i<points.Count;i++)c.DrawLine(TrailPen,ToScreen(points[i-1]),ToScreen(points[i]));
        }
        if(Selected!=null&&View.Marks.FirstOrDefault(m=>m.Id==Selected) is {} mark)
        {
            var coords=Handles(mark);
            for(int i=0;i<4;i++)
            {
                c.DrawLine(Shadow,coords[i],coords[(i+1)%4]);c.DrawLine(Edge,coords[i],coords[(i+1)%4]);
            }
            foreach(var p in coords)Handle(c,p);
        }
    }
}
