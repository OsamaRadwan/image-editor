using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Editor.Core;
using Editor.Desktop.Text;

namespace Editor.Desktop;

public sealed partial class MainWindow
{
    void BuildMenus()
    {
        bool OpenedFile()=>work!=null;
        bool ViewEnabled()=>OpenedFile()&&!Picture.Comparing;
        bool Direct()=>work!=null&&!History.Editing&&!Picture.Comparing;
        void Command(MenuItem menu,string label,Func<Task> handler,string? key=null,Func<bool>? enabled=null)
        {
            var item=new MenuItem{Header=label};
            if(key!=null)item.InputGesture=KeyGesture.Parse(key);
            item.Click+=(_,_)=>Run(handler);
            menu.Items.Add(item);
            if(enabled!=null)menuStates.Add((item,enabled));
        }
        void DirectCommand(MenuItem menu,string text,Action handler,string? key=null,Func<bool>? enabled=null)=>
            Command(menu,text,()=>{handler();return Task.CompletedTask;},key,enabled??Direct);
        Command(FileMenu,S.MenuOpen,()=>Pick(null),"Ctrl+O");
        Command(FileMenu,S.MenuProject,()=>Pick(true));
        FileMenu.Items.Add(new Separator());
        Command(FileMenu,S.MenuSave,()=>SaveProject(false),"Ctrl+S",OpenedFile);
        Command(FileMenu,S.MenuSaveAs,()=>SaveProject(true),"Ctrl+Shift+S",OpenedFile);
        Command(FileMenu,S.MenuExport,()=>ExportImage(false),"Ctrl+Shift+E",OpenedFile);
        FileMenu.Items.Add(new Separator());
        Command(FileMenu,S.MenuClose,CloseDocument,"Ctrl+W",OpenedFile);
        Command(FileMenu,S.MenuClear,ClearCache);
        DirectCommand(FileMenu,S.MenuExit,()=>Avalonia.Threading.Dispatcher.UIThread.Post(Close),enabled:()=>true);
        DirectCommand(EditMenu,S.MenuUndo,()=>Step(false),"Ctrl+Z",()=>work?.CanUndo==true);
        DirectCommand(EditMenu,S.MenuRedo,()=>Step(true),"Ctrl+Y",()=>work?.CanRedo==true);
        EditMenu.Items.Add(new Separator());
        Command(EditMenu,S.MenuPaste,Paste,"Ctrl+V");
        Command(EditMenu,S.MenuCopy,()=>ExportImage(true),"Ctrl+Shift+C",OpenedFile);
        DirectCommand(EditMenu,S.MenuDelete,RemoveSelected,"Delete",()=>Direct()&&Selection!=null);
        Command(EditMenu,S.MenuReset,ResetAll,null,()=>work?.CanReset==true&&!Picture.Comparing);
        DirectCommand(ViewMenu,S.MenuFit,Picture.Fit,"Ctrl+0",ViewEnabled);
        DirectCommand(ViewMenu,OperatingSystem.IsLinux()?S.AppPixels:S.MenuActual,Picture.Actual,"Ctrl+1",ViewEnabled);
        DirectCommand(ViewMenu,S.MenuCompare,ToggleCompare,null,OpenedFile);
        ViewMenu.Items.Add(new Separator());
        foreach(string option in new[]{"System","Light","Dark"})
            DirectCommand(ViewMenu,S.Get(option+"Theme"),()=>SetTheme(option),enabled:()=>true);
        Command(ViewMenu,S.MenuSettings,DisplayDialog,"Ctrl+,",()=>work?.History.Editing!=true);
        foreach(var t in Enum.GetValues<Tool>())Command(ToolsMenu,ToolName(t),()=>Switch(t),null,OpenedFile);
        ToolsMenu.Items.Add(new Separator());
        DirectCommand(ToolsMenu,S.RotateLeft,()=>ChangePose(p=>p.Rotate(-1)));
        DirectCommand(ToolsMenu,S.RotateRight,()=>ChangePose(p=>p.Rotate(1)));
        DirectCommand(ToolsMenu,S.FlipH,()=>ChangePose(p=>p.FlipX()));
        DirectCommand(ToolsMenu,S.FlipV,()=>ChangePose(p=>p.FlipY()));
        Command(HelpMenu,S.Shortcuts,()=>Ask(S.Shortcuts,
            S.ShortcutsText,S.Done));
        Command(HelpMenu,S.About,()=>Ask(ProductName,S.AboutText,S.Done));
    }
    void HandleKeys(object? sender,KeyEventArgs e)
    {
        if(operating||closing)
        {
            if(e.Key==Key.Escape&&activeJob!=null)CancelJob();
            return;
        }
        bool text=e.Source is TextBox or NumericUpDown ||e.Source is Visual v&&v.GetVisualAncestors().Any(x=>x is TextBox or NumericUpDown);
        var modifiers=e.KeyModifiers;bool shift=modifiers.HasFlag(KeyModifiers.Shift);
        if(gesture==Gesture.Keyboard&&!text&&modifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            StrokeKey(e.Key,shift);e.Handled=e.Key!=Key.Tab;return;
        }
        if((modifiers&~KeyModifiers.Shift)==KeyModifiers.Control)
        {
            if(text&&e.Key is Key.V or Key.Z or Key.Y or Key.C or Key.X or Key.A)return;
            switch(e.Key)
            {
                case Key.O when !shift:Run(()=>Pick(null));break;
                case Key.OemComma when !shift&&work?.History.Editing!=true:Run(DisplayDialog);break;
                case Key.V when !shift&&(work==null||Picture.IsKeyboardFocusWithin):Run(Paste);break;
                case Key.S when work!=null:Run(()=>SaveProject(shift));break;
                case Key.E when shift&&work!=null:Run(()=>ExportImage(false));break;
                case Key.C when shift&&work!=null:Run(()=>ExportImage(true));break;
                case Key.W when work!=null:Run(CloseDocument);break;
                case Key.Z when work!=null:Step(shift);break;
                case Key.Y when work!=null:Step(true);break;
                case Key.D0 or Key.NumPad0 when work!=null&&!Picture.Comparing:Picture.Fit();break;
                case Key.D1 or Key.NumPad1 when work!=null&&!Picture.Comparing:Picture.Actual();break;
                default:return;
            }
            e.Handled=true;return;
        }
        if(work==null||modifiers is not (KeyModifiers.None or KeyModifiers.Shift))return;
        if(e.Key==Key.Escape)
        {
            if(gesture!=Gesture.None)AbortGesture();
            else if(Picture.Comparing)ToggleCompare();
            else if(History.Editing)ResolveSession(false);
            else if(!text)SelectMark(null);
            e.Handled=true;return;
        }
        if(text||Picture.Comparing)return;
        if(e.Key==Key.Enter&&History.Editing&&e.Source is not Button){ResolveSession(true);e.Handled=true;return;}
        if(e.Key==Key.Space&&Picture.IsKeyboardFocusWithin){space=true;e.Handled=true;return;}
        if(History.Editing||Selection is not {} item||(!Picture.IsKeyboardFocusWithin&&!ObjectExpander.IsKeyboardFocusWithin))return;
        if(e.Key==Key.Delete){RemoveSelected();e.Handled=true;return;}
        var vec=e.Key switch {Key.Left=>new Vec(-1,0),Key.Right=>new Vec(1,0),Key.Up=>new Vec(0,-1),Key.Down=>new Vec(0,1),_=>default};
        if(vec==default)return;
        var moved=item with {Center=item.Center+History.Current.Pose.VisibleDelta(vec*(shift?10:1))};
        Commit(History.Current.Upsert(moved));e.Handled=true;
    }
    void Step(bool forward)
    {
        if(work==null||History.Editing)return;
        AbortGesture();if(Picture.Comparing)ToggleCompare();
        if(forward?History.Redo():History.Undo())Changed();
    }
    async Task ResetAll()
    {
        if(work!=null&&!History.Editing&&await Ask(S.ResetQuestion,S.ResetExplanation,S.ResetAll,S.Cancel)==0)
        {
            tool=Tool.Select;selected=null;Commit(Recipe.Original);Picture.Fit();
        }
    }
    void Commit(Recipe next,bool rebuild=true)
    {
        if(work==null||History.Editing)return;
        try{if(History.Commit(next))Changed(rebuild);}
        catch(InvalidDataException ex){Status(ex.Message);Preview();}
    }
    void Changed(bool rebuild=true)
    {
        if(Selection==null)selected=null;
        Doc.Committed();Refresh();
        if(rebuild)BuildOptions();Preview();
    }
    void ChangePose(Func<Pose,Pose> change)
    {
        if(work==null||Picture.Comparing)return;
        var r=History.Visible with{Pose=change(History.Visible.Pose)};
        if(tool==Tool.Crop) {History.Preview(r);BuildOptions();Preview();}
        else Commit(r);
        Picture.Fit();
    }
    void Pending(Recipe recipe,bool interactive=true)
    {
        try{History.Preview(recipe);Apply.IsEnabled=true;Preview(interactive);Refresh();}
        catch(InvalidDataException ex){Apply.IsEnabled=false;Status(ex.Message);}
    }
    internal async Task Switch(Tool next,Mark? edit=null)
    {
        if(work==null||!await ResolveBeforeAction())return;
        tool=next;cropRatio=0;Apply.IsEnabled=true;Status("");
        if(next!=Tool.Select)selected=null;
        if(next is Tool.Adjust or Tool.Filters or Tool.Crop or Tool.Text)
        {
            History.Begin();
            if(next==Tool.Text)
            {
                var area=History.Current.Crop.Pixels(Doc.Source);var size=History.Current.Output(Doc.Source);
                var orient=History.Current.Pose.Inverse();
                var center=area.Origin+new Vec(area.W*.5,area.H*.5);
                var m=edit??Mark.New(MarkKind.Text,center,Math.Max(1,size.W*.74),Math.Max(1,size.H*.18),0xffffff,1)
                    with{Text=S.YourText,FontSize=Math.Clamp(SizeI.Round(size.Longest*.06),1,220),Alignment=Justify.Center,
                        Angle=orient.Turns*90,Mirror=orient.Mirror};
                if(edit==null) m=m with{Height=TextRasterizer.Measure(m)};
                try{History.Preview(History.Current.Upsert(m));selected=m.Id;}
                catch(InvalidDataException){History.Cancel();tool=Tool.Select;selected=null;BuildOptions();Refresh();throw;}
            }
        }
        PanelScroll.Offset=default;BuildOptions();Refresh();Preview();
        if(next==Tool.Crop)Picture.Fit();
        if(next!=Tool.Text)Picture.Focus();
    }
    internal void ResolveSession(bool apply)
    {
        if(work==null||!History.Editing)return;
        if(apply&&!Apply.IsEnabled){Status(S.Correct);return;}
        AbortGesture();
        bool crop=tool==Tool.Crop;
        bool changed=apply&&History.Apply();
        if(!apply)History.Cancel();
        if(Selection==null)selected=null;
        tool=Tool.Select;
        if(changed)Doc.Committed();
        Status("");BuildOptions();Refresh();Preview();Picture.Focus();if(crop)Picture.Fit();
    }
    void SelectMark(Guid? id)
    {
        if(work==null||History.Editing)return;
        selected=id;tool=Tool.Select;Status("");BuildOptions();Refresh();
        Picture.Selected=id;Picture.InvalidateVisual();
    }
    void RemoveSelected()
    {
        if(Selection==null||History.Editing)return;
        var r=History.Current.Remove(selected!.Value);selected=null;Commit(r);
    }
}
