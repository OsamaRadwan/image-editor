using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Editor.Desktop;

public sealed class Glyph : TemplatedControl
{
    public static readonly StyledProperty<string> KindProperty=AvaloniaProperty.Register<Glyph,string>(nameof(Kind),"image");
    public string Kind {get=>GetValue(KindProperty);set=>SetValue(KindProperty,value);}
    static readonly Dictionary<string,string> Drawing=new(){
        ["folder"]="M2 6 Q2 4 4 4 H9 L11 7 H20 Q22 7 22 9 V18 Q22 20 20 20 H4 Q2 20 2 18 Z M2 10 H22",
        ["image"]="M5 3 H19 Q21 3 21 5 V19 Q21 21 19 21 H5 Q3 21 3 19 V5 Q3 3 5 3 Z M3 16 L9 10 L15 17 L18 14 L21 17 M14 8 A1.5 1.5 0 1 1 17 8 A1.5 1.5 0 1 1 14 8",
        ["paste"]="M8 5 H5 Q3 5 3 7 V20 Q3 22 5 22 H19 Q21 22 21 20 V7 Q21 5 19 5 H16 M8 3 H16 V7 H8 Z M8 12 H16 M8 16 H13",
        ["undo"]="M9 5 L3 11 L9 17 M3 11 H14 Q21 11 21 19",
        ["redo"]="M15 5 L21 11 L15 17 M21 11 H10 Q3 11 3 19",
        ["save"]="M4 3 H17 L21 7 V21 H3 V3 Z M8 3 V9 H16 V3 M8 21 V14 H16 V21",
        ["export"]="M12 3 V15 M7 8 L12 3 L17 8 M4 14 V19 Q4 21 6 21 H18 Q20 21 20 19 V14",
        ["compare"]="M12 2 V22 M8 4 H5 Q3 4 3 6 V18 Q3 20 5 20 H8 M16 4 H19 Q21 4 21 6 V18 Q21 20 19 20 H16 M16 10 L21 15 M16 14 L21 19",
        ["fit"]="M3 9 V4 H9 M15 4 H21 V9 M21 15 V20 H15 M9 20 H3 V15 M8 9 H16 V15 H8 Z",
        ["plus"]="M4 12 H20 M12 4 V20",["minus"]="M4 12 H20",
        ["select"]="M4 3 L20 13 L13 14 L10 21 Z M13 14 L19 21",
        ["crop"]="M6 2 V18 H22 M2 6 H18 V22 M10 14 L21 3",
        ["adjust"]="M3 6 H10 M14 6 H21 M10 4 H14 V8 H10 Z M3 12 H5 M9 12 H21 M5 10 H9 V14 H5 Z M3 18 H14 M18 18 H21 M14 16 H18 V20 H14 Z",
        ["filters"]="M12 2 A5.8 5.8 0 1 1 11.99 2 M7.5 21 A5.8 5.8 0 1 1 7.51 21 M16.5 21 A5.8 5.8 0 1 1 16.51 21",
        ["text"]="M4 8 V4 H20 V8 M12 4 V20 M8 20 H16",
        ["draw"]="M4 15 L16 3 Q17 2 19 4 L20 5 Q22 7 21 8 L9 20 L3 21 Z M13 6 L18 11 M4 15 L9 20",
        ["shapes"]="M4 4 H14 V9 M9 14 H4 V4 M10 15 A6 6 0 1 1 22 15 A6 6 0 1 1 10 15 Z",
        ["rotate"]="M4 10 A8.5 8.5 0 1 1 6 18 M4 4 V10 H10",
        ["left"]="M20 10 A8.5 8.5 0 1 0 18 18 M20 4 V10 H14",
        ["flipx"]="M12 2 V22 M3 5 L9 19 H3 Z M21 5 L15 19 H21 Z",
        ["flipy"]="M2 12 H22 M5 3 L19 9 H5 Z M5 21 L19 15 H5 Z",
        ["clock"]="M12 3 A9 9 0 1 1 11.99 3 Z M12 7 V12 L16 14",
        ["close"]="M5 5 L19 19 M19 5 L5 19",["check"]="M4 12 L10 18 L20 6",
        ["delete"]="M3 6 H21 M6 6 L7 21 H17 L18 6 M9 6 V3 H15 V6 M10 10 V17 M14 10 V17",
        ["up"]="M5 12 L12 5 L19 12 M12 5 V20",["down"]="M5 12 L12 19 L19 12 M12 4 V19",
        ["arrow"]="M4 20 L20 4 M9 4 H20 V15",["rectangle"]="M3 5 H21 V19 H3 Z",
        ["ellipse"]="M3 12 A9 7 0 1 1 21 12 A9 7 0 1 1 3 12",
        ["reset"]="M4 6 H12 A7 7 0 1 1 6 18 M9 2 L4 6 L9 11",
        ["copy"]="M9 8 H21 V21 H9 Z M15 8 V3 H3 V15 H9",
        ["theme"]="M12 3 A9 9 0 1 1 11.99 3 Z M12 3 V21 M12 7 H18 M12 11 H20 M12 15 H20 M12 18 H18",
        ["layers"]="M12 3 L22 8 L12 13 L2 8 Z M2 12 L12 17 L22 12 M2 16 L12 21 L22 16"
    };
    static readonly Dictionary<string,StreamGeometry> Cache=[];
    static Glyph()=>AffectsRender<Glyph>(KindProperty,ForegroundProperty);
    public Glyph(){Width=18;Height=18;IsHitTestVisible=false;}
    public override void Render(DrawingContext context)
    {
        if(!Drawing.TryGetValue(Kind,out var data))return;
        if(!Cache.TryGetValue(Kind,out var path))Cache[Kind]=path=StreamGeometry.Parse(data);
        using var _=context.PushTransform(Matrix.CreateScale(Bounds.Width/24,Bounds.Height/24));
        context.DrawGeometry(null,new Pen(Foreground,1.8,lineCap:PenLineCap.Round,lineJoin:PenLineJoin.Round),path);
    }
}

