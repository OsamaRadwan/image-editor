using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Editor.Core;
using Editor.Desktop;
using Editor.Persistence;
using SkiaSharp;

internal static partial class Program
{
    static void DirectPathFlow()
    {
        var source=FileAt("مسار photo #8 %.png");
        File.WriteAllBytes(source,Data(360,240));
        var sourceHash=Storage.HashFile(source);
        var project=FileAt("editable 02.imedproj");
        var export=FileAt("flattened 03.png");
        var copy=FileAt("untouched 04.png");
        File.WriteAllBytes(copy,Data(22,18));
        var previous=Storage.HashFile(copy);

        void Bad(string path,string? ext=null)
        {
            var result=MainWindow.CheckEnteredPath(path,ext);
            Expect(result.Path==null&&!string.IsNullOrEmpty(result.Problem),"Reject "+path+" ("+(ext??"input")+")");
        }
        Bad("");
        Bad("relative.png");
        Bad("https://example.invalid/out.png",".png");
        Bad(FileAt("missing.png"));
        Bad(Root+Path.DirectorySeparatorChar);
        Bad(source+" ");
        Bad(FileAt("   "),".png");
        Bad(source,".jpg");
        Bad(FileAt("invalid\nline.png"),".png");
        Bad(Path.Combine(Root,"uncreated","missing.png"),".png");
        Bad(new string('x',32768),".png");
        if(OperatingSystem.IsWindows())
        {
            Bad(@"\\server\share\test.png",".png");
            Bad(@"\\.\pipe\test.png");
            Bad(FileAt("output.png:secondary"),".png");
            Bad(FileAt("LPT1.png"),".png");
            Bad(FileAt("bad?.png"),".png");
        }
        else if(OperatingSystem.IsLinux())
        {
            Bad("/dev/null");
            // An extensionless output gets a suffix. Use a suffixed alias
            // so validation must inspect the actual character device.
            var device=FileAt("device.png");
            File.CreateSymbolicLink(device,"/dev/null");
            Bad(device,".png");
            Bad("/dev/zero");
            Bad("/dev/random");
            Bad("/dev/urandom");
        }
        Expect(MainWindow.CheckEnteredPath('"'+source+'"',null).Path==source);
        Expect(MainWindow.CheckEnteredPath(FileAt("image.JPEG"),".jpg").Path==FileAt("image.JPEG"));
        Expect(MainWindow.CheckEnteredPath(FileAt("flattened 03"),".png").Path==export&&!File.Exists(export));
        var w=new MainWindow([],Loc){Width=730,Height=520};
        void Delay(int ms=90)=>Pump(Task.Delay(ms));
        void Wait(Func<bool> condition)
        {
            var watch=Stopwatch.StartNew();
            while(!condition())
            {
                Delay();
                if(watch.Elapsed.TotalSeconds>26)
                    throw new TimeoutException("Path workflow stalled at "+string.Join(", ",w.OwnedWindows.Select(x=>x.Title)));
            }
        }
        void Keypress(Key key,RawInputModifiers modifiers)
        {
            w.KeyPress(key,modifiers,PhysicalKey.None,"");
            w.KeyRelease(key,modifiers,PhysicalKey.None,"");Delay();
        }
        void Click(Button b)
        {
            Expect(b.IsEffectivelyEnabled,"Enabled "+b.Name);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Delay();
        }
        void Choose(Window window,string name)=>Click(window.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string==name));
        Window Modal(Window owner,string title)
        {
            Wait(()=>owner.OwnedWindows.Any());Delay();
            var dialog=owner.OwnedWindows.Single();
            Expect(dialog.Title==title,"Expected "+title+" got "+dialog.Title);
            return dialog;
        }
        TextBox Field(Window dialog)
        {
            var text=dialog.GetVisualDescendants().OfType<TextBox>().Single(b=>AutomationProperties.GetName(b)==S.FilePath);
            Expect(text.IsKeyboardFocusWithin&&text.FlowDirection==Avalonia.Media.FlowDirection.LeftToRight,"Focused path field");
            return text;
        }
        void SetPath(Window dialog,string input)
        {
            Field(dialog).Text=input;
            Choose(dialog,S.UsePath);
        }
        void Ready()=>Wait(()=>w.FindControl<Control>("Home")!.IsEffectivelyEnabled&&!w.OwnedWindows.Any());
        w.Show();Delay();Ready();
        Keypress(Key.OemComma,RawInputModifiers.Control);
        var settings=Modal(w,S.Settings);
        Capture(settings,"preferences");
        var check=settings.GetVisualDescendants().OfType<CheckBox>().Single(b=>AutomationProperties.GetName(b)==S.DirectPaths);
        Expect(check.IsChecked==false,"Native picker by default");check.IsChecked=true;
        Choose(settings,S.Cancel);Ready();
        Keypress(Key.OemComma,RawInputModifiers.Control);
        settings=Modal(w,S.Settings);
        check=settings.GetVisualDescendants().OfType<CheckBox>().Single(b=>AutomationProperties.GetName(b)==S.DirectPaths);
        Expect(check.IsChecked==false,"Cancel preserves setting");
        check.IsChecked=true;Choose(settings,S.Apply);Ready();
        w.SetDisplay("Contrast",200,"ar");Delay();
        Click(w.FindControl<Button>("HomeOpen")!);
        var dialog=Modal(w,S.OpenImage);
        Expect(dialog.FlowDirection==Avalonia.Media.FlowDirection.RightToLeft);
        SetPath(dialog,"bad.png");
        Wait(()=>dialog.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==S.PathRequired));
        Expect(Field(dialog).Text=="bad.png"&&w.DataContext==null);
        Capture(dialog,"paths-rtl");
        Choose(dialog,S.Cancel);Ready();
        w.SetDisplay("Dark",100,"en");Delay();w.Close();Delay();
        w=new MainWindow([],Loc);
        w.Show();Delay();Ready();
        Keypress(Key.O,RawInputModifiers.Control);
        dialog=Modal(w,S.OpenAnything);
        Capture(dialog,"path-open");
        SetPath(dialog,'"'+source+'"');
        Wait(()=>w.DataContext is Workspace&&!w.OwnedWindows.Any()&&!w.FindControl<Border>("BusyPanel")!.IsVisible);
        var doc=(Workspace)w.DataContext!;
        Expect(doc.Source==new SizeI(360,240),"Reopened with saved preference");
        Click(w.FindControl<Button>("Rotate")!);
        Click(w.FindControl<Button>("Save")!);
        dialog=Modal(w,S.Save);
        Expect(Field(dialog).Text!.EndsWith(".imedproj",StringComparison.Ordinal));
        SetPath(dialog,project[..^9]);
        Wait(()=>File.Exists(project)&&!doc.Modified);
        Expect(Package.Read(project,null,Fonts).Recipe.Pose.Turns==1);
        Window Output()
        {
            Click(w.FindControl<Button>("Export")!);
            var options=Modal(w,S.ExportImage);
            Choose(options,S.ChooseFile);
            return Modal(options,S.ExportImage);
        }
        dialog=Output();var outer=w.OwnedWindows.Single();
        SetPath(dialog,FileAt("wrong.jpg"));
        Wait(()=>dialog.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==S.Extension));
        Expect(!File.Exists(FileAt("wrong.jpg")));
        Choose(dialog,S.Cancel);
        Wait(()=>outer.IsVisible&&!outer.OwnedWindows.Any());
        Choose(outer,S.ChooseFile);dialog=Modal(outer,S.ExportImage);
        SetPath(dialog,export[..^4]);
        Wait(()=>w.OwnedWindows.Any(x=>x.Title==S.ImageExported));
        Choose(Modal(w,S.ImageExported),S.Done);
        using(var result=SKBitmap.Decode(export))Expect(result.Width==240&&result.Height==360);
        dialog=Output();SetPath(dialog,copy);
        Wait(()=>w.OwnedWindows.Any(x=>x.Title==S.Exists));
        Choose(Modal(w,S.Exists),S.Cancel);
        Expect(Storage.HashFile(copy)==previous,"Canceled replacement protected the previous file");
        dialog=Output();SetPath(dialog,source);
        Wait(()=>w.OwnedWindows.Any(x=>x.Title==S.App));
        var alert=Modal(w,S.App);
        Expect(alert.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==S.ErrorSourceActive));
        Choose(alert,S.Okay);
        Expect(Storage.HashFile(source)==sourceHash&&!doc.Modified,"No overwrite through path entry");
        Click(w.FindControl<Button>("CloseFile")!);Wait(()=>w.DataContext==null);Ready();
        Click(w.FindControl<Button>("HomeProject")!);dialog=Modal(w,S.OpenProject);
        SetPath(dialog,project);Wait(()=>w.DataContext is Workspace);
        Expect(((Workspace)w.DataContext!).History.Current.Pose.Turns==1);
        Click(w.FindControl<Button>("CloseFile")!);Wait(()=>w.DataContext==null);Ready();
        w.Close();
        Console.WriteLine("PASS direct file paths, saved settings, keyboard, RTL, project, export and original protection");
    }
}
