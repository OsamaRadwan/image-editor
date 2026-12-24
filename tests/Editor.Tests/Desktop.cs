using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Editor.Core;
using Editor.Desktop;
using Editor.Persistence;

internal static partial class Program
{
    static void Capture(Window window,string name)
    {
        Console.WriteLine($"Checked {name}");
        Dispatcher.UIThread.RunJobs();
        if(Environment.GetEnvironmentVariable("IE_BUILD")==null)return;
        var bounds=window.Bounds.Size;
        using var image=new RenderTargetBitmap(new PixelSize((int)bounds.Width,(int)bounds.Height));
        image.Render(window);
        string output=Environment.GetEnvironmentVariable("IE_BUILD")??Root;
        image.Save(Path.Combine(output,name+".png"),PngBitmapEncoderOptions.Default);
    }
    static void Desktop()
    {
        void Wait(int delay=90)=>Pump(Task.Delay(delay));
        string path=FileAt("Summer palette صورة.png");File.WriteAllBytes(path,Data(1200,800));string original=Storage.HashFile(path);
        Console.WriteLine("Starting workspace");var window=new MainWindow([],Loc);
        Console.WriteLine("Created editor");window.Show();Wait(250);
        Capture(window,"home");
        window.Receive([path]);Wait(480);
        for(int i=0;i<200&&window.DataContext==null;i++)Wait(100);
        var doc=window.DataContext as Workspace??throw new Exception("Could not open file.");
        var canvas=window.FindControl<CanvasView>("Picture")!;
        Button Find(string name)=>window.FindControl<Button>(name)!;
        void Click(Button button)
        {
            Expect(button.IsEffectivelyEnabled&&button.IsEffectivelyVisible,"disabled: "+button.Name+" "+button.Tag);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Wait();
        }
        void Rail(Tool t)=>Click(window.FindControl<StackPanel>("Rail")!.Children.Cast<Button>().Single(b=>b.Tag is Tool id&&id==t));
        T Option<T>() where T:Control=>window.FindControl<StackPanel>("Options")!.GetVisualDescendants().OfType<T>().First();
        Point At(double x,double y)=>canvas.TranslatePoint(new Point(canvas.Display.Left+x*canvas.Display.Width,canvas.Display.Top+y*canvas.Display.Height),window)!.Value;
        void Drag(Point p,Point to)
        {
            window.MouseMove(p);window.MouseDown(p,MouseButton.Left);window.MouseMove(to,RawInputModifiers.LeftMouseButton);window.MouseUp(to,MouseButton.Left);
            Wait(180);
        }
        void Keypress(Key key,RawInputModifiers flags=RawInputModifiers.None)
        {
            window.KeyPress(key,flags,PhysicalKey.None,"");window.KeyRelease(key,flags,PhysicalKey.None,"");Wait();
        }
        var history=doc.History;
        Expect(canvas.Source==new SizeI(1200,800));Capture(window,"editor");
        Rail(Tool.Adjust);var brightness=Option<Slider>();
        brightness.Value=20;brightness.Value=35;brightness.Value=42;Wait(310);
        Expect(history.Visible.Adjust.Brightness==42&&!doc.CanUndo&&history.Count==0);
        Capture(window,"adjust");Click(Find("Apply"));Expect(history.Count==1&&doc.CanUndo);
        Keypress(Key.Z,RawInputModifiers.Control);Expect(history.Current.Adjust.Brightness==0,"undo");
        Keypress(Key.Y,RawInputModifiers.Control);Expect(history.Current.Adjust.Brightness==42,"redo");
        Rail(Tool.Filters);
        Click(window.FindControl<StackPanel>("Options")!.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Sepia"));
        Expect(history.Visible.Filter.Id==Preset.Sepia);
        Click(Find("Discard"));Expect(history.Current.Filter.Id==Preset.None&&history.Count==1);
        Rail(Tool.Crop);var box=Option<ComboBox>();box.SelectedIndex=2;Wait();Capture(window,"crop");
        Expect(history.Visible.Output(doc.Source)==new SizeI(800,800));
        Click(Find("Discard"));Expect(history.Current.Output(doc.Source)==doc.Source);
        Rail(Tool.Draw);Drag(At(.15,.26),At(.63,.6));
        Expect(history.Current.Marks.Length==1&&history.Count==2,"one pen stroke");
        Rail(Tool.Shapes);Drag(At(.2,.31),At(.8,.72));
        Expect(history.Current.Marks.Length==2&&history.Count==3,"one shape");
        var beforeMove=history.Current.Marks[^1].Center;
        Drag(At(.5,.5),At(.55,.55));Expect(history.Current.Marks[^1].Center!=beforeMove&&history.Count==4,"move");
        canvas.Focus();Keypress(Key.Right,RawInputModifiers.Shift);
        Expect(history.Current.Marks[^1].Center.X>beforeMove.X+50,"arrow movement");
        var opacity=Option<Slider>();
        opacity.BringIntoView();Wait(250);
        Point OnBar(double x)=>opacity.TranslatePoint(new Point(x*opacity.Bounds.Width,opacity.Bounds.Height/2),window)!.Value;
        int before=history.Count;
        window.MouseMove(OnBar(.96));window.MouseDown(OnBar(.96),MouseButton.Left);
        foreach(var x in new[]{.8,.65,.5,.35,.2})window.MouseMove(OnBar(x),RawInputModifiers.LeftMouseButton);
        window.MouseUp(OnBar(.2),MouseButton.Left);Wait(300);
        Expect(history.Count==before+1&&history.Current.Marks[^1].Opacity<50,"one entry per opacity drag");
        Keypress(Key.Z,RawInputModifiers.Control);
        Expect(history.Current.Marks[^1].Opacity==100,"opacity restores in one step");
        Rail(Tool.Text);var content=Option<TextBox>();content.Text="\U0001F984";Wait();
        Expect(!Find("Apply").IsEnabled,"unsupported font refuses commit");
        content.Text="Summer 2026\nألوان الصيف";Wait(400);
        Capture(window,"text");Expect(history.Visible.Marks.Length==3&&history.Current.Marks.Length==2);
        Click(Find("Apply"));Expect(history.Current.Marks[^1].Text=="Summer 2026\nألوان الصيف");
        canvas.Actual();
        canvas.Pan(new Vec(-80.5,34));
        var anchor=new Point(canvas.Bounds.Width/2,canvas.Bounds.Height/2);
        var anchored=canvas.ToSource(anchor,false);
        var state=history.Current;
        int steps=history.Count;
        var originalMark=state.Marks[^1];
        var initialPoint=canvas.ToScreen(originalMark.Center);
        foreach(double factor in new[]{1,1.5,2,1.5,1})
        {
            canvas.UpdateScale(factor);
            var mapped=canvas.ToScreen(originalMark.Center);
            var delta=(mapped-anchor)*factor-(initialPoint-anchor);
            Expect(((Vector)delta).Length<.0001,"display-scale invariant annotation position");
            Expect((canvas.ToSource(anchor,false)-anchored).Length()<.0001,"retained viewport anchor");
            Expect(Math.Abs(canvas.Scale*factor-1)<.0001,"device pixels at 100%");
            Expect((canvas.ToSource(mapped,false)-originalMark.Center).Length()<.0001,"coordinate inversion");
            Expect(history.Count==steps&&history.Current==state&&state.Marks[0].Stroke==history.Visible.Marks[0].Stroke&&
                state.Output(doc.Source)==history.Visible.Output(doc.Source)&&originalMark.FontSize==history.Visible.Marks[^1].FontSize,"document independent of display");
        }
        canvas.Fit();
        Click(Find("ZoomIn"));double zoom=canvas.Scale;int count=history.Count;
        canvas.Pan(new Vec(65,12));
        var savedView=canvas.Display;
        Click(Find("Compare"));Expect(canvas.Comparing);
        canvas.Fit();canvas.Actual();canvas.Pan(new Vec(12,33));canvas.Zoom(2);
        Click(Find("Compare"));Expect(canvas.Display==savedView,"comparison preserves the full viewport");
        Expect(canvas.Scale==zoom&&history.Count==count);
        Click(Find("Fit"));Click(Find("Rotate"));Expect(history.Current.Output(doc.Source)==new SizeI(800,1200));
        Keypress(Key.Z,RawInputModifiers.Control);
        Click(Find("Appearance"));window.Width=925;window.Height=630;Wait(250);Capture(window,"small");
        Expect(Storage.HashFile(path)==original);var flush=doc.Flush();Pump(flush);Expect(flush.Result);
        var recovery=Store.Open(doc.Draft.Key);Expect(recovery.Document.Recipe.Marks.Length==3);
        window.Hide();
        var second=new MainWindow([],Loc);second.Show();Wait(200);Capture(second,"recent");second.Close();
        Console.WriteLine($"{checks} desktop checks");
    }
}
