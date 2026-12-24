using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Editor.Core;
using Editor.Desktop.Text;
using Editor.Export;
using Editor.Persistence;
using Editor.Rendering;
using System.Text.Json;

namespace Editor.Desktop;

public sealed partial class MainWindow : Window
{
    readonly Locations locations;
    readonly DraftStore drafts;
    readonly Publisher publisher;
    readonly Renderer renderer=new(new TextRasterizer());
    readonly SemaphoreSlim renderGate=new(1,1);
    Workspace? work;
    Workspace Doc=>work??throw new InvalidOperationException(S.OpenFirst);
    History History=>Doc.History;
    Tool tool=Tool.Select;
    Guid? selected;
    Mark? Selection=>work?.History.Visible.Marks.FirstOrDefault(x=>x.Id==selected);
    bool operating,closing,canClose,exporting,exitAfterWork;
    int previewId;
    CancellationTokenSource? previewCancel,activeJob;
    readonly List<(MenuItem Item,Func<bool> Enabled)> menuStates=[];
    readonly List<Button> tools=[];
    readonly string[] arguments;
    Bitmap? clipboardImage;

    internal bool LaunchOnly {get;init;}
    internal event Action? WorkspaceReady;
    public MainWindow():this([]){}
    public MainWindow(string[] args, Locations? custom=null)
    {
        InitializeComponent();
        locations=custom??Locations.User();arguments=args;
        drafts=new(locations,TextRasterizer.FontSet);publisher=new(locations);
        SetupDisplay();
        BuildMenus();BuildRail();HookPointer();
        HomeOpen.Click+=(_,_)=>Run(()=>Pick(false));
        Open.Click+=(_,_)=>Run(()=>Pick(null));
        HomeProject.Click+=(_,_)=>Run(()=>Pick(true));
        HomePaste.Click+=(_,_)=>Run(Paste);
        ReloadDrafts.Click+=(_,_)=>Run(ShowDrafts);
        Appearance.Click+=(_,_)=>SetTheme(ActualThemeVariant==ThemeVariant.Dark?"Light":"Dark");
        Save.Click+=(_,_)=>Run(async()=>await SaveProject(false));
        Export.Click+=(_,_)=>Run(()=>ExportImage(false));
        CloseFile.Click+=(_,_)=>Run(CloseDocument);
        Recovery.Click+=(_,_)=>Run(async()=>await Doc.SaveRecovery());
        Rotate.Click+=(_,_)=>ChangePose(p=>p.Rotate(1));
        Compare.Click+=(_,_)=>ToggleCompare();
        Undo.Click+=(_,_)=>Step(false);Redo.Click+=(_,_)=>Step(true);
        Fit.Click+=(_,_)=>Picture.Fit();ZoomValue.Click+=(_,_)=>Picture.Actual();
        ZoomIn.Click+=(_,_)=>Picture.Zoom(1.25);ZoomOut.Click+=(_,_)=>Picture.Zoom(.8);
        Picture.ViewChanged=ViewStatus;
        Apply.Click+=(_,_)=>ResolveSession(true);Discard.Click+=(_,_)=>ResolveSession(false);
        CancelWork.Click+=(_,_)=>CancelJob();
        DragDrop.SetAllowDrop(this,true);
        DragDrop.AddDragOverHandler(this,(_,e)=>{
            e.DragEffects=!operating&&e.DataTransfer.TryGetFiles()?.Any()==true?DragDropEffects.Copy:DragDropEffects.None;
            e.Handled=true;
        });
        DragDrop.AddDropHandler(this,(_,e)=>{
            var files=e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().ToArray()??[];
            if(files.Length>0)Run(()=>OpenFiles(files));e.Handled=true;
        });
        AddHandler(KeyDownEvent,HandleKeys,RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent,(_,e)=>{if(e.Key==Key.Space)space=false;},RoutingStrategies.Tunnel);
        Deactivated+=(_,_)=>{space=false;AbortGesture();};
        Closing+=OnClosingRequest;
        Closed+=(_,_)=>{CancelPreview();Picture.SetImage(null);work?.Dispose();clipboardImage?.Dispose();_=Heavy(()=>{renderer.Dispose();return 0;},default);};
        Opened+=(_,_)=>{if(probeFolder!=null)Probe();else Run(Startup);};
        Refresh();
    }
    async Task Startup()
    {
        // Keep Home's commands unavailable while a recovery scan or a queued
        // startup file is still being resolved. Enabled buttons must accept input.
        Home.IsEnabled=TopMenu.IsEnabled=Appearance.IsEnabled=false;
        try
        {
            await ShowDrafts();
            var unfinished=await Task.Run(publisher.InspectInterrupted);
            foreach(var item in unfinished)
            {
                string info=item.Status==Stage.Succeeded?S.Verified:S.Interrupted;
                if(await Ask(S.Previous,info+"\n\n"+item.Target,S.Dismiss,S.Review)==0)publisher.Acknowledge(item.Id);
            }
            if(arguments.Length>0)await OpenPaths(arguments);
        }
        finally{Home.IsEnabled=TopMenu.IsEnabled=Appearance.IsEnabled=true;}
        if(LaunchOnly||WorkspaceReady!=null)
        {
            RequestAnimationFrame(_=>RequestAnimationFrame(_=>{
                WorkspaceReady?.Invoke();
                if(!LaunchOnly)return;
                Console.WriteLine("READY");Console.Out.Flush();canClose=true;Close();
            }));
        }
    }
    void Status(string text)
    {
        Message.Text=text;ToolTip.SetTip(Message,text);
        AutomationProperties.SetName(Message,text);Reflow();
    }
    async void Run(Func<Task> action)
    {
        if(operating||canClose)return;
        operating=true;
        try {await action();}
        catch(OperationCanceledException){Status(S.Canceled);}
        catch(Exception ex){await Ask(S.App,Explain(ex),S.Okay);}
        finally
        {
            operating=false;Refresh();
            if(exitAfterWork){exitAfterWork=false;Dispatcher.UIThread.Post(Close);}
            else ContinueIncoming();
        }
    }
    static string Explain(Exception ex)=>ex switch {
        UnauthorizedAccessException=>S.Denied,
        JsonException=>S.Invalid,
        EndOfStreamException=>S.Incomplete,
        OutOfMemoryException=>S.LowMemory,
        _=>ex.Message
    };
    void CancelJob(){activeJob?.Cancel();CancelWork.IsEnabled=false;BusyText.Text=S.Canceling;}
    async Task<T> Busy<T>(string message,Func<CancellationToken,Task<T>> action)
    {
        using var cancel=new CancellationTokenSource();
        activeJob=cancel;BusyText.Text=message;BusyPanel.IsVisible=true;CancelWork.IsEnabled=true;
        EditorArea.IsEnabled=Home.IsEnabled=TopMenu.IsEnabled=Appearance.IsEnabled=false;
        CancelWork.Focus();
        try{return await action(cancel.Token);}
        finally
        {
            activeJob=null;BusyPanel.IsVisible=false;
            EditorArea.IsEnabled=Home.IsEnabled=TopMenu.IsEnabled=Appearance.IsEnabled=true;
        }
    }
    async Task<T> Heavy<T>(Func<T> render,CancellationToken ct)
    {
        await renderGate.WaitAsync(ct);
        try{return await Task.Run(render,ct);}
        finally{renderGate.Release();}
    }
    static Bitmap CopyPixels(SkiaSharp.SKBitmap raw)=>new(PixelFormat.Bgra8888,AlphaFormat.Premul,raw.GetPixels(),
        new PixelSize(raw.Width,raw.Height),new Vector(96,96),raw.RowBytes);
    void CancelPreview(){previewId++;previewCancel?.Cancel();previewCancel=null;}
    async void Preview(bool interactive=false,Recipe? transient=null)
    {
        CancelPreview();
        if(work==null)return;
        var current=work;
        var r=transient??History.Visible;
        Picture.View=r;Picture.Selected=selected;Picture.IsCrop=tool==Tool.Crop;
        if(!interactive||tool is not (Tool.Adjust or Tool.Filters))Picture.InvalidateVisual();
        ViewStatus();
        if(Picture.Comparing)r=Recipe.Original;
        else if(Picture.IsCrop)r=r with{Crop=Crop.All};
        var s=current.Source;var source=current.Document.Source;var file=current.Draft.FileName;
        int id=previewId;
        using var cancel=new CancellationTokenSource();
        previewCancel=cancel;
        var token=cancel.Token;
        try
        {
            long input=Environment.TickCount64;
            // Coalesce input in the current UI turn without waiting for a coarse OS timer.
            if(interactive)
            {
                await Task.Yield();
                token.ThrowIfCancellationRequested();
            }
            foreach(int edge in interactive?new[]{1024,2048}:new[]{2048})
            {
                var target=r.Output(s).Fit(edge);
                using(var result=await Heavy(()=>renderer.Render(file,source,r,target,token,preview:true),token))
                {
                    if(id!=previewId||work!=current||token.IsCancellationRequested)return;
                    Picture.SetImage(CopyPixels(result));
                }
                if(target==r.Output(s)||edge==2048)break;
                // Wait for a pause measured from the input, including preview render time.
                // An expensive first pass should never impose a second full delay.
                long remaining=54-(Environment.TickCount64-input);
                if(remaining>0)await Task.Delay((int)remaining,token);
            }
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(id==previewId)Status(Explain(ex));}
        finally{if(id==previewId)previewCancel=null;}
    }
    void ViewStatus()
    {
        if(work==null)return;
        string zoom=$"{Picture.Scale*Picture.Device*100:0.#}%";
        string mode=OperatingSystem.IsLinux()?S.AppPixels:S.Actual;
        if(ZoomValue.Content as string!=zoom)
        {
            ZoomValue.Content=zoom;
            AutomationProperties.SetName(ZoomValue,zoom+" · "+mode);
        }
        var dimension=Picture.Comparing?work.Source:Picture.View.Output(work.Source);
        var item=Selection;
        string annotation=item==null||Picture.Comparing?"":"    ·    "+ObjectName(item.Kind)+" "+(History.Visible.Index(item.Id)+1);
        string status=$"{dimension} px    ·    {zoom}"+annotation;
        if(SizeStatus.Text==status)return;
        SizeStatus.Text=status;
        ToolTip.SetTip(SizeStatus,status);
        AutomationProperties.SetHelpText(Picture,status);
    }
    void ToggleCompare()
    {
        if(work==null)return;
        AbortGesture();Picture.Comparing=!Picture.Comparing;
        OriginalLabel.IsVisible=Picture.Comparing;Compare.Classes.Set("active",Picture.Comparing);
        AutomationProperties.SetItemStatus(Compare,Picture.Comparing?S.Original:S.Edited);
        AutomationProperties.SetName(Compare,Picture.Comparing?S.BackToEdit:S.CompareOriginal);
        Inspector.IsEnabled=Rail.IsEnabled=Fit.IsEnabled=ZoomIn.IsEnabled=ZoomOut.IsEnabled=ZoomValue.IsEnabled=!Picture.Comparing;
        Refresh();Preview();
    }
    void Refresh()
    {
        var active=work!=null;
        Home.IsVisible=HomeScroll.IsVisible=!active;EditorArea.IsVisible=States.IsVisible=active;
        if(active)
        {
            Doc.Refresh();Title=Doc.Caption+" — "+S.App;
            Rotate.IsEnabled=!Picture.Comparing&&(!History.Editing||tool==Tool.Crop);
            SessionBar.IsVisible=History.Editing;
            ObjectExpander.IsEnabled=!History.Editing;
            foreach(var button in tools)
            {
                bool current=button.Tag is Tool id&&id==tool;
                button.Classes.Set("active",current);
                AutomationProperties.SetItemStatus(button,current?S.Selected:"");
            }
            ViewStatus();
        }
        else{Title=S.App;SizeStatus.Text=ProductName;}
        Reflow();
        foreach(var (item,enabled) in menuStates)item.IsEnabled=enabled();
    }
    void BuildRail()
    {
        foreach(Tool id in Enum.GetValues<Tool>())
        {
            var button=Btn(ToolName(id),()=>Run(()=>Switch(id)),style:"flat tool",hint:ToolName(id));
            button.Content=new StackPanel{Spacing=4,HorizontalAlignment=HorizontalAlignment.Center,Children={
                new Glyph{Kind=id.ToString().ToLowerInvariant(),Width=21,Height=21,HorizontalAlignment=HorizontalAlignment.Center},
                Label(ToolName(id))}};
            button.Tag=id;
            tools.Add(button);Rail.Children.Add(button);
        }
    }
}
