using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Editor.Core;
using Editor.Desktop.Text;

namespace Editor.Desktop;

public sealed partial class MainWindow
{
    double cropRatio;
    double brushWidth=6;
    uint inkColor=0xFBB554;
    int inkOpacity=100;
    bool solid;
    MarkKind shape=MarkKind.Rectangle;
    void BuildOptions()
    {
        if(work==null)return;
        Options.Children.Clear();PanelHeading.Text=ToolName(tool);
        switch(tool)
        {
            case Tool.Select:SelectOptions();break;
            case Tool.Crop:CropOptions();break;
            case Tool.Adjust:AdjustOptions();break;
            case Tool.Filters:FilterOptions();break;
            case Tool.Text:TextOptions();break;
            case Tool.Draw:case Tool.Shapes:InkOptions();break;
        }
        ObjectItems.Children.Clear();
        ObjectExpander.Header=$"{S.Objects}   ({History.Visible.Marks.Length})";
        if(History.Visible.Marks.Length==0)
            ObjectItems.Children.Add(Label(S.NoObjects,"muted"));
        foreach(var item in History.Visible.Marks.Reverse().Take(256))
        {
            string title=item.Kind==MarkKind.Text?item.Text.Split('\n')[0]:ObjectName(item.Kind);
            if(title.Length>19)title=title[..18]+"…";
            string icon=item.Kind switch {MarkKind.Pen=>"draw",_=>item.Kind.ToString().ToLowerInvariant()};
            var button=Btn(title,()=>SelectMark(item.Id),icon,item.Id==selected?"active":"flat");
            button.HorizontalContentAlignment=HorizontalAlignment.Left;
            int index=History.Visible.Index(item.Id);
            AutomationProperties.SetName(button,(index+1)+" · "+title);
            AutomationProperties.SetPositionInSet(button,History.Visible.Marks.Length-index);
            AutomationProperties.SetSizeOfSet(button,History.Visible.Marks.Length);
            AutomationProperties.SetItemStatus(button,item.Id==selected?S.Selected:"");
            ObjectItems.Children.Add(button);
        }
        if(History.Visible.Marks.Length>256)
            ObjectItems.Children.Add(Btn(S.AllObjects,()=>Run(ChooseObject)));
    }
    async Task ChooseObject()
    {
        var list=new ListBox{MaxHeight=360,ItemsSource=History.Current.Marks.Select((x,i)=>$"{i+1}   {ObjectName(x.Kind)} {x.Text.Split('\n')[0]}").ToArray()};
        AutomationProperties.SetName(list,S.Objects);
        if(await Dialog(S.SelectObject,"",list,S.Select,S.Cancel)==0&&list.SelectedIndex>=0)SelectMark(History.Current.Marks[list.SelectedIndex].Id);
    }
    void Add(params Control[] controls){foreach(var c in controls)Options.Children.Add(c);}
    Grid Transforms()=>Columns(
        Btn("",()=>ChangePose(p=>p.Rotate(-1)),"left",hint:S.RotateLeft),
        Btn("",()=>ChangePose(p=>p.Rotate(1)),"rotate",hint:S.RotateRight),
        Btn("",()=>ChangePose(p=>p.FlipX()),"flipx",hint:S.FlipHorizontal),
        Btn("",()=>ChangePose(p=>p.FlipY()),"flipy",hint:S.FlipVertical));

