using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Editor.Desktop;

internal static partial class Program
{
    static void RecoveryListLifetime()
    {
        var window=new MainWindow([],Loc);
        var items=window.FindControl<StackPanel>("DraftItems")!;
        var home=window.FindControl<Control>("Home")!;
        var button=window.FindControl<Button>("Appearance")!;
        var refresh=typeof(MainWindow).GetMethod("ShowDrafts",BindingFlags.Instance|BindingFlags.NonPublic)!;
        void Tick(int ms=50){Pump(Task.Delay(ms));Dispatcher.UIThread.RunJobs();}
        void Reload()
        {
            var before=items.Children.Single();
            Pump((Task)refresh.Invoke(window,null)!);
            Expect(items.Children.Count==1&&!ReferenceEquals(before,items.Children.Single()));
            Tick(20);
        }
        Color ReadColor(bool hasDraft)
        {
            var card=(Border)items.Children.Single();
            var paint=hasDraft?card.Background:card.BorderBrush;
            Expect(paint is ISolidColorBrush,"Draft resource missing");
            return ((ISolidColorBrush)paint!).Color;
        }
        int Observe(bool hasDraft)
        {
            var references=new List<WeakReference<Control>>();
            for(int i=0;i<20;i++)
            {
                references.Add(ObserveControl(items));
                Reload();
            }
            Tick(100);
            // Test-only reachability check, separate from timed runs. The app does
            // not force a collection when clearing drafts or closing a document.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Tick();
            GC.Collect();
            int alive=references.Count(x=>x.TryGetTarget(out _));
            Console.WriteLine($"DRAFT-CARDS populated={hasDraft} detached={references.Count} reachable={alive}");
            var previous=ReadColor(hasDraft);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Tick(150);
            Expect(ReadColor(hasDraft)!=previous,"Home colors should follow the selected theme");
            return alive;
        }
        try
        {
            window.Show();Tick(150);
            for(int i=0;i<200&&(!home.IsEnabled||items.Children.Count==0);i++)Tick();
            Expect(home.IsEnabled&&items.Children.Count==1);
            int empty=Observe(false);
            var draft=Import(Data(220,160));
            Reload();
            int populated=Observe(true);
            Store.Delete(draft.Key);
            Expect(empty==0&&populated==0,"Detached draft cards remained reachable");
        }
        finally{window.Close();Tick();}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference<Control> ObserveControl(StackPanel container)=>new(container.Children[0]);
}
