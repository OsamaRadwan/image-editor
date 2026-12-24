using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Editor.Core;
using Editor.Desktop;
using Editor.Persistence;

internal static partial class Program
{
    static void Flow()
    {
        DibClipboard();
        using var first=new MemoryStream(Data(640,400));
        var seeded=Store.Import(first,"Project image.png",null,false);
        var path=FileAt("Untouched.imedproj");
        using(var file=File.Create(path))Package.Write(file,seeded.FileName,seeded.Document with{SavedRevision=0},Fonts,default);
        var w=new MainWindow([path],Loc);
        void Wait(Func<bool> ready)
        {
            var watch=Stopwatch.StartNew();
            do
            {
                Pump(Task.Delay(60));
                if(watch.Elapsed.TotalSeconds>20)throw new TimeoutException("Unexpected dialog or stalled operation: "+string.Join(",",w.OwnedWindows.Select(x=>x.Title)));
            }while(!ready());
        }
        void Click(Button b)
        {
            Expect(b.IsEffectivelyEnabled,b.Name??"Dialog button");
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(Task.Delay(80));
        }
        void ClickName(string id)=>Click(w.FindControl<Button>(id)!);
        Window Modal(string title)
        {
            Wait(()=>w.OwnedWindows.Any());
            var dialog=w.OwnedWindows.First();
            Expect(dialog.Title==title,"expected "+title+" saw "+dialog.Title);return dialog;
        }
        void Choose(Window dialog,string text)=>Click(dialog.GetVisualDescendants().OfType<Button>().First(b=>b.Content as string==text));
        void Keypress(Key key,RawInputModifiers mods)
        {
            w.KeyPress(key,mods,PhysicalKey.None,"");w.KeyRelease(key,mods,PhysicalKey.None,"");Pump(Task.Delay(120));
        }
        var operating=typeof(MainWindow).GetField("operating",System.Reflection.BindingFlags.Instance|
            System.Reflection.BindingFlags.NonPublic)!;
        bool Idle()=>!(bool)operating.GetValue(w)!&&!w.FindControl<Border>("BusyPanel")!.IsVisible;
        w.Show();Wait(()=>w.DataContext is Workspace&&Idle());
        var doc=(Workspace)w.DataContext!;
        var canvas=w.FindControl<CanvasView>("Picture")!;
        Expect(!doc.Modified);
        ClickName("Rotate");Expect(doc.Modified&&doc.History.Current.Pose.Turns==1);
        ClickName("Save");Wait(()=>!doc.Modified&&Idle());
        var m=Package.Read(path,null,Fonts);Expect(m.Recipe.Pose.Turns==1&&m.Revision==1&&m.SavedRevision==1);
        ClickName("Rotate");ClickName("Export");
        var export=Modal("Export image");Capture(export,"export");
        var numbers=export.GetVisualDescendants().OfType<NumericUpDown>().ToList();
        numbers[0].Value=320;Expect(numbers[1].Value==200);
        var choice=export.GetVisualDescendants().OfType<ComboBox>().First();
        choice.SelectedIndex=1;Pump(Task.Delay(100));Expect(numbers[2].IsEffectivelyVisible);
        var matte=export.GetVisualDescendants().OfType<TextBox>().Single(b=>AutomationProperties.GetName(b)==S.Matte);
        matte.Text="wrong";Choose(export,S.ChooseFile);
        Expect(export.IsVisible&&matte.IsKeyboardFocusWithin&&numbers[0].Value==320&&numbers[1].Value==200);
        Expect(export.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.IsEffectivelyVisible&&t.Text==S.ColorHint));
        matte.Text="#F5E5DF";
        choice.SelectedIndex=2;Pump(Task.Delay(80));Expect(numbers[2].IsEffectivelyVisible&&!matte.IsEffectivelyVisible);
        choice.SelectedIndex=3;Pump(Task.Delay(90));Expect(!numbers[2].IsEffectivelyVisible);
        Choose(export,"Cancel");Expect(doc.Modified&&doc.History.Count==2);
        canvas.Focus();
        Keypress(Key.C,RawInputModifiers.Control|RawInputModifiers.Shift);Wait(Idle);
        var image=w.Clipboard!.TryGetBitmapAsync();Pump(image);
        using var copy=image.Result;
        Expect(copy!=null&&copy.PixelSize==new PixelSize(640,400),"copy native resolution");
        Keypress(Key.W,RawInputModifiers.Control);
        var close=Modal("Save your project?");Capture(close,"close");Choose(close,"Cancel");
        Expect(w.DataContext==doc&&doc.Modified);
        w.Receive([path,path]);Choose(Modal("Choose one file"),"Cancel");Expect(w.DataContext==doc);
        w.Receive([path]);Choose(Modal("Save your project?"),"Cancel");
        Expect(w.DataContext==doc&&doc.Modified&&doc.History.Current.Pose.Turns==2);
        canvas.Focus();Keypress(Key.V,RawInputModifiers.Control);
        Choose(Modal("Save your project?"),"Cancel");
        Expect(w.DataContext==doc&&doc.Modified&&doc.History.Current.Pose.Turns==2);
        ClickName("CloseFile");Choose(Modal("Save your project?"),"Keep recovery draft");Wait(()=>w.DataContext==null&&Idle()&&!w.OwnedWindows.Any());
        Expect(canvas.View==Recipe.Original&&canvas.Selected==null&&w.FindControl<StackPanel>("ObjectItems")!.Children.Count==0);
        var restored=Store.Open(doc.Draft.Key);
        Expect(restored.Document.Recipe.Pose.Turns==2);
        Expect(Package.Read(path,null,Fonts).Recipe.Pose.Turns==1);
        ClickName("HomePaste");Wait(()=>w.DataContext is Workspace&&Idle());
        var pasted=(Workspace)w.DataContext!;
        Expect(pasted.Source==new SizeI(640,400)&&pasted.Document.Source.Mime=="image/png");
        ClickName("CloseFile");Choose(Modal("Save your project?"),"Keep recovery draft");Wait(()=>w.DataContext==null&&Idle()&&!w.OwnedWindows.Any());
        ClickName("HomePaste");Wait(()=>w.DataContext is Workspace&&Idle());
        var repeated=(Workspace)w.DataContext!;
        Expect(pasted.Draft.Key!=repeated.Draft.Key&&pasted.Document.Source.Sha256==repeated.Document.Source.Sha256,"repeat paste from the same clipboard");
        ClickName("CloseFile");Choose(Modal("Save your project?"),"Keep recovery draft");Wait(()=>w.DataContext==null&&Idle()&&!w.OwnedWindows.Any());
        // An opaque clipboard can use any value for the spare channel. The
        // pasted PNG must keep the original colors and have solid alpha.
        foreach(var format in new[]{Avalonia.Platform.PixelFormat.Bgra8888,Avalonia.Platform.PixelFormat.Rgba8888})
        {
            var opaqueSize=new SizeI(63,47);
            using var storage=Editor.Rendering.ImageSource.Allocate(opaqueSize);
            var bytes=storage.GetPixelSpan();
            bool rgba=format==Avalonia.Platform.PixelFormat.Rgba8888;
            for(int i=0;i<bytes.Length;i+=4)
            {
                bytes[i]=(byte)(rgba?195:37);bytes[i+1]=92;bytes[i+2]=(byte)(rgba?37:195);
                bytes[i+3]=(byte)(i/4%256);
            }
            using var bitmap=new Bitmap(format,Avalonia.Platform.AlphaFormat.Opaque,storage.GetPixels(),
                new PixelSize(opaqueSize.W,opaqueSize.H),new Vector(96,96),storage.RowBytes);
            Pump(w.Clipboard!.SetBitmapAsync(bitmap));
            ClickName("HomePaste");Wait(()=>w.DataContext is Workspace&&Idle());
            var opaque=(Workspace)w.DataContext!;
            using var png=SkiaSharp.SKBitmap.Decode(opaque.Draft.FileName);
            Expect(opaque.Source==opaqueSize&&png.Pixels.All(c=>c==new SkiaSharp.SKColor(195,92,37,255)),
                "Opaque clipboard padding must never hide a pasted image");
            ClickName("CloseFile");Choose(Modal("Save your project?"),"Keep recovery draft");Wait(()=>w.DataContext==null&&Idle()&&!w.OwnedWindows.Any());
        }
        w.Close();DirectPathFlow();
        Console.WriteLine($"{checks} workflow checks");
    }
}
