using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Editor.Core;
using Editor.Persistence;

namespace Editor.Desktop;

public sealed partial class MainWindow
{
    // Project pixels, annotation fonts and viewport units are independent of this preference.
    sealed record AppearanceOptions(string Theme="Dark",int TextPercent=100,string Language="en",bool DirectPaths=false);
    static readonly string[] Themes=["System","Light","Dark","Contrast"];
    static readonly int[] TextSizes=[100,125,150,175,200];
    static readonly Dictionary<string,string> ContrastBrushes=new(){
        ["Base"]="#000000",["Surface"]="#000000",["Frame"]="#131313",["Raised"]="#111111",
        ["Line"]="#FFFFFF",["Ink"]="#FFFFFF",["Mute"]="#FFFFFF",["Accent"]="#FFFF00",
        ["Selected"]="#1F335E",["PrimaryFill"]="#FFFF00",["PrimaryInk"]="#000000",
        ["PrimaryHover"]="#FFFFFF",["PrimaryPress"]="#00FFFF"
    };
    static readonly Dictionary<string,string> PrimaryBrushes=new(){
        ["PrimaryFill"]="#81E5C9",["PrimaryInk"]="#0D362F",["PrimaryHover"]="#A5F4DF",["PrimaryPress"]="#5AC9AC"
    };
    static string ProductName=>S.App+"   "+typeof(MainWindow).Assembly.GetName().Version!.ToString(3);
    AppearanceOptions appearance=new();
    internal static double UiScale {get;private set;}=1;
    bool compactTools;
    internal static string ToolName(Tool tool)=>S.Get(tool.ToString());
    internal static string ObjectName(MarkKind kind)=>S.Get(kind.ToString());
    internal static string FilterName(Preset preset)=>S.Get(preset.ToString());
    AppearanceOptions ReadAppearance()
    {
        try
        {
            var saved=Storage.ReadJson<AppearanceOptions>(Path.Combine(locations.Settings,"display.json"),4096);
            if(Themes.Contains(saved.Theme)&&TextSizes.Contains(saved.TextPercent)&&saved.Language is "en" or "ar")return saved;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException){ }
        // Keep the original preview theme without rewriting the old setting.
        try
        {
            var old=Storage.ReadJson<string>(Path.Combine(locations.Settings,"appearance.json"),1024);
            if(Themes.Contains(old))return new(old);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException){ }
        return new();
    }
    void SetTheme(string value)=>SetDisplay(value,appearance.TextPercent,appearance.Language);
    internal void SetDisplay(string theme,int percent,string language,bool persist=true,bool? directPaths=null)
    {
        if(!Themes.Contains(theme)||!TextSizes.Contains(percent)||language is not ("ar" or "en"))return;
        bool changed=appearance.Language!=language||appearance.TextPercent!=percent;
        appearance=new(theme,percent,language,directPaths??appearance.DirectPaths);UiScale=percent/100d;
        var app=Application.Current!;
        S.Use(language);
        foreach(var key in new[]{
            nameof(S.Actual),nameof(S.ActualTip),nameof(S.App),nameof(S.Apply),nameof(S.ApplyTip),
            nameof(S.Cancel),nameof(S.CancelTip),nameof(S.Canvas),nameof(S.Close),nameof(S.CloseTip),
            nameof(S.CompareOriginal),nameof(S.Compare),nameof(S.CompareTip),nameof(S.Drafts),nameof(S.DropPrompt),nameof(S.Export),
            nameof(S.ExportTip),nameof(S.Fit),nameof(S.FitImage),nameof(S.FitTip),nameof(S.Here),
            nameof(S.MenuEdit),nameof(S.MenuFile),nameof(S.MenuHelp),nameof(S.MenuTools),nameof(S.MenuView),
            nameof(S.Objects),nameof(S.Open),nameof(S.OpenImage),nameof(S.OpenProject),nameof(S.OpenTip),
            nameof(S.Original),nameof(S.Paste),nameof(S.PasteTip),nameof(S.Redo),nameof(S.RedoTip),
            nameof(S.Refresh),nameof(S.RetrySave),nameof(S.RotateRight),nameof(S.Save),nameof(S.SaveTip),
            nameof(S.Select),nameof(S.Start),nameof(S.SwitchAppearance),nameof(S.Undo),nameof(S.UndoTip),
            nameof(S.ZoomIn),nameof(S.ZoomOut)})
            app.Resources["UI"+key]=S.Get(key);
        foreach(int value in new[]{11,12,13,14,15,16,20,21,24,32})
            app.Resources["Type"+value]=value*UiScale;
        ToolTip.SetTip(ZoomValue,(OperatingSystem.IsLinux()?S.AppPixels:S.Actual)+"  Ctrl+1");
        FlowDirection=language=="ar"?FlowDirection.RightToLeft:FlowDirection.LeftToRight;
        ApplyColors();
        if(persist)
        {
            try {Storage.WriteJson(Path.Combine(locations.Settings,"display.json"),appearance);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            {Status(S.ChangesSession);}
            if(changed)
            {
                foreach(var menu in new[]{FileMenu,EditMenu,ViewMenu,ToolsMenu,HelpMenu})menu.Items.Clear();
                menuStates.Clear();BuildMenus();Rail.Children.Clear();tools.Clear();BuildRail();
                if(work!=null&&!History.Editing)BuildOptions();
                Refresh();
            }
        }
        Reflow();
    }
    void ApplyColors()
    {
        var app=Application.Current!;
        bool contrast=appearance.Theme=="Contrast"||app.PlatformSettings?.GetColorValues().ContrastPreference==ColorContrastPreference.High;
        app.RequestedThemeVariant=contrast?ThemeVariant.Dark:appearance.Theme switch{
            "Light"=>ThemeVariant.Light,"Dark"=>ThemeVariant.Dark,_=>ThemeVariant.Default};
        foreach(var (key,value) in ContrastBrushes)
        {
            if(contrast)app.Resources[key]=Brush.Parse(value);
            else if(PrimaryBrushes.TryGetValue(key,out var normal))app.Resources[key]=Brush.Parse(normal);
            else app.Resources.Remove(key);
        }
    }
    void PlatformColorsChanged(object? sender,PlatformColorValues values)=>Dispatcher.UIThread.Post(ApplyColors);
    async Task DisplayDialog()
    {
        var theme=Choice(S.Theme,[S.System,S.Light,S.Dark,S.HighContrast],Array.IndexOf(Themes,appearance.Theme));
        var scale=Choice(S.TextSize,TextSizes.Select(x=>x+"%").ToArray(),Array.IndexOf(TextSizes,appearance.TextPercent));
        var language=Choice(S.Language,["English","العربية"],appearance.Language=="ar"?1:0);
        var paths=new CheckBox{Content=Label(S.DirectPaths),IsChecked=appearance.DirectPaths};
        AutomationProperties.SetName(paths,S.DirectPaths);
        var fields=Stack(Field(S.Theme,theme),Field(S.TextSize,scale),Field(S.Language,language),paths);
        if(await Dialog(S.Settings,S.DisplayInfo,fields,S.Apply,S.Cancel)!=0)return;
        SetDisplay(Themes[theme.SelectedIndex],TextSizes[scale.SelectedIndex],language.SelectedIndex==1?"ar":"en",
            directPaths:paths.IsChecked==true);
        if(work==null)await ShowDrafts();
    }
    void Reflow()
    {
        double width=Bounds.Width>0?Bounds.Width:Width,height=Bounds.Height>0?Bounds.Height:Height;
        bool narrow=width<880*UiScale;
        bool stack=width<820*UiScale;
        bool small=width<1040||height<690||UiScale>1.25;
        Brand.IsVisible=width>660*UiScale;
        Inspector.Width=Math.Min(width*.52,Math.Max(251,(width<1030?266:306)*Math.Sqrt(UiScale)));
        Home.Margin=small?new Thickness(18,10):new Thickness(42,34);
        Illustration.IsVisible=height>660&&width>740&&UiScale<=1.25;
        StartCard.MinHeight=stack?0:350;
        StartCard.Padding=new Thickness(small?16:24);
        Grid.SetRow(RecentCard,stack?1:0);Grid.SetColumn(RecentCard,stack?0:1);
        Grid.SetColumnSpan(RecentCard,stack?2:1);Grid.SetColumnSpan(StartCard,stack?2:1);
        RecentCard.MinHeight=stack?255:354;
        bool actions=width<440*UiScale;
        Grid.SetRow(HomePaste,actions?1:0);Grid.SetColumn(HomePaste,actions?0:1);
        Grid.SetColumnSpan(HomePaste,actions?2:1);Grid.SetColumnSpan(HomeProject,actions?2:1);
        CompareCaption.IsVisible=SaveCaption.IsVisible=ExportCaption.IsVisible=!narrow;
        ProjectTitle.IsVisible=width>=680*UiScale;
        FitCaption.IsVisible=width>=855*UiScale;
        bool tight=width<740&&UiScale>1.25;
        ZoomControls.Spacing=tight?0:3;
        foreach(var b in new[]{ZoomIn,ZoomOut,ZoomValue,Fit})
            b.Padding=tight?new Thickness(4,5):new Thickness(8,6);
        ProjectStatus.IsVisible=width>820*UiScale;
        compactTools=width<750*UiScale;
        foreach(var button in tools)
        {
            button.Width=compactTools?44:Math.Round(65*UiScale);
            if(button.Content is StackPanel row&&row.Children.Count>1)
                row.Children[1].IsVisible=!compactTools;
        }
        if(width<770*UiScale)
        {
            SizeStatus.IsVisible=string.IsNullOrEmpty(Message.Text);
            States.IsVisible=work!=null&&(string.IsNullOrEmpty(Message.Text)||width>660*UiScale);
        }
        else{SizeStatus.IsVisible=true;States.IsVisible=work!=null;}
    }
    internal static PixelPoint KeepVisible(PixelRect area,PixelPoint point,PixelSize size)=>new(
        Math.Clamp(point.X,area.X,area.X+Math.Max(0,area.Width-size.Width)),
        Math.Clamp(point.Y,area.Y,area.Y+Math.Max(0,area.Height-size.Height)));
    void FitWindow(Window window)
    {
        if(window.WindowState!=WindowState.Normal)return;
        var screen=window.Screens.ScreenFromWindow(window)??window.Screens.Primary;
        if(screen==null||screen.WorkingArea.Width<100||screen.WorkingArea.Height<100)return;
        var area=screen.WorkingArea;
        double scale=Math.Max(.5,screen.Scaling);
        var frame=window.FrameSize??window.ClientSize;
        double extraX=Math.Max(0,frame.Width-window.ClientSize.Width);
        double extraY=Math.Max(0,frame.Height-window.ClientSize.Height);
        double maxW=Math.Max(100,area.Width/scale-extraX),maxH=Math.Max(100,area.Height/scale-extraY);
        if(window==this)
        {
            window.MinWidth=Math.Min(590,maxW);window.MinHeight=Math.Min(410,maxH);
        }
        if(window.ClientSize.Width>maxW)window.Width=maxW;
        if(window.ClientSize.Height>maxH)window.Height=maxH;
        var at=KeepVisible(area,window.Position,new PixelSize((int)Math.Ceiling(frame.Width*scale),(int)Math.Ceiling(frame.Height*scale)));
        if(at!=window.Position)window.Position=at;
    }
    void ScreensChanged(object? sender,EventArgs args)=>Dispatcher.UIThread.Post(()=>{
        if(!IsVisible)return;
        FitWindow(this);
        foreach(var dialog in OwnedWindows)FitWindow(dialog);
    });
    void SetupDisplay()
    {
        var saved=ReadAppearance();SetDisplay(saved.Theme,saved.TextPercent,saved.Language,false,saved.DirectPaths);
        SizeChanged+=(_,_)=>Reflow();
        ScalingChanged+=(_,_)=>{
            Picture.UpdateScale();ScreensChanged(null,EventArgs.Empty);
            if(work!=null&&!operating)Preview();
        };
        Opened+=(_,_)=>{
            Screens.Changed+=ScreensChanged;
            if(Application.Current?.PlatformSettings is {} settings)settings.ColorValuesChanged+=PlatformColorsChanged;
            FitWindow(this);Reflow();
        };
        Closed+=(_,_)=>{
            Screens.Changed-=ScreensChanged;
            if(Application.Current?.PlatformSettings is {} settings)settings.ColorValuesChanged-=PlatformColorsChanged;
        };
    }
}