// A vector illustration for the empty drop target, with no sample photo or user files.
public sealed class Landscape : Control
{
    static IBrush Brush(string s)=>new SolidColorBrush(Color.Parse(s));
    public override void Render(DrawingContext c)
    {
        using var full=c.PushTransform(Matrix.CreateScale(Bounds.Width/230,Bounds.Height/154));
        using(c.PushTransform(Matrix.CreateRotation(-.16,new Point(110,80))))
            c.DrawRectangle(Brush("#4F6970"),new Pen(Brush("#789495"),1.5),new Rect(32,19,154,114),13,13);
        using(c.PushTransform(Matrix.CreateRotation(.085,new Point(116,80))))
        {
            c.DrawRectangle(Brush("#DBF5EB"),null,new Rect(43,21,154,114),12,12);
            c.DrawRectangle(Brush("#9EE3D7"),null,new Rect(50,28,140,100),7,7);
            using var clip=c.PushClip(new RoundedRect(new Rect(50,28,140,100),7));
            c.DrawEllipse(Brush("#FFDC8C"),null,new Point(153,56),17,17);
            c.DrawGeometry(Brush("#53ACA1"),null,StreamGeometry.Parse("M48 98 L89 48 L135 101 L159 73 L192 103 V130 H48 Z"));
            c.DrawGeometry(Brush("#256B70"),null,StreamGeometry.Parse("M48 112 L79 81 L106 105 L131 66 L194 128 V131 H48 Z"));
            c.DrawGeometry(Brush("#163E4F"),null,StreamGeometry.Parse("M48 119 Q88 88 143 110 Q167 119 192 91 V130 H48 Z"));
        }
        c.DrawGeometry(Brush("#EDB967"),null,StreamGeometry.Parse("M198 4 Q199 19 214 20 Q199 21 198 36 Q197 21 182 20 Q197 19 198 4 M218 32 Q218 39 226 40 Q218 41 218 48 Q217 41 210 40 Q217 39 218 32"));
    }
}
