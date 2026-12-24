using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Editor.Core;
using Editor.Desktop;
using Editor.Persistence;

internal static partial class Program
{
    // A private desktop still shares the user's clipboard. No clipboard calls
    // or global input are permitted. Send drop events to the local controls only.
    static class PrivateDesktop
    {
        [DllImport("user32")] static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("kernel32")] static extern uint GetCurrentThreadId();
        [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool GetUserObjectInformationW(IntPtr handle,int index,StringBuilder name,int len,out int needed);
        static string ObjectName(IntPtr h)
        {
            var s=new StringBuilder(256);
            if(h==IntPtr.Zero||!GetUserObjectInformationW(h,2,s,512,out _))throw new Win32Exception();
            return s.ToString();
        }
        public static int Run(bool software)
        {
            string desk=ObjectName(GetThreadDesktop(GetCurrentThreadId()));
            if(desk!=Environment.GetEnvironmentVariable("IE_DESK")||!desk.StartsWith("ImageEditorQA-",StringComparison.Ordinal)||
                !Guid.TryParseExact(desk["ImageEditorQA-".Length..],"N",out _))
                throw new InvalidOperationException("Requires tests/Windows/isolated.ps1");
            App.WindowFactory=_=>{
                var window=new MainWindow([],Loc){ShowActivated=false,ShowInTaskbar=false};
                window.WorkspaceReady+=async ()=>{
                    int status=0;
                    try{await Exercise(window);}
                    catch(Exception ex)
                    {
                        Console.Error.WriteLine(ex);status=1;
                        typeof(MainWindow).GetField("canClose",System.Reflection.BindingFlags.Instance|
                            System.Reflection.BindingFlags.NonPublic)!.SetValue(window,true);
                    }
                    finally{Paint.Dispose();}
                    if(Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
                        lifetime.Shutdown(status);
                };
                return window;
            };
            return Editor.Desktop.Program.Build(software).StartWithClassicDesktopLifetime([]);
        }
        [StructLayout(LayoutKind.Sequential)]
        struct FrameRect { public int Left,Top,Right,Bottom; }
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
        [DllImport("user32")] static extern IntPtr SendMessageW(IntPtr window,uint message,nuint dpi,ref FrameRect frame);

        // Exercise the real Windows backend in this same thread and private desktop.
        // Only the DPI notification is simulated. Do not change any monitor settings.
        static async Task CheckScale(MainWindow w, Workspace doc)
        {
            var hwnd=w.TryGetPlatformHandle()?.Handle??throw new InvalidOperationException("No test window");
            if(GetWindowThreadProcessId(hwnd,out uint owner)!=GetCurrentThreadId()||owner!=Environment.ProcessId)
                throw new InvalidOperationException("Unexpected test window owner");
            var canvas=w.FindControl<CanvasView>("Picture")!;
            var compare=w.FindControl<Button>("Compare")!;
            var text=Mark.New(MarkKind.Text,new(96,35),164,46,0x203D94,1) with{Text="صباح 2026 Test",FontSize=16};
            var line=Mark.New(MarkKind.Pen,new(93,85),110,28,0xC04238,5) with{Points=[new(-55,-14),new(0,14),new(55,-14)]};
            var saved=doc.History.Current with{Marks=[text,line]};
            Expect(doc.History.Commit(saved),"Prepare DPI test document");
            doc.Committed();
            byte[] Pixels(Recipe recipe)
            {
                using var frame=Paint.Render(doc.Draft.FileName,doc.Document.Source,recipe,doc.Source);
                return frame.GetPixelSpan().ToArray();
            }
            var reference=Pixels(saved);
            Expect(!reference.AsSpan().SequenceEqual(Pixels(Recipe.Original)),"Visible marks");
            await w.Switch(Tool.Adjust);
            var slider=w.FindControl<StackPanel>("Options")!.GetVisualDescendants().OfType<Slider>().First();
            slider.Value=19;
            var editing=doc.History.Visible;
            int count=doc.History.Count,original=(int)Math.Round(96*w.RenderScaling);
            Expect(editing.Adjust.Brightness==19&&doc.History.Editing);
            canvas.Actual();canvas.Zoom(2);canvas.Pan(new(12,-7));
            var sample=new Vec(70,47);
            var anchor=canvas.ToScreen(sample);
            double dx=(anchor.X-canvas.Bounds.Width/2)*canvas.Device,dy=(anchor.Y-canvas.Bounds.Height/2)*canvas.Device;
            foreach(int dpi in new[]{96,144,192,96,original})
            {
                var bounds=w.Screens.Primary!.WorkingArea;
                var rect=new FrameRect{Left=bounds.X+8,Top=bounds.Y+8,
                    Right=bounds.X+8+800*dpi/96,Bottom=bounds.Y+8+488*dpi/96};
                SendMessageW(hwnd,0x02E0,(nuint)((dpi<<16)|dpi),ref rect);
                await Task.Delay(280);
                Expect(Math.Abs(w.RenderScaling-dpi/96d)<.001&&Math.Abs(canvas.Device*canvas.Scale-2)<.001,
                    $"DPI {dpi}, scale {w.RenderScaling}, zoom {canvas.Scale*canvas.Device}");
                var point=canvas.ToScreen(sample);
                var back=canvas.ToSource(point,false);
                Expect(Math.Abs(back.X-sample.X)<.001&&Math.Abs(back.Y-sample.Y)<.001&&
                    Math.Abs((point.X-canvas.Bounds.Width/2)*canvas.Device-dx)<.01&&
                    Math.Abs((point.Y-canvas.Bounds.Height/2)*canvas.Device-dy)<.01,"DPI retained zoomed anchor");
                compare.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Expect(canvas.Comparing&&Math.Abs(canvas.Display.Center.X-canvas.Bounds.Width/2)<.01);
                compare.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Expect(!canvas.Comparing&&canvas.ToScreen(sample)==point,"Compare restored the viewport");
                Expect(doc.History.Editing&&doc.History.Current==saved&&doc.History.Visible==editing&&
                    doc.History.Count==count&&slider.Value==19,"DPI kept pending edit");
                Expect(reference.AsSpan().SequenceEqual(Pixels(doc.History.Current)),"DPI changed composed pixels");
            }
            w.ResolveSession(false);
            Expect(!doc.History.Editing&&doc.History.Count==count&&doc.History.Current==saved&&
                reference.AsSpan().SequenceEqual(Pixels(doc.History.Current)),"DPI cancel changed the document");
            Console.WriteLine($"PASS Windows simulated DPI at 100, 150 and 200 percent, zoom, anchored pan, Compare, Cancel and {reference.Length/4} identical pixels");
        }
        static async Task Exercise(MainWindow w)
        {
            async Task Until(Func<bool> ready)
            {
                var sw=Stopwatch.StartNew();
                while(!ready())
                {
                    if(sw.Elapsed.TotalSeconds>12)
                        throw new TimeoutException("Pending dialogs "+string.Join(",",w.OwnedWindows.Select(x=>x.Title)));
                    await Task.Delay(45);
                }
            }
            void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void ButtonByName(string name)=>Click(w.FindControl<Button>(name)!);
            var operating=typeof(MainWindow).GetField("operating",System.Reflection.BindingFlags.Instance|
                System.Reflection.BindingFlags.NonPublic)!;
            bool Idle()=>!(bool)operating.GetValue(w)!&&!w.FindControl<Border>("BusyPanel")!.IsVisible;
            async Task KeepDraft()
            {
                ButtonByName("CloseFile");
                await Until(()=>w.OwnedWindows.Any());
                Click(w.OwnedWindows.First().GetVisualDescendants().OfType<Button>().First(b=>b.Content as string=="Keep recovery draft"));
                // Clearing the document precedes the asynchronous read of location.json
                // for the Home list. Do not tear down the test profile until it returns.
                await Until(()=>w.DataContext==null&&Idle()&&!w.OwnedWindows.Any());
            }
            void Drop(int count)
            {
                using var outgoing=FileList(count,out _);
                ThroughOle(outgoing,"files",data=>{
                    var over=new DragEventArgs(DragDrop.DragOverEvent,data,w,new Point(90,120),KeyModifiers.None);
                    w.RaiseEvent(over);
                    Expect(over.Handled&&over.DragEffects==DragDropEffects.Copy,"Window accepted a file drag");
                    var drop=new DragEventArgs(DragDrop.DropEvent,data,w,new Point(90,120),KeyModifiers.None);
                    w.RaiseEvent(drop);
                    Expect(drop.Handled);
                });
            }
            async Task<Window> Modal(string title)
            {
                await Until(()=>w.OwnedWindows.Any(x=>x.Title==title));
                await Task.Delay(240);
                return w.OwnedWindows.Single(x=>x.Title==title);
            }
            void Choose(Window dialog,string text)=>Click(dialog.GetVisualDescendants().OfType<Button>().First(b=>b.Content as string==text));
            Drop(1);
            await Until(()=>w.DataContext is Workspace&&Idle());
            Expect(Storage.HashFile(((Workspace)w.DataContext!).Draft.FileName)==Storage.HashFile(Path.Combine(Fixtures,"edges.png")));
            Console.WriteLine("PASS Windows OLE single-file drop imported the unmodified PNG");
            var doc=(Workspace)w.DataContext!;
            // Exercise the real text control's pre-edit client in the isolated
            // desktop. Never switch keyboard layouts or inject global input.
            await w.Switch(Tool.Text);
            var field=w.FindControl<StackPanel>("Options")!.GetVisualDescendants().OfType<TextBox>().Single(t=>t.AcceptsReturn);
            field.Focus();
            await Until(()=>field.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().Any());
            var presenter=field.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().Single();
            var request=new Avalonia.Input.TextInput.TextInputMethodClientRequestedEventArgs{
                RoutedEvent=InputElement.TextInputMethodClientRequestedEvent};
            field.RaiseEvent(request);
            var client=request.Client??throw new InvalidOperationException("Missing text composition client");
            Expect(client.SupportsPreedit,"Text control must support provisional text");
            string initial=field.Text??"";
            field.CaretIndex=initial.Length;
            field.ClearSelection();
            client.SetPreeditText("مؤقت",2);
            await Until(()=>presenter.PreeditText=="مؤقت");
            Expect(field.Text==initial&&doc.History.Current.Marks.Length==0&&doc.History.Visible.Marks.Single().Text==initial,
                "Provisional characters must stay outside the document");
            client.SetPreeditText(null,null);
            await Until(()=>string.IsNullOrEmpty(presenter.PreeditText));
            Expect(field.Text==initial&&doc.History.Visible.Marks.Single().Text==initial,"Cancel composition");
            const string composed="صباح 2026";
            client.SetPreeditText(composed,composed.Length);
            await Until(()=>presenter.PreeditText==composed);
            client.SetPreeditText(null,null);
            field.RaiseEvent(new TextInputEventArgs{RoutedEvent=InputElement.TextInputEvent,Text=composed});
            await Until(()=>doc.History.Visible.Marks.Single().Text==initial+composed);
            Expect(doc.History.Count==0&&doc.History.Current.Marks.Length==0&&field.Text==initial+composed,
                "Final input must stay inside the pending tool");
            w.ResolveSession(false);
            Expect(doc.History.Current.Marks.Length==0&&!doc.History.Editing&&doc.History.Count==0,"Cancel text tool");
            Console.WriteLine("PASS Windows text client showed preedit, canceled it and inserted a mixed commit without leaking into history");
            await w.Switch(Tool.Adjust);
            var slider=w.FindControl<StackPanel>("Options")!.GetVisualDescendants().OfType<Slider>().First();
            slider.Value=23;
            w.Width=850;w.Height=660;await Task.Delay(330);
            w.WindowState=WindowState.Minimized;
            await Until(()=>w.WindowState==WindowState.Minimized);
            await Task.Delay(400);
            w.WindowState=WindowState.Normal;
            await Until(()=>w.WindowState==WindowState.Normal);
            await Task.Delay(300);
            Expect(doc.History.Visible.Adjust.Brightness==23&&doc.History.Current.Adjust.Brightness==0);
            w.ResolveSession(true);
            Expect(doc.History.Count==1&&doc.History.Current.Adjust.Brightness==23);
            Console.WriteLine("PASS Windows resize, minimize, restore and apply one pending edit");
            Drop(2);
            var chooser=await Modal("Choose one file");
            var options=chooser.GetVisualDescendants().OfType<ListBox>().Single();
            Expect(options.ItemCount==2&&options.SelectedIndex==0);
            Choose(chooser,"Cancel");
            await Until(()=>!w.OwnedWindows.Any()&&Idle());
            Expect(w.DataContext==doc&&doc.History.Count==1);
            Drop(2);
            chooser=await Modal("Choose one file");
            chooser.GetVisualDescendants().OfType<ListBox>().Single().SelectedIndex=1;
            Choose(chooser,"Open");
            var confirm=await Modal("Save your project?");
            Choose(confirm,"Cancel");
            await Until(()=>!w.OwnedWindows.Any()&&Idle());
            Expect(w.DataContext==doc&&doc.Modified&&doc.History.Current.Adjust.Brightness==23);
            Console.WriteLine("PASS Windows OLE multi-file drop, choice and both cancellation points");
            ButtonByName("Export");
            var export=await Modal("Export image");
            var area=w.Screens.Primary!.WorkingArea;
            var lost=new PixelPoint(w.Screens.All.Max(s=>s.Bounds.Right)+520,area.Bottom+300);
            w.Position=lost;export.Position=lost;
            await Task.Delay(250);
            Expect(!area.Contains(w.Position)&&!area.Contains(export.Position));
            // Simulate the screen notification without changing any host monitor.
            typeof(MainWindow).GetMethod("ScreensChanged",System.Reflection.BindingFlags.Instance|
                System.Reflection.BindingFlags.NonPublic)!.Invoke(w,[null,EventArgs.Empty]);
            await Until(()=>area.Contains(w.Position)&&area.Contains(export.Position));
            await Task.Delay(250);
            foreach(Window item in new Window[]{w,export})
            {
                double scale=item.RenderScaling;
                var frame=item.FrameSize??item.ClientSize;
                var rect=new PixelRect(item.Position,new PixelSize((int)Math.Round(frame.Width*scale),(int)Math.Round(frame.Height*scale)));
                Expect(area.Contains(rect),"Window recovery "+rect+" work area "+area);
            }
            Choose(export,"Cancel");
            await Until(()=>!w.OwnedWindows.Any()&&Idle());
            Expect(doc.Modified&&doc.History.Count==1);
            Console.WriteLine("PASS simulated monitor change restored both actual Windows frames");
            Drop(2);
            chooser=await Modal("Choose one file");
            chooser.GetVisualDescendants().OfType<ListBox>().Single().SelectedIndex=1;
            Choose(chooser,"Open");
            Choose(await Modal("Save your project?"),"Keep recovery draft");
            await Until(()=>w.DataContext is Workspace next&&next!=doc&&Idle());
            var active=(Workspace)w.DataContext!;
            Expect(active.Draft.Key!=doc.Draft.Key&&active.Document.Source.Mime=="image/jpeg");
            Expect(Storage.HashFile(active.Draft.FileName)==Storage.HashFile(Path.Combine(Fixtures,"progressive.jpg")));
            await CheckScale(w,active);
            await KeepDraft();
            Console.WriteLine("PASS Windows multi-file drop opened the chosen second file and preserved both sources");
            Expect(w.FindControl<StackPanel>("DraftItems")!.Children.Count==2,"Both recovery cards reached Home");
            var store=new DraftStore(Loc,Fonts);
            var first=store.Open(doc.Draft.Key);
            var second=store.Open(active.Draft.Key);
            Expect(first.Document.Recipe.Adjust.Brightness==23&&!first.FromBackup,"First draft retained the adjustment");
            Expect(second.Document.Recipe.Marks.Length==2&&second.Document.Recipe.Adjust.Brightness==0&&!second.FromBackup,
                "Second draft retained its marks without the canceled adjustment");
            Console.WriteLine("PASS Windows finished loading Home and reopened both recovery drafts before cleanup");
        }
    }
}
