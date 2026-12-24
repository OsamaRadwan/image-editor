using System.Collections.Immutable;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Editor.Core;
using Editor.Rendering;

namespace Editor.Desktop;

public sealed partial class MainWindow
{
    enum Gesture {None,Pan,Stroke,Keyboard,Shape,Move,Resize,Crop,CropMove}
    Gesture gesture;
    IPointer? captured;
    bool space;
    Vec origin;
    Point pointerPosition;
    Recipe? starting,lastPenRecipe;
    double strokeWidth;
    List<Vec>? stroke;
    Mark? moving;
    Mark? pendingMark;
    void KeyboardStroke()
    {
        if(work==null||tool!=Tool.Draw||History.Editing||Picture.Comparing)return;
        AbortGesture();Picture.Focus();
        var area=History.Current.Crop.Pixels(Doc.Source);
        starting=History.Current;
        strokeWidth=Math.Clamp(brushWidth/Picture.Scale,.01,8192);
        origin=area.Origin+new Vec(area.W/2d,area.H/2d);
        gesture=Gesture.Keyboard;
        stroke=[origin];Picture.Trail=stroke;Picture.ArrowTrail=false;
        var color=Renderer.Color(inkColor,inkOpacity);
        Picture.TrailPen=new Pen(new SolidColorBrush(Color.FromArgb(color.Alpha,color.Red,color.Green,color.Blue)),brushWidth, lineCap:PenLineCap.Round);
        Picture.InvalidateVisual();
        Status(S.KeyboardHint);
    }
    void StrokeKey(Key key,bool shift)
    {
        if(work==null||stroke==null||gesture!=Gesture.Keyboard)return;
        if(key is Key.Escape or Key.Tab){AbortGesture();Status("");return;}
        if(key==Key.Enter)
        {
            var mark=PathMark(MarkKind.Pen,stroke);EndCapture();
            lastPenRecipe=History.Current.Upsert(mark);Commit(lastPenRecipe);Status(S.StrokeAdded);return;
        }
        if(key==Key.Back&&stroke.Count>1)stroke.RemoveAt(stroke.Count-1);
        else
        {
            Vec delta=key switch{Key.Left=>new(-1,0),Key.Right=>new(1,0),Key.Up=>new(0,-1),Key.Down=>new(0,1),_=>default};
            if(delta==default)return;
            if(stroke.Count==Rules.MaxPoints){Status(S.StrokeLimit);return;}
            var next=(stroke[^1]+History.Current.Pose.VisibleDelta(delta*(shift?10:1))).Clamp(Doc.Source);
            if(next!=stroke[^1])stroke.Add(next);
        }
        Status(string.Format(S.Drawing,stroke[^1].X,stroke[^1].Y));
        Picture.InvalidateVisual();
    }
    void HookPointer()
    {
        Picture.PointerPressed+=Press;
        Picture.PointerMoved+=MovePointer;
        Picture.PointerReleased+=Release;
        Picture.PointerCaptureLost+=(_,_)=>AbortGesture();
    }
    void Press(object? sender,PointerPressedEventArgs e)
    {
        if(work==null||operating||Picture.Comparing||gesture!=Gesture.None)return;
        var props=e.GetCurrentPoint(Picture).Properties;
        var p=e.GetPosition(Picture);
        if(!props.IsLeftButtonPressed&&!props.IsMiddleButtonPressed)return;
        Picture.Focus();pointerPosition=p;origin=Picture.ToSource(p);starting=History.Visible;
        strokeWidth=Math.Clamp(brushWidth/Picture.Scale,.01,8192);
        if(space||props.IsMiddleButtonPressed)gesture=Gesture.Pan;
        else if(tool==Tool.Crop)
        {
            var b=starting.Crop.Pixels(Doc.Source);
            var corners=new Vec[]{b.Origin,new(b.X+b.W,b.Y),new(b.X+b.W,b.Y+b.H),new(b.X,b.Y+b.H)};
            int handle=Array.FindIndex(corners,c=>((Vector)(Picture.ToScreen(c)-p)).Length<10);
            if(handle>=0){origin=corners[(handle+2)%4];gesture=Gesture.Crop;}
            else if(b!=Box.Full(Doc.Source)&&Picture.Frame(b).Normalize().Contains(p))gesture=Gesture.CropMove;
            else if(Picture.Display.Contains(p))gesture=Gesture.Crop;
        }
        else if(tool==Tool.Select||tool==Tool.Text)
        {
            if(Selection is {} chosen&&tool==Tool.Select&&chosen.Kind!=MarkKind.Text&&Picture.Handles(chosen).Any(q=>((Vector)(q-p)).Length<10))
            {
                moving=chosen;gesture=Gesture.Resize;
            }
            else
            {
                var hit=tool==Tool.Text?Selection:starting.Marks.LastOrDefault(m=>m.Hit(origin,6/Picture.Scale));
                if(tool==Tool.Select)SelectMark(hit?.Id);
                if(hit!=null)
                {
                    if(e.ClickCount==2&&hit.Kind==MarkKind.Text&&tool==Tool.Select){Run(()=>Switch(Tool.Text,hit));return;}
                    gesture=Gesture.Move;moving=hit;
                    if(tool==Tool.Text&&!hit.Hit(origin,0))origin=hit.Center;
                }
                else gesture=Gesture.Pan;
            }
        }
        else if(tool is Tool.Shapes or Tool.Draw&&Picture.Display.Contains(p))
        {
            gesture=tool==Tool.Draw?Gesture.Stroke:Gesture.Shape;stroke=[origin];
            if(tool==Tool.Draw)
            {
                var col=Renderer.Color(inkColor,inkOpacity);
                Picture.Trail=stroke;Picture.TrailPen=new Pen(new SolidColorBrush(Color.FromArgb(col.Alpha,col.Red,col.Green,col.Blue)),brushWidth,lineCap:PenLineCap.Round);
            }
            else pendingMark=ShapeBetween(origin,origin);
        }
        if(gesture==Gesture.None)return;
        captured=e.Pointer;captured.Capture(Picture);e.Handled=true;
    }
    void MovePointer(object? sender,PointerEventArgs e)
    {
        if(work==null||captured!=e.Pointer||gesture==Gesture.None||starting==null)return;
        var p=e.GetPosition(Picture);
        var current=Picture.ToSource(p);
        var delta=current-origin;
        switch(gesture)
        {
            case Gesture.Pan:
                Picture.Pan(new Vec(p.X-pointerPosition.X,p.Y-pointerPosition.Y));break;
            case Gesture.Move:
                pendingMark=moving! with{Center=moving.Center+delta};break;
            case Gesture.Resize:
                var point=moving!.ToLocal(Picture.ToSource(p,false));
                pendingMark=moving.Resized(Math.Clamp(Math.Abs(point.X)*2,1,65536),Math.Clamp(Math.Abs(point.Y)*2,1,65536));break;
            case Gesture.Crop:
                var size=starting.Pose.Output(Doc.Source);
                var a=starting.Pose.Forward(origin,Doc.Source);var b=starting.Pose.Forward(current,Doc.Source);
                if(cropRatio>0)
                {
                    var d=b-a;double w=Math.Min(Math.Abs(d.X),Math.Abs(d.Y)*cropRatio);
                    b=a+new Vec(Math.Sign(d.X)*w,Math.Sign(d.Y)*w/cropRatio);
                }
                SetCrop(Box.Snap(a,b,size));break;
            case Gesture.CropMove:
                var area=starting.Crop.Pixels(Doc.Source);
                var moved=area with{X=Math.Clamp(area.X+(int)Math.Round(delta.X),0,Doc.Source.W-area.W),
                    Y=Math.Clamp(area.Y+(int)Math.Round(delta.Y),0,Doc.Source.H-area.H)};
                SetCrop(starting.Pose.Forward(moved,Doc.Source));break;
            case Gesture.Stroke:
                if(stroke!.Count>=Rules.MaxPoints){AbortGesture();Status(S.TooLong);return;}
                if((stroke[^1]-current).Length()*Picture.Scale>=.8)stroke.Add(current);
                Picture.InvalidateVisual();break;
            case Gesture.Shape:
                pendingMark=ShapeBetween(origin,current) with{Id=pendingMark!.Id};break;
        }
        if(pendingMark!=null)Preview(true,starting.Upsert(pendingMark));
        pointerPosition=p;e.Handled=true;
    }
    void EndCapture()
    {
        var pointer=captured;captured=null;gesture=Gesture.None;pointer?.Capture(null);
        moving=null;pendingMark=null;starting=null;stroke=null;Picture.Trail=null;Picture.TrailPen=null;Picture.InvalidateVisual();
    }
    void AbortGesture()
    {
        if(gesture==Gesture.None)return;
        var r=starting;var old=gesture;EndCapture();
        if(work==null||r==null)return;
        if(old is Gesture.Crop or Gesture.CropMove&&History.Editing){History.Preview(r);BuildOptions();}
        Preview();
    }
    void Release(object? sender,PointerReleasedEventArgs e)
    {
        if(captured!=e.Pointer||work==null||gesture==Gesture.None)return;
        if(e.GetPosition(Picture)!=pointerPosition)MovePointer(sender,e);
        if(gesture==Gesture.None)return;
        var kind=gesture;var mark=pendingMark;
        if(kind==Gesture.Stroke)mark=PathMark(MarkKind.Pen,stroke!);
        EndCapture();e.Handled=true;
        if(kind is Gesture.Crop or Gesture.CropMove){BuildOptions();return;}
        if(mark==null)return;
        if(History.Editing)Pending(History.Visible.Upsert(mark),false);
        else
        {
            var next=History.Current.Upsert(mark);
            if(kind==Gesture.Stroke)lastPenRecipe=next;
            if(kind==Gesture.Shape){selected=mark.Id;tool=Tool.Select;}
            Commit(next);
        }
    }
    Mark PathMark(MarkKind kind,IReadOnlyList<Vec> points)
    {
        double x=points.Min(p=>p.X),y=points.Min(p=>p.Y),right=points.Max(p=>p.X),bottom=points.Max(p=>p.Y);
        var center=new Vec((x+right)/2,(y+bottom)/2);
        return Mark.New(kind,center,Math.Max(1,right-x),Math.Max(1,bottom-y),inkColor,strokeWidth)
            with {Opacity=inkOpacity,Points=points.Select(p=>p-center).ToImmutableArray()};
    }
    Mark ShapeBetween(Vec a,Vec b)
    {
        if(shape==MarkKind.Arrow)return PathMark(shape,[a,b]);
        return Mark.New(shape,(a+b)*.5,Math.Max(1,Math.Abs(b.X-a.X)),Math.Max(1,Math.Abs(b.Y-a.Y)),inkColor,strokeWidth)
            with {Opacity=inkOpacity,Fill=solid};
    }
    void AddShape()
    {
        var b=History.Current.Crop.Pixels(Doc.Source);
        strokeWidth=Math.Clamp(brushWidth/Picture.Scale,.01,8192);
        var mark=ShapeBetween(b.Origin+new Vec(b.W*.26,b.H*.34),b.Origin+new Vec(b.W*.74,b.H*.66));
        tool=Tool.Select;selected=mark.Id;Commit(History.Current.Upsert(mark));
    }
}
