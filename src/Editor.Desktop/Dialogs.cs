using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Editor.Core;
using Editor.Rendering;

namespace Editor.Desktop;

public sealed partial class MainWindow
{
    static TextBlock Label(string text,string style="",bool wrap=true)
    {
        var t=new TextBlock{Text=text,TextWrapping=wrap?TextWrapping.Wrap:TextWrapping.NoWrap,VerticalAlignment=VerticalAlignment.Center};
        if(style.Length!=0)t.Classes.Add(style);return t;
    }
    static StackPanel Row(params Control[] controls)
    {
        var p=new StackPanel{Orientation=Orientation.Horizontal,Spacing=7,VerticalAlignment=VerticalAlignment.Center};
        foreach(var c in controls)p.Children.Add(c);return p;
    }
    static StackPanel Stack(params Control[] controls)
    {
        var p=new StackPanel{Spacing=6};foreach(var c in controls)p.Children.Add(c);return p;
    }
    static Grid Columns(params Control[] controls)
    {
        if(UiScale>=1.5&&controls.Length==2&&controls.All(c=>c is StackPanel))
        {
            var single=new Grid{RowSpacing=8,RowDefinitions=new RowDefinitions("Auto,Auto")};
            Grid.SetRow(controls[1],1);
            foreach(var field in controls)single.Children.Add(field);
            return single;
        }
        var g=new Grid{ColumnSpacing=8,ColumnDefinitions=new ColumnDefinitions(string.Join(",",controls.Select(_=>"*")))};
        for(int i=0;i<controls.Length;i++){Grid.SetColumn(controls[i],i);g.Children.Add(controls[i]);}
        return g;
    }
    static Button Btn(string caption,Action onClick,string? icon=null,string style="",string? hint=null)
    {
        var b=new Button{HorizontalAlignment=HorizontalAlignment.Stretch};
        if(icon!=null)
        {
            var glyph=new Glyph{Kind=icon};
            b.Content=caption.Length==0?glyph:Row(glyph,Label(caption));
        }
        else b.Content=caption;
        if(hint!=null)ToolTip.SetTip(b,hint);
        AutomationProperties.SetName(b,caption.Length==0?hint??icon??S.Action:caption);
        foreach(string cls in style.Split(' ',StringSplitOptions.RemoveEmptyEntries))b.Classes.Add(cls);
        if(b.Classes.Contains("active"))AutomationProperties.SetItemStatus(b,S.Selected);
        b.Click+=(_,_)=>onClick();return b;
    }
    static NumericUpDown Number(string name,double value,double min,double max,double step=1)
    {
        var box=new NumericUpDown{Minimum=(decimal)min,Maximum=(decimal)max,Increment=(decimal)step,Value=(decimal)Math.Clamp(value,min,max),
            FormatString=step<1?"0.##":"0",HorizontalAlignment=HorizontalAlignment.Stretch,AllowSpin=true,ClipValueToMinMax=true};
        box.ShowButtonSpinner=UiScale<=1.25;
        box.FlowDirection=FlowDirection.LeftToRight;
        AutomationProperties.SetName(box,name);return box;
    }
    static ComboBox Choice(string name,string[] values,int index=0)
    {
        var c=new ComboBox{ItemsSource=values,SelectedIndex=index,HorizontalAlignment=HorizontalAlignment.Stretch};
        AutomationProperties.SetName(c,name);return c;
    }
    static StackPanel Field(string label,Control control)=>Stack(Label(label,"muted"),control);
    static bool ParseRgb(string? value,out uint rgb)
    {
        var s=value?.Trim().TrimStart('#');rgb=0;
        return s?.Length==6&&uint.TryParse(s,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out rgb);
    }
    Task<int> Dialog(string title,string description,Control? contents,params string[] buttons)
        =>Dialog(title,description,contents,null,buttons);
    Task<int> Dialog(string title,string description,Control? contents,Func<Window,Task<bool>>? accept,params string[] buttons)
        =>OwnedDialog(this,title,description,contents,accept,null,buttons);
    async Task<int> OwnedDialog(Window parent,string title,string description,Control? contents,
        Func<Window,Task<bool>>? accept,Action? focus,params string[] buttons)
    {
        var dialog=new Window{Title=title,ShowInTaskbar=false,CanResize=true,SizeToContent=SizeToContent.Height,
            FlowDirection=FlowDirection,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=Math.Clamp(438*Math.Sqrt(UiScale),280,Math.Max(280,Bounds.Width-30)),
            MaxHeight=Math.Max(200,Math.Min(Bounds.Height-24,720*UiScale))};
        dialog.Opened+=(_,_)=>{FitWindow(dialog);focus?.Invoke();};
        var body=new StackPanel{Spacing=16,Margin=new Thickness(24)};
        var heading=Label(title);heading.FontSize=21*UiScale;heading.FontWeight=FontWeight.SemiBold;body.Children.Add(heading);
        if(description!="")body.Children.Add(Label(description,"muted"));
        if(contents!=null)body.Children.Add(contents);
        var actions=new StackPanel{Spacing=8,Margin=new Thickness(0,4,0,0),
            Orientation=buttons.Sum(x=>x.Length*8*UiScale+38)>dialog.Width-50?Orientation.Vertical:Orientation.Horizontal,
            HorizontalAlignment=HorizontalAlignment.Stretch};
        int choice=-1;
        bool waiting=false;
        Exception? failure=null;
        dialog.Closing+=(_,e)=>{if(waiting)e.Cancel=true;};
        async void Respond(int index)
        {
            if(waiting)return;
            if(index==0&&accept!=null)
            {
                waiting=true;
                actions.IsEnabled=false;
                try{if(!await accept(dialog))return;}
                catch(Exception ex){failure=ex;index=-1;}
                finally{actions.IsEnabled=true;waiting=false;}
            }
            choice=index;dialog.Close();
        }
        for(int i=0;i<buttons.Length;i++)
        {
            int j=i;
            var b=Btn(buttons[i],()=>Respond(j),style:i==0?"primary wide":"wide");
            b.MinWidth=94; b.IsDefault=i==0 && !new[]{S.DeleteDraft,S.Replace,S.ResetAll,S.Leave}.Contains(buttons[i]);
            b.IsCancel=new[]{S.Cancel,S.Stay,S.Return}.Contains(buttons[i]);actions.Children.Add(b);
        }
        if(actions.Orientation==Orientation.Horizontal)actions.HorizontalAlignment=HorizontalAlignment.Right;
        var form=new Grid{RowDefinitions=new RowDefinitions("*,Auto")};
        var contentArea=new ScrollViewer{Content=body};
        form.Children.Add(contentArea);
        if(actions.Orientation==Orientation.Vertical&&buttons.Length*65*UiScale>dialog.MaxHeight*.52)
            body.Children.Add(actions);
        else
        {
            actions.Margin=new Thickness(24,8,24,20);Grid.SetRow(actions,1);
            form.Children.Add(actions);
        }
        dialog.Content=form;
        dialog.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)dialog.Close();};
        await dialog.ShowDialog(parent);
        if(failure!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        return choice;
    }
    Task<int> Ask(string title,string description,params string[] buttons)=>Dialog(title,description,null,buttons);
    async Task<string?> RenameDialog(string old)
    {
        var name=new TextBox{Text=old,MaxLength=220};
        AutomationProperties.SetName(name,S.DraftName);
        return await Dialog(S.RenameDraft,"",name,S.Rename,S.Cancel)==0&&!string.IsNullOrWhiteSpace(name.Text)?name.Text.Trim():null;
    }
    async Task<int> ChooseFile(string[] files)
    {
        if(files.Length==1)return 0;
        var list=new ListBox{ItemsSource=files,SelectedIndex=0,MaxHeight=260};
        AutomationProperties.SetName(list,S.ChooseLocal);
        return await Dialog(S.ChooseOne,S.OneAtTime,list,S.Open,S.Cancel)==0?list.SelectedIndex:-1;
    }
    sealed record OutputInput(OutputOptions Options,PickedOutput? File=null);
    async Task<OutputInput?> ExportDialog(Manifest m,bool copy,OutputOptions? suggestion=null)
    {
        var native=m.Recipe.Output(m.Source.Upright);
        var opt=suggestion??(copy?new OutputOptions(OutputKind.Png,native):m.Export);
        var kind=Choice(S.FileFormat,[S.Png,"JPEG",S.WebpLossy,S.WebpLossless],(int)opt.Kind);
        var width=Number(S.PixelWidth,opt.Size.W,1,native.W);
        var height=Number(S.PixelHeight,opt.Size.H,1,native.H);
        var quality=Number(S.Quality,opt.Quality,1,100);
        var matte=new TextBox{Text=$"#{opt.Background:X6}",MaxLength=7};
        AutomationProperties.SetName(matte,S.Matte);
        var qualityBox=Field(S.Quality,quality);
        var bgBox=Field(S.Background,matte);
        var formatBox=Field(S.Format,kind);
        void Mode()
        {
            formatBox.IsVisible=!copy;
            qualityBox.IsVisible=!copy&&kind.SelectedIndex is 1 or 2;
            bgBox.IsVisible=!copy&&kind.SelectedIndex==1;
        }
        Mode();kind.SelectionChanged+=(_,_)=>Mode();
        bool sync=false;
        void Resize(SizeI size)
        {
            if(sync)return;sync=true;
            width.Value=size.W;height.Value=size.H;sync=false;
        }
        width.ValueChanged+=(_,_)=>{if(width.Value!=null)Resize(native.ByWidth((int)width.Value));};
        height.ValueChanged+=(_,_)=>{if(height.Value!=null)Resize(native.ByHeight((int)height.Value));};
        var fields=Stack(formatBox,Columns(Field(S.OutWidth,width),Field(S.OutHeight,height)),
            Btn(S.UseFull,()=>Resize(native),"fit","flat"),qualityBox,bgBox);
        fields.Spacing=12;
        var message=Label("");
        message.Focusable=true;
        message.IsVisible=false;
        fields.Children.Insert(0,message);
        void Notify(string text)
        {
            message.Text=text;message.IsVisible=true;
            AutomationProperties.SetName(message,text);
            message.Focus();message.BringIntoView();
        }
        OutputInput? result=null;
        async Task<bool> Accept(Window owner)
        {
            uint rgb=opt.Background;
            if(bgBox.IsVisible&&!ParseRgb(matte.Text,out rgb)){Notify(S.ColorHint);matte.Focus();return false;}
            var candidate=new OutputOptions((OutputKind)kind.SelectedIndex,new((int)(width.Value??native.W),(int)(height.Value??native.H)),(int)(quality.Value??90),rgb);
            string retained=Doc.Draft.FileName;
            var safe=await Task.Run(()=>MemoryPlan.Propose(retained,m,candidate,copy));
            if(!safe.HasValue){Notify(S.NoSize);return false;}
            if(safe.Value!=candidate.Size)
            {
                Resize(safe.Value);
                Notify(string.Format(S.TrySize,candidate.Size,safe.Value));
                return false;
            }
            if(copy){result=new(candidate);return true;}
            // Keep the active dialog as owner until its picker returns. This also
            // preserves all export settings when the user cancels the file chooser.
            var file=await PickOutput(owner,S.ExportImage,ExportName(m),candidate.Extension);
            if(file==null)return false;
            result=new(candidate,file);
            return true;
        }
        int answer=await Dialog(copy?S.CopyFlattened:S.ExportImage,string.Format(S.CropInfo,native),fields,Accept,
            copy?S.CopyImage:S.ChooseFile,S.Cancel);
        return answer==0?result:null;
    }
}
