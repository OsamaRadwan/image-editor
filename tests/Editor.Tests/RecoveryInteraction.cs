using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Editor.Core;
using Editor.Desktop;
using Editor.Export;
using Editor.Persistence;
using Editor.Rendering;

internal static partial class Program
{
    static void RecoveryInteraction()
    {
        var seed=Import(Data(540,360));
        var path=FileAt("named project.imedproj");
        using(var f=File.Create(path))Package.Write(f,seed.FileName,seed.Document with{SavedRevision=0},Fonts,default);
        var initial=Storage.HashFile(path);
        var w=new MainWindow([path],Loc);
        var operating=typeof(MainWindow).GetField("operating",System.Reflection.BindingFlags.NonPublic|
            System.Reflection.BindingFlags.Instance)!;
        bool Ready()=>!(bool)operating.GetValue(w)!&&!w.OwnedWindows.Any();
        void Wait(Func<bool> predicate)
        {
            var clock=Stopwatch.StartNew();
            do
            {
                Pump(Task.Delay(50));
                if(clock.Elapsed.TotalSeconds>25)throw new TimeoutException("Unexpected dialog or stalled operation: "+
                    string.Join(",",w.OwnedWindows.Select(x=>x.Title)));
            }while(!predicate());
        }
        void Click(Button b)
        {
            Expect(b.IsEffectivelyEnabled,"control availability");
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(Task.Delay(80));
        }
        void Press(string name)=>Click(w.FindControl<Button>(name)!);
        void Choose(string title,string action)
        {
            Wait(()=>w.OwnedWindows.Any());
            var dialog=w.OwnedWindows.Single();
            Expect(dialog.Title==title,"Expected "+title+" got "+dialog.Title);
            Click(dialog.GetVisualDescendants().OfType<Button>().First(b=>b.Content as string==action));
        }
        void CloseKeep(){Press("CloseFile");Choose(S.SaveQuestion,S.Keep);}
        w.Show();
        Wait(()=>w.DataContext is Workspace&&Ready());
        var doc=(Workspace)w.DataContext!;
        Expect(!doc.Modified&&!doc.ReadOnly);
        Press("Rotate");
        Wait(()=>doc.Recovery==S.Saved&&Ready());
        var previous=doc.Document;
        Expect(doc.Modified&&previous.Revision==1&&Store.Open(doc.Draft.Key).Document.Revision==1);
        var output=FileAt("edited.png");
        var export=w.RenderOutput(Destination.Prepare(output,false,Loc),doc.Draft,doc.Document,
            new OutputOptions(OutputKind.Png,doc.History.Current.Output(doc.Source)));
        Pump(export);
        Expect(export.Result.Status==Stage.Succeeded&&ImageSource.Inspect(output,"a.png","test").Raw==new SizeI(360,540));
        Expect(doc.Modified&&Storage.HashFile(path)==initial&&doc.Document==previous);
        var active=Path.Combine(doc.Draft.Folder,"manifest.json");
        var retained=Path.Combine(doc.Draft.Folder,"snapshot.test");
        // This private directory occupies the atomic-rename target on both OS families.
        // Keep the last good file alongside it to restore normal writes for Retry.
        void Block()
        {
            File.Move(active,retained);
            Directory.CreateDirectory(active);
        }
        void Unblock()
        {
            Directory.Delete(active,false);
            File.Move(retained,active);
        }
        Block();
        Press("Rotate");
        Wait(()=>doc.Recovery==S.FailedRecovery&&Ready());
        Expect(doc.Modified&&doc.History.Count==2&&doc.History.Current.Pose.Turns==2);
        Expect(!Directory.EnumerateFiles(doc.Draft.Folder,"*.tmp").Any());
        CloseKeep();Choose(S.RecoveryFailed,S.Stay);Wait(Ready);
        Expect(w.DataContext==doc&&doc.Modified&&doc.Recovery==S.FailedRecovery);
        Expect(doc.History.Current.Pose.Turns==2&&Storage.HashFile(path)==initial);
        CloseKeep();Choose(S.RecoveryFailed,S.Retry);
        // Retry while still blocked must offer recovery again. Repair, retry and close.
        Wait(()=>w.OwnedWindows.Any(x=>x.Title==S.RecoveryFailed));
        Unblock();
        Choose(S.RecoveryFailed,S.Retry);
        Wait(()=>w.DataContext==null&&Ready());
        Expect(Storage.HashFile(path)==initial);
        var restored=Store.Open(doc.Draft.Key);
        Expect(restored.Document.Recipe.Pose.Turns==2&&restored.Document.Revision==2&&restored.Document.SavedRevision==0);
        Expect(!new History(restored.Document.Recipe,doc.Source).CanUndo);
        Console.WriteLine("PASS blocked recovery, stay, failed retry, successful retry and fresh history");
        w.Receive([path]);Wait(()=>w.DataContext is Workspace&&Ready());
        doc=(Workspace)w.DataContext!;
        Expect(!doc.Modified&&!doc.ReadOnly&&doc.History.Current.Pose.Turns==0);
        Press("Rotate");Wait(()=>doc.Recovery==S.Saved&&Ready());
        var replacement=FileAt("replacement.imedproj");
        using(var f=File.Create(replacement))
            Package.Write(f,seed.FileName,seed.Document with{Name="External update",SavedRevision=0},Fonts,default);
        File.Move(replacement,path,true);
        string external=Storage.HashFile(path);
        Expect(external!=initial);
        Press("Save");Choose(S.SaveAsHint,S.Cancel);Wait(Ready);
        Expect(doc.Modified&&doc.History.Current.Pose.Turns==1&&Storage.HashFile(path)==external);
        CloseKeep();Wait(()=>w.DataContext==null&&Ready());
        using(var lease=ProjectLease.TryOpen(Loc,path))
        {
            Expect(lease!=null);
            w.Receive([path]);Wait(()=>w.DataContext is Workspace&&Ready());
            var locked=(Workspace)w.DataContext!;
            Expect(!locked.Modified&&locked.ReadOnly);
            Press("Rotate");Wait(()=>locked.Recovery==S.Saved&&Ready());
            Press("Save");Choose(S.SaveAsHint,S.Cancel);Wait(Ready);
            Expect(locked.Modified&&locked.ReadOnly&&Storage.HashFile(path)==external);
            CloseKeep();Wait(()=>w.DataContext==null&&Ready());
            Expect(Store.Open(locked.Draft.Key).Document.Recipe.Pose.Turns==1);
        }
        Console.WriteLine("PASS changed project and second writer offer Save As without replacing the other copy");
        w.Receive([path]);Wait(()=>w.DataContext is Workspace&&Ready());
        var last=(Workspace)w.DataContext!;
        Expect(!last.Modified&&!last.ReadOnly);
        Press("Rotate");Wait(()=>last.Recovery==S.Saved&&Ready());
        BlockLast(last);
        Press("Rotate");Wait(()=>last.Recovery==S.FailedRecovery&&Ready());
        CloseKeep();Choose(S.RecoveryFailed,S.Leave);
        Wait(()=>w.DataContext==null&&Ready());
        Expect(Store.Open(last.Draft.Key).Document.Revision==1&&Storage.HashFile(path)==external);
        w.Close();
        Console.WriteLine("PASS explicit leave after recovery failure keeps the last durable revision");
        Console.WriteLine($"{checks} recovery interaction checks");

        void BlockLast(Workspace current)
        {
            // Block creation of the previous-revision backup. The active file stays readable.
            var backup=Path.Combine(current.Draft.Folder,"previous.json");
            File.Delete(backup);
            Directory.CreateDirectory(backup);
        }
    }
}