    Control Range(string name,int value,int min,int max,Action<int> apply,int? reset=null,Action<int>? temporary=null)
    {
        var slider=new Slider{Minimum=min,Maximum=max,Value=value,TickFrequency=1,IsSnapToTickEnabled=true,MinHeight=24,SmallChange=1};
        AutomationProperties.SetName(slider,name);
        var number=Number(name,value,min,max);number.Width=82*UiScale;number.ShowButtonSpinner=false;
        var row=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto,Auto"),ColumnSpacing=7};
        var title=Label(name);row.Children.Add(title);row.Children.Add(number);Grid.SetColumn(number,1);
        if(UiScale>1.25)
        {
            row.RowDefinitions=new RowDefinitions("Auto,Auto");
            Grid.SetColumnSpan(title,3);Grid.SetRow(number,1);Grid.SetColumn(number,0);Grid.SetColumnSpan(number,2);
            number.Width=double.NaN;
        }
        if(reset!=null)
        {
            var button=Btn("",()=>slider.Value=reset.Value,"reset","flat",S.Reset+name);
            row.Children.Add(button);Grid.SetColumn(button,2);
            if(UiScale>1.25)Grid.SetRow(button,1);
        }
        bool updating=false;
        Recipe? opening=null;
        int initial=value;
        if(temporary!=null)
        {
            void Finish()
            {
                var original=opening;opening=null;
                if(original==null||work==null||!ReferenceEquals(History.Current,original))return;
                if(initial!=value)apply(value);else Preview();
            }
            slider.AddHandler(PointerPressedEvent,(_,e)=>{
                if(!operating&&work!=null&&e.GetCurrentPoint(slider).Properties.IsLeftButtonPressed)
                {
                    opening=History.Current;
                    initial=value;
                }
            },RoutingStrategies.Tunnel,true);
            slider.AddHandler(PointerReleasedEvent,(_,_)=>Finish(),RoutingStrategies.Bubble,true);
            slider.AddHandler(PointerCaptureLostEvent,(_,_)=>Finish(),RoutingStrategies.Bubble|RoutingStrategies.Direct,true);
            slider.DetachedFromVisualTree+=(_,_)=>opening=null;
        }
        void Change(int n)
        {
            if(updating||n==value)return;updating=true;
            try
            {
                number.Value=n;slider.Value=n;value=n;
                if(opening!=null&&temporary!=null)temporary(n);else apply(n);
            }
            finally{updating=false;}
        }
        slider.ValueChanged+=(_,e)=>Change((int)Math.Round(e.NewValue));
        number.ValueChanged+=(_,e)=>{if(e.NewValue is {} n)Change((int)n);};
        var result=Stack(row,slider);result.Spacing=1;return result;
    }
    void AdjustOptions()
    {
        var values=History.Visible.Adjust.Values();
        string[] names=[S.Brightness,S.Contrast,S.Saturation,S.Warmth,S.Tint];
        for(int index=0;index<names.Length;index++)
        {
            int i=index;
            Add(Range(names[i],values[i],-100,100,n=>{
                values[i]=n;Pending(History.Visible with {Adjust=new(values[0],values[1],values[2],values[3],values[4])});
            },0));
        }
        Add(Btn(S.ResetAdjustments,()=>{Pending(History.Visible with{Adjust=default});BuildOptions();},"reset","flat"));
    }
    void FilterOptions()
    {
        var look=History.Visible.Filter;
        var choices=new List<Button>();
        foreach(var preset in Enum.GetValues<Preset>())
        {
            var button=Btn(FilterName(preset),()=>{
                var level=preset==Preset.None?0:History.Visible.Filter.Strength==0?100:History.Visible.Filter.Strength;
                Pending(History.Visible with{Filter=new(preset,level)});BuildOptions();
            },style:preset==look.Id?"active":"");
            AutomationProperties.SetItemStatus(button,preset==look.Id?S.Selected:"");
            choices.Add(button);
        }
        if(UiScale>1.2)Add(choices.ToArray());
        else Add(Columns(choices[0],choices[1]),Columns(choices[2],choices[3]),Columns(choices[4],choices[5]));
        var strength=Range(S.Strength,look.Strength,0,100,n=>Pending(History.Visible with{Filter=new(look.Id,n)}),100);
        strength.IsEnabled=look.Id!=Preset.None; Add(strength);
    }
    void CropOptions()
    {
        var r=History.Visible;var upright=Doc.Source;var size=r.Pose.Output(upright);
        var box=r.Pose.Forward(r.Crop.Pixels(upright),upright);
        var x=Number(S.Left,box.X,0,size.W-1);var y=Number(S.Top,box.Y,0,size.H-1);
        var w=Number(S.CropWidth,box.W,1,size.W);var h=Number(S.CropHeight,box.H,1,size.H);
        double[] ratios=[0,(double)size.W/size.H,1,4d/3,3d/4,16d/9,9d/16];
        var preset=Choice(S.Aspect,[S.Free,S.Original,"1 : 1","4 : 3","3 : 4","16 : 9","9 : 16"],Math.Max(0,Array.IndexOf(ratios,cropRatio)));
        preset.SelectionChanged+=(_,_)=>{
            if(preset.SelectedIndex<0)return;
            cropRatio=ratios[preset.SelectedIndex];
            if(cropRatio>0)SetCrop(Box.Full(size).Centered(cropRatio));BuildOptions();
        };
        bool changing=false;
        void AdjustBox(bool fromHeight)
        {
            if(changing||x.Value==null||y.Value==null||w.Value==null||h.Value==null)return;
            changing=true;
            try
            {
                int left=(int)x.Value,top=(int)y.Value;
                int width=Math.Min(size.W-left,(int)w.Value),height=Math.Min(size.H-top,(int)h.Value);
                if(cropRatio>0)
                {
                    if(fromHeight)width=Math.Clamp(SizeI.Round(height*cropRatio),1,size.W-left);
                    height=Math.Clamp(SizeI.Round(width/cropRatio),1,size.H-top);
                    width=Math.Clamp(SizeI.Round(height*cropRatio),1,size.W-left);
                }
                w.Value=width;h.Value=height;SetCrop(new(left,top,width,height));
            }
            finally{changing=false;}
        }
        foreach(var control in new[]{x,y,w,h})control.ValueChanged+=(_,_)=>AdjustBox(control==h);
        Add(Transforms(),Field(S.Aspect,preset),Columns(Field(S.Left,x),Field(S.Top,y)),Columns(Field(S.Width,w),Field(S.Height,h)),
            Btn(S.Full,()=>{cropRatio=0;SetCrop(Box.Full(size));BuildOptions();},"fit"),
            Label(S.CropHint,"muted"));
    }
    void SetCrop(Box b)
    {
        var r=History.Visible;
        History.Preview(r with {Crop=Crop.From(r.Pose.Back(b,Doc.Source),Doc.Source)});
        Picture.View=History.Visible;Picture.InvalidateVisual();ViewStatus();
    }
    Control Colors(uint current,Action<uint> set)
    {
        uint[] colors=[0xffffff,0x17242C,0xFF625F,0xFBB554,0x65DDC0,0x4F97FE,0xAE83F2];
        var text=new TextBox{Text=$"#{current:X6}",MaxLength=7};
        AutomationProperties.SetName(text,S.Hex);
        var palette=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*,*,*,*,*,*"),ColumnSpacing=5};
        for(int i=0;i<colors.Length;i++)
        {
            uint rgb=colors[i];
            string code=$"#{rgb:X6}";
            var c=Btn("",()=>text.Text=code,hint:code);
            c.Padding=new Thickness(2);c.MinWidth=0;c.MinHeight=0;c.Height=30;
            c.Content=new Border{Background=Brush.Parse(code),CornerRadius=new CornerRadius(5),Width=20,Height=20,
                BorderThickness=new Thickness(1),BorderBrush=Brush.Parse("#667F8991")};
            Grid.SetColumn(c,i);palette.Children.Add(c);
        }
        text.TextChanged+=(_,_)=>{if(ParseRgb(text.Text,out var value)&&value!=current){current=value;set(value);}};
        return Stack(Label(S.Color,"muted"),palette,text);
    }
    static CheckBox Check(string label,bool start,Action<bool> apply)
    {
        var c=new CheckBox{Content=label,IsChecked=start};
        c.IsCheckedChanged+=(_,_)=>apply(c.IsChecked==true);
        return c;
    }
    void InkOptions()
    {
        if(tool==Tool.Shapes)
        {
            Button Shape(MarkKind kind)=>Btn("",()=>{shape=kind;BuildOptions();},kind.ToString().ToLowerInvariant(),shape==kind?"active":"",ObjectName(kind));
            Add(Columns(Shape(MarkKind.Rectangle),Shape(MarkKind.Ellipse),Shape(MarkKind.Arrow)));
            if(shape!=MarkKind.Arrow)Add(Check(S.Solid,solid,value=>solid=value));
        }
        Add(Colors(inkColor,c=>inkColor=c),Range(S.Brush,(int)brushWidth,1,100,n=>brushWidth=n),
            Range(S.Opacity,(int)inkOpacity,0,100,n=>inkOpacity=n));
        if(tool==Tool.Draw)
        {
            var undo=Btn(S.UndoStroke,()=>Step(false),"undo");
            undo.IsEnabled=lastPenRecipe==History.Current&&History.CanUndo;Add(undo,Btn(S.KeyboardPen,KeyboardStroke,"draw"));
        }
        else Add(Btn(S.Centered,AddShape,"plus"));
        Add(Label(tool==Tool.Draw?S.PenHint:S.ShapeHint,"muted"));
    }
    void TextOptions()
    {
        if(Selection is not {} mark)return;
        var text=new TextBox{Text=mark.Text,AcceptsReturn=true,MinHeight=88,MaxHeight=170,MaxLength=8192,
            TextWrapping=TextWrapping.Wrap,FontFamily=TextRasterizer.Fonts};
        AutomationProperties.SetName(text,S.TextContent);
        var size=Number(S.FontSize,mark.FontSize,1,4096);
        var width=Number(S.Box,mark.Width,1,65536);
        var align=Choice(S.TextAlign,[S.Left,S.Center,S.Right],(int)mark.Alignment);
        var angle=Number(S.Angle,mark.Angle,-360,360);
        void Update(Func<Mark,Mark> change)
        {
            if(!History.Editing||tool!=Tool.Text||Selection is not {} current)return;
            var next=change(current) with{Text=text.Text??""};
            if(next.Text.Length==0){Apply.IsEnabled=false;Status(S.EnterText);return;}
            if(!TextRasterizer.Supported(next)){Apply.IsEnabled=false;Status(S.GlyphProblem);return;}
            double h=TextRasterizer.Measure(next);
            if(h>65536||h*next.Width>64_000_000){Apply.IsEnabled=false;Status(S.TextLimit);return;}
            Status("");Pending(History.Visible.Upsert(next with{Height=Math.Max(1,h)}));
        }
        text.TextChanged+=(_,_)=>Update(m=>m);
        size.ValueChanged+=(_,e)=>{if(e.NewValue is {} v)Update(m=>m with{FontSize=(double)v});};
        width.ValueChanged+=(_,e)=>{if(e.NewValue is {} v)Update(m=>m with{Width=(double)v});};
        angle.ValueChanged+=(_,e)=>{if(e.NewValue is {} v)Update(m=>m with{Angle=(double)v});};
        align.SelectionChanged+=(_,_)=>Update(m=>m with{Alignment=(Justify)align.SelectedIndex});
        Add(text,Columns(Field(S.FontSize,size),Field(S.BoxWidth,width)),
            Columns(Field(S.Alignment,align),Field(S.Angle,angle)),
            Check(S.Bold,mark.Bold,v=>Update(m=>m with{Bold=v})),Colors(mark.Rgb,c=>Update(m=>m with{Rgb=c})),
            Range(S.Opacity,mark.Opacity,0,100,n=>Update(m=>m with{Opacity=n})));
        Dispatcher.UIThread.Post(()=>{if(tool==Tool.Text){text.Focus();text.SelectAll();}});
    }
    void SelectOptions()
    {
        if(Selection is not {} mark)
        {
            PanelHeading.Text=S.Image;
            var s=Doc.Document.Source;
            Add(Label($"{s.Name}","section"),Label($"{s.Upright} px   ·   {Bytes(s.Bytes)}","muted"),Transforms(),
                Btn(S.CopyFlattened,()=>Run(()=>ExportImage(true)),"copy"),
                Btn(S.ResetEdits,()=>Run(ResetAll),"reset","flat"),
                Label(S.SelectHint,"muted"));
            return;
        }
        PanelHeading.Text=ObjectName(mark.Kind);
        if(mark.Kind==MarkKind.Text)Add(Btn(S.EditText,()=>Run(()=>Switch(Tool.Text,mark)),"text"));
        var list=History.Current.Marks;
        var index=History.Current.Index(mark.Id);
        var down=Btn("",()=>Commit(History.Current.Reorder(mark.Id,-1)),"down",hint:S.Backward);down.IsEnabled=index>0;
        var up=Btn("",()=>Commit(History.Current.Reorder(mark.Id,1)),"up",hint:S.Forward);up.IsEnabled=index<list.Length-1;
        Add(Columns(down,up,Btn("",RemoveSelected,"delete",hint:S.Delete)));
        void Change(Func<Mark,Mark> update)
        {
            if(!History.Editing&&Selection is {} m&&mark.Id==m.Id)Commit(History.Current.Upsert(update(m)),false);
        }
        Control NumberField(string title,double val,double min,double max,Func<Mark,double,Mark> action)
        {
            var n=Number(title,val,min,max);
            n.ValueChanged+=(_,e)=>{if(e.NewValue is {} v)Change(m=>action(m,(double)v));};
            return Field(title,n);
        }
        Add(Columns(NumberField(S.CenterX,mark.Center.X,-131072,131072,(m,v)=>m with{Center=m.Center with{X=v}}),
            NumberField(S.CenterY,mark.Center.Y,-131072,131072,(m,v)=>m with{Center=m.Center with{Y=v}})));
        if(mark.Kind!=MarkKind.Text)
        {
            Add(Columns(NumberField(S.Width,mark.Width,1,65536,(m,v)=>m.Resized(v,m.Height)),
                NumberField(S.Height,mark.Height,1,65536,(m,v)=>m.Resized(m.Width,v))));
            Add(NumberField(S.Stroke,mark.Stroke,.01,8192,(m,v)=>m with{Stroke=v}));
            if(mark.Kind is MarkKind.Rectangle or MarkKind.Ellipse)Add(Check(S.Solid,mark.Fill,v=>Change(m=>m with{Fill=v})));
        }
        Add(NumberField(S.Angle,mark.Angle,-360,360,(m,v)=>m with{Angle=v}),Colors(mark.Rgb,c=>Change(m=>m with{Rgb=c})),
            Range(S.Opacity,mark.Opacity,0,100,n=>Change(m=>m with{Opacity=n}),temporary:n=>{
                if(Selection is {} m&&m.Id==mark.Id)Preview(true,History.Current.Upsert(m with{Opacity=n}));
            }));
    }
}
