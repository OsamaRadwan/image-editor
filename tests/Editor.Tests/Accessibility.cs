using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Editor.Core;
using Editor.Desktop;
using Editor.Persistence;
using Editor.Rendering;

internal static partial class Program
{
    static void Access()
    {
        void Delay(int n=100)=>Pump(Task.Delay(n));
        void Wait(Func<bool> ready)
        {
            var timer=Stopwatch.StartNew();
            while(!ready())
            {
                Delay(75);
                if(timer.Elapsed.TotalSeconds>35)throw new TimeoutException("Delayed UI action.");
            }
        }
        void Click(Button button)
        {
            Expect(button.IsEffectivelyEnabled&&button.IsEffectivelyVisible,button.Name??"control");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Delay();
        }
        string path=FileAt("صورة test.png");File.WriteAllBytes(path,Data(960,640));
        string sourceHash=Storage.HashFile(path);
        var w=new MainWindow([],Loc){Width=700,Height=490};
        var area=new PixelRect(-1200,-300,1200,800);
        Expect(MainWindow.KeepVisible(area,new(3000,2700),new(900,520))==new PixelPoint(-900,-20));
        Expect(MainWindow.KeepVisible(area,new(-3300,-400),new(1300,820))==area.Position);
        w.Show();Delay(300);
        T Get<T>(string name) where T:Control=>w.FindControl<T>(name)!;
        Button ToolButton(Tool t)=>Get<StackPanel>("Rail").Children.OfType<Button>().Single(b=>b.Tag is Tool id&&id==t);
        Button ByName(string name)=>w.GetVisualDescendants().OfType<Button>().First(b=>AutomationProperties.GetName(b)==name);
        void Press(Key key,RawInputModifiers mod=RawInputModifiers.None)
        {
            w.KeyPress(key,mod,PhysicalKey.None,"");w.KeyRelease(key,mod,PhysicalKey.None,"");Delay();
        }
        w.SetDisplay("Contrast",200,"en");Delay(200);
        Expect(Get<TextBlock>("SizeStatus").FontSize>=26);
        Expect(w.Background is ISolidColorBrush bg&&bg.Color==Avalonia.Media.Colors.Black,"contrast background");
        Capture(w,"large-home");
        w.Receive([path]);Wait(()=>w.DataContext is Workspace&& !Get<Border>("BusyPanel").IsVisible);
        var doc=(Workspace)w.DataContext!;
        var canvas=Get<CanvasView>("Picture");
        var history=doc.History;
        Click(ToolButton(Tool.Adjust));
        var brightness=Get<StackPanel>("Options").GetVisualDescendants().OfType<Slider>().First();
        brightness.Focus();Press(Key.Right);
        Expect(history.Visible.Adjust.Brightness!=0&&history.Count==0,"slider keyboard");
        Expect(!doc.CanUndo&&!doc.CanReset&&!doc.CanRedo&&history.Editing);
        var pending=history.Visible;
        w.Width=605;w.Height=440;Delay(180);Capture(w,"large-edit");
        Expect(history.Visible==pending&&history.Editing);
        w.WindowState=WindowState.Minimized;Delay();w.WindowState=WindowState.Normal;Delay();
        Expect(history.Visible==pending&&history.Editing);
        Click(Get<Button>("Discard"));Expect(!history.Editing&&history.Current==Recipe.Original);
        Click(ToolButton(Tool.Draw));Click(ByName("Draw with keyboard"));
        Press(Key.Right,RawInputModifiers.Shift);Press(Key.Down,RawInputModifiers.Shift);Press(Key.Enter);
        Expect(history.Current.Marks.Single().Points.Length==3&&history.Count==1);
        Click(ByName("Draw with keyboard"));Press(Key.Up);Press(Key.Escape);
        Expect(history.Count==1&&!history.Editing);
        Click(ToolButton(Tool.Shapes));Click(ByName("Add centered shape"));Expect(history.Current.Marks.Length==2);
        Click(ByName("Send backward"));Expect(history.Current.Marks[0].Kind==MarkKind.Rectangle);
        Click(ByName("Bring forward"));Expect(history.Current.Marks[^1].Kind==MarkKind.Rectangle);
        int actions=history.Count;
        var obj=Get<StackPanel>("ObjectItems").Children.OfType<Button>().First();Click(obj);
        Expect(Get<StackPanel>("ObjectItems").Children.OfType<Button>().Any(b=>AutomationProperties.GetItemStatus(b)=="Selected"));
        canvas.Focus();Press(Key.Delete);Expect(history.Current.Marks.Length==1);
        Press(Key.Z,RawInputModifiers.Control);Expect(history.Current.Marks.Length==2&&history.Count==actions);
        w.Width=950;w.Height=650;Delay(150);
        Click(ToolButton(Tool.Text));
        var entry=Get<StackPanel>("Options").GetVisualDescendants().OfType<TextBox>().First();
        entry.Focus();entry.SelectAll();w.KeyTextInput("خط عربي 123\nLatin ٤٥٦");Delay();
        Expect(history.Visible.Marks[^1].Text.Contains("123")&&history.Count==actions);
        Click(Get<Button>("Apply"));Expect(history.Current.Marks.Length==3&&history.Count==actions+1);
        string Pixels()
        {
            using var frame=Paint.Render(doc.Draft.FileName,doc.Document.Source,history.Current,doc.Source);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(frame.GetPixelSpan()));
        }
        var pixels=Pixels();
        var before=history.Current;
        w.SetDisplay("Light",150,"ar");Delay(300);Capture(w,"rtl");
        Expect(w.FlowDirection==FlowDirection.RightToLeft&&canvas.FlowDirection==FlowDirection.LeftToRight);
        Expect(history.Current==before&&Pixels()==pixels,"theme and direction preserve pixels");
        Expect(canvas.ToScreen(new(0,0)).X<canvas.ToScreen(new(960,0)).X,"coordinate direction");
        var first=canvas.ToSource(canvas.ToScreen(new(370,123)));
        Expect((first-new Vec(370,123)).Length()<.001);
        w.SetDisplay("Dark",200,"en");Delay();
        Click(Get<Button>("Export"));
        Wait(()=>w.OwnedWindows.Any());Delay(100);
        var dialog=w.OwnedWindows.First();Capture(dialog,"large-export");
        Expect(dialog.Height<=w.Bounds.Height||dialog.Bounds.Height<=w.Bounds.Height);
        Click(dialog.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Cancel"));
        w.SetDisplay("Dark",100,"en");Delay();
        var menu=Get<MenuItem>("EditMenu").Items.OfType<MenuItem>().Single(x=>(x.Header as string)?.Contains("Reset")==true);
        menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Wait(()=>w.OwnedWindows.Any());
        Click(w.OwnedWindows.First().GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Reset all"));
        Expect(history.Current==Recipe.Original&&history.CanUndo);
        Press(Key.Z,RawInputModifiers.Control);Expect(history.Current==before&&Pixels()==pixels);
        Expect(sourceHash==Storage.HashFile(path));
        Pump(doc.Flush());w.Hide();
        var cache=Loc.Cache;Directory.CreateDirectory(cache);
        string temp=Path.Combine(cache,"preview-"+Guid.NewGuid().ToString("N")+".tmp");
        string unknown=Path.Combine(cache,"untouched.txt");
        File.WriteAllText(temp,"preview");File.WriteAllText(unknown,"other");
        Storage.ClearPreviews(Loc);
        Expect(!File.Exists(temp)&&File.Exists(unknown)&&Store.Open(doc.Draft.Key).Document.Recipe.Marks.Length==3);
        Console.WriteLine($"{checks} accessibility and retention checks");
    }
}
