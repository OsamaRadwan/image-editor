using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Editor.Core;
using Editor.Desktop.Text;
using Editor.Export;
using Editor.Persistence;
using Editor.Rendering;

namespace Editor.Desktop;

public sealed partial class MainWindow
{
    static FilePickerFileType Pictures=>new(S.Pictures){Patterns=["*.jpg","*.jpeg","*.jpe","*.png","*.webp","*.bmp"]};
    static FilePickerFileType Projects=>new(S.Projects){Patterns=["*.imedproj"]};
    static FilePickerFileType Any=>new(S.Any){Patterns=[..Pictures.Patterns!,..Projects.Patterns!]};
    static string Bytes(long value)=>value<1024?$"{value} B":value<1024*1024?$"{value/1024d:0.#} KB":$"{value/1048576d:0.#} MiB";
    async Task ClearCache()
    {
        if(await Ask(S.ClearQuestion,S.ClearExplanation,S.Clear,S.Cancel)!=0)return;
        CancelPreview();
        await Heavy(()=>{renderer.Dispose();MemoryPlan.ReleaseFreePages();Storage.ClearPreviews(locations);return true;},default);
        Status(S.CacheCleared);
    }
    async Task ShowDrafts()
    {
        var items=await Task.Run(drafts.List);
        DraftItems.Children.Clear();
        // Observe theme resources from each card. A subscription on the window
        // would keep every replaced card and its handlers alive until exit.
        if(items.Count==0)
        {
            var icon=new Glyph{Kind="clock",Width=30,Height=30,HorizontalAlignment=HorizontalAlignment.Left};
            var stack=Stack(icon,Label(S.NoDrafts,"section"),Label(S.DraftInfo,"muted"));
            stack.Spacing=12;
            var card=new Border{Padding=new Thickness(22),CornerRadius=new CornerRadius(12),BorderThickness=new Thickness(1),Child=stack};
            card.Bind(Border.BorderBrushProperty,card.GetResourceObservable("Line"));
            DraftItems.Children.Add(card);
        }
        foreach(var item in items)
        {
            var name=Label(item.Name,"",false);name.TextTrimming=TextTrimming.CharacterEllipsis;name.FontWeight=FontWeight.SemiBold;
            string info=item.Bytes==0?S.Attention:$"{item.Modified.ToLocalTime():dd MMM, HH:mm}   ·   {Bytes(item.Bytes)}"+(item.Backup?S.DraftBackup:"");
            var open=Btn(item.Name,()=>Run(()=>Reopen(item.Key)),style:"flat");
            open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            open.Content=Stack(name,Label(info,"muted"));
            var rename=Btn("",()=>Run(async()=>{
                if(await RenameDialog(item.Name) is {} text){await Task.Run(()=>drafts.Rename(item.Key,text));await ShowDrafts();}
            }),"draw","flat",S.RenameDraft);
            var delete=Btn("",()=>Run(async()=>{
                if(await Ask(S.DeleteQuestion,S.DeleteExplanation,S.DeleteDraft,S.Cancel)==0)
                {await Task.Run(()=>drafts.Delete(item.Key));await ShowDrafts();}
            }),"delete","flat",S.DeleteRecovery);
            var grid=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto,Auto"),Children={open,rename,delete}};
            Grid.SetColumn(rename,1);Grid.SetColumn(delete,2);
            var card=new Border{CornerRadius=new CornerRadius(9),Padding=new Thickness(6),Child=grid};
            card.Bind(Border.BackgroundProperty,card.GetResourceObservable("Surface"));
            DraftItems.Children.Add(card);
        }
        DraftSize.Text=items.Count==0?S.OriginalsKept:string.Format(S.DraftStats,items.Count,Bytes(items.Sum(x=>x.Bytes)));
    }
    async Task Pick(bool? project)
    {
        var options=new FilePickerOpenOptions {
            Title=project switch {true=>S.OpenProject,false=>S.OpenImage,_=>S.OpenAnything},
            FileTypeFilter=project switch {true=>[Projects],false=>[Pictures,FilePickerFileTypes.All],_=>[Any,Pictures,Projects,FilePickerFileTypes.All]},
            AllowMultiple=false};
        if(appearance.DirectPaths||!StorageProvider.CanOpen)
        {
            var entry=await EnterPath(this,options.Title!,null,null,StorageProvider.CanOpen);
            if(entry.Path!=null)await OpenPaths([entry.Path]);
            if(!entry.Browse)return;
        }
        if(!StorageProvider.CanOpen)throw new IOException(S.NoPicker);
        var files=await GtkPicker.Observe(this,StorageProvider.OpenFilePickerAsync(options));
        try {if(files.Count!=0)await OpenFiles(files);}
        finally{foreach(var file in files)file.Dispose();}
    }
    async Task OpenFiles(IReadOnlyList<IStorageFile> files)
    {
        int i=await ChooseFile(files.Select(x=>x.Name).ToArray());
        if(i<0||!await MayLeave())return;
        var item=files[i];string? path=item.TryGetLocalPath();
        await Import(item.Name,path,item.OpenReadAsync,path==null?StreamTarget.Identity(item.Path):null);
    }
    readonly Queue<string[]> incoming=new();
    void ContinueIncoming()
    {
        if(!canClose&&!exitAfterWork&&!operating&&!closing&&incoming.TryDequeue(out var next))
            Dispatcher.UIThread.Post(()=>Receive(next));
    }
    internal bool TryReceive(string[] paths)
    {
        if(!IsVisible||closing||canClose||exitAfterWork||incoming.Count>=32)return false;
        Receive(paths);
        return true;
    }
    public void Receive(string[] paths)
    {
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        Activate();
        if(paths.Length==0)return;
        if(operating||closing){incoming.Enqueue(paths);return;}
        Run(()=>OpenPaths(paths));
    }
    internal async Task OpenPaths(string[] paths)
    {
        int i=await ChooseFile(paths);
        if(i<0||!await MayLeave())return;
        string path=Path.GetFullPath(paths[i]);
        await Import(Path.GetFileName(path),path,()=>Task.FromResult<Stream>(File.OpenRead(path)));
    }
    async Task Paste()
    {
        var clipboard=Clipboard??throw new IOException(S.NoClipboard);
        var bitmap=await ReadPasteImage(clipboard);
        if(bitmap==null){Status(S.ClipboardHint);return;}
        // An in-process transfer can hand back the exact bitmap we still supply on demand.
        // Only release a separately acquired image when this paste finishes or is canceled.
        using var acquired=ReferenceEquals(bitmap,clipboardImage)?null:bitmap;
        SizeI size=new(bitmap.PixelSize.Width,bitmap.PixelSize.Height);
        Rules.CheckSize(size);MemoryPlan.Admit(size,size,false,true);
        if(!await MayLeave())return;
        CancelPreview();
        Directory.CreateDirectory(locations.Cache);
        string scratch=Path.Combine(locations.Cache,"clipboard-"+Guid.NewGuid().ToString("N")+".tmp");
        var flags=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.ReadWrite,Share=FileShare.None};
        if(OperatingSystem.IsLinux())flags.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
        else flags.Options=FileOptions.DeleteOnClose;
        await using var stream=new FileStream(scratch,flags);
        if(OperatingSystem.IsLinux())File.Delete(scratch); // anonymous file, closed even on process exit
        await Busy(S.Copying,async token=>{
            using var pixels=ImageSource.Allocate(size);
            ReadClipboardBitmap(bitmap,pixels);
            return await Heavy(()=>{
                token.ThrowIfCancellationRequested();
                Renderer.Encode(pixels,new(OutputKind.Png,size),stream);
                token.ThrowIfCancellationRequested();
                return true;
            },token);
        });
        stream.Position=0;
        await Import(S.Clipboard+DateTime.Now.ToString("yyyy-MM-dd HH-mm")+".png",null,()=>Task.FromResult<Stream>(stream));
    }
    async Task Import(string name,string? path,Func<Task<Stream>> open,string? providerId=null)
    {
        bool package=Path.GetExtension(name).Equals(".imedproj",StringComparison.OrdinalIgnoreCase);
        bool alias=false;
        if(package&&path!=null)
        {
            alias=new FileInfo(path).LinkTarget!=null;
            path=await Task.Run(()=>LocalPath.Resolve(path));
        }
        bool same=package&&path!=null&&work?.FilePath is {} current&&Storage.PathKey(path)==Storage.PathKey(current);
        ProjectLease? lease=null;Draft? draft=null;
        try
        {
            await Busy(S.Opening,async token=>{
                var file=package?path:null;
                FileStamp? stamp=null;
                if(file!=null)
                {
                    if(!alias&&!same)lease=await Task.Run(()=>ProjectLease.TryOpen(locations,file),token);
                    if(lease!=null||same)
                    {
                        try{stamp=await Task.Run(()=>{
                            if((File.GetAttributes(file)&FileAttributes.ReadOnly)!=0)return null;
                            return FileStamp.Capture(file);
                        },token);}
                        catch(InvalidDataException){stamp=null;}
                        if(stamp==null){lease?.Dispose();lease=null;same=false;}
                    }
                }
                await using var source=await open();
                draft=await Task.Run(()=>drafts.Import(source,name,path,package,token,providerId),token);
                if(stamp!=null&&stamp!=await Task.Run(()=>FileStamp.Capture(file!),token))throw new IOException(S.ProjectChanged);
                var first=await FirstImage(draft,token);
                if(same)lease=work?.DetachLease();
                ActivateDraft(new(drafts,draft,file,stamp,lease),first);
                draft=null;lease=null;
                return true;
            });
        }
        finally
        {
            lease?.Dispose();
            if(draft!=null)await Task.Run(()=>drafts.Delete(draft.Key));
        }
    }
    async Task Reopen(Guid key)
    {
        if(!await MayLeave())return;
        await Busy(S.Restoring,async token=>{
            var draft=await Task.Run(()=>drafts.Open(key),token);
            var image=await FirstImage(draft,token);
            ActivateDraft(new(drafts,draft),image);
            return true;
        });
    }
    internal event Action? SourceRetained;
    async Task<Bitmap> FirstImage(Draft d,CancellationToken token)
    {
        CancelPreview();SourceRetained?.Invoke();var m=d.Document;
        using var raw=await Heavy(()=>renderer.Render(d.FileName,m.Source,m.Recipe,m.Recipe.Output(m.Source.Upright).Fit(1024),token,preview:true),token);
        token.ThrowIfCancellationRequested();
        return CopyPixels(raw);
    }
    void ActivateDraft(Workspace next,Bitmap first)
    {
        work?.Dispose();work=next;DataContext=work;
        tool=Tool.Select;selected=null;lastPenRecipe=null;Picture.Selected=null;Picture.IsCrop=false;
        Picture.Source=next.Source;Picture.View=next.History.Current;
        Picture.ShowTransparency=next.Document.Source.Mime!="image/jpeg";
        Picture.SetImage(first);Picture.Fit();
        BuildOptions();Refresh();
        Status(next.ReadOnly?S.Locked:next.Draft.FromBackup?S.Restored:"");
        if(ImageSource.Details(next.Document.Source).ConvertedToSrgb)
            Status(S.Converted);
        if(next.History.Current.Output(next.Source).Longest>1024)Preview();
        Dispatcher.UIThread.Post(()=>Picture.Focus());
    }
    async Task<bool> ResolveBeforeAction()
    {
        AbortGesture();
        if(Picture.Comparing)ToggleCompare();
        if(work==null||!History.Editing)return true;
        if(History.Current==History.Visible){ResolveSession(false);return true;}
        int answer=await Ask(S.Finish,S.ApplyOrDiscard,S.Apply,S.Discard,S.Cancel);
        if(answer is not (0 or 1))return false;
        ResolveSession(answer==0);return !History.Editing;
    }
    async Task<bool> MayLeave()
    {
        if(work==null)return true;
        if(!await ResolveBeforeAction())return false;
        if(Doc.Modified)
        {
            var choice=await Ask(S.SaveQuestion,S.SaveExplanation,S.Save,S.Keep,S.Cancel);
            if(choice==0){if(!await SaveProject(false))return false;}
            else if(choice!=1)return false;
        }
        while(!await Doc.Flush())
        {
            int answer=await Ask(S.RecoveryFailed,S.RecoveryExplanation,S.Retry,S.Stay,S.Leave);
            if(answer==2)return true;
            if(answer!=0)return false;
            await Doc.SaveRecovery();
        }
        return true;
    }
    internal async Task CloseDocument()
    {
        if(!await MayLeave())return;
        CancelPreview();work?.Dispose();work=null;DataContext=null;Picture.SetImage(null);
        lastPenRecipe=null;selected=null;Picture.Selected=null;Picture.IsCrop=false;
        Picture.View=Recipe.Original;Picture.Source=new(1,1);Picture.Fit();
        Options.Children.Clear();ObjectItems.Children.Clear();ObjectExpander.IsExpanded=false;
        await Heavy(()=>{renderer.Dispose();MemoryPlan.ReleaseFreePages();return true;},default);
        Refresh();Status("");await ShowDrafts();
    }
    async void OnClosingRequest(object? sender,WindowClosingEventArgs e)
    {
        if(canClose)return;
        if(work==null&&!operating){canClose=true;return;}
        e.Cancel=true;
        if(closing)return;
        closing=true;
        try
        {
            await Task.Yield();
            if(operating)
            {
                if(exporting)
                {
                    var action=await Ask(S.Exporting,S.WaitExplanation,S.Wait,S.CancelExport,S.Return);
                    if(action is 0 or 1)
                    {
                        if(action==1)CancelJob();
                        if(operating)exitAfterWork=true;else Dispatcher.UIThread.Post(Close);
                    }
                }
                return;
            }
            if(await MayLeave()){canClose=true;Close();}
        }
        catch(Exception ex){await Ask(S.CannotClose,Explain(ex),S.Okay);}
        finally{closing=false;ContinueIncoming();}
    }
    sealed record OutputChoice(Destination? Local,IStorageFile? File=null,StreamTarget? Provider=null):IDisposable
    {
        public void Dispose()=>File?.Dispose();
    }
    static string ExportName(Manifest m)=>SafeName(Path.GetFileNameWithoutExtension(m.Source.Name))+"_edited";
    // A new destination need not exist yet. No write handle or placeholder
    // is created until the conflict and original-file checks have succeeded.
    sealed record PickedOutput(string? LocalPath,IStorageFile? File);
    async Task<PickedOutput?> PickOutput(Window owner,string title,string name,string ext)
    {
        var provider=owner.StorageProvider;
        if(appearance.DirectPaths||!provider.CanSave)
        {
            var entry=await EnterPath(owner,title,name,ext,provider.CanSave);
            if(!entry.Browse)return entry.Path==null?null:new(entry.Path,null);
        }
        if(!provider.CanSave)throw new IOException(S.Unavailable);
        var type=new FilePickerFileType(title){Patterns=["*"+ext]};
        var options=new FilePickerSaveOptions{
            Title=title,SuggestedFileName=name+ext,DefaultExtension=ext.TrimStart('.'),FileTypeChoices=[type],ShowOverwritePrompt=false};
        var item=await GtkPicker.Observe(owner,provider.SaveFilePickerAsync(options));
        return item==null?null:new(null,item);
    }
    async Task<OutputChoice?> ChooseDestination(string title,string name,string ext,PickedOutput? initial=null)
    {
        for(;;)
        {
            var picked=initial??await PickOutput(this,title,name,ext);
            initial=null;
            if(picked==null)return null;
            var file=picked.File;
            bool retained=false;
            try
            {
                string? path=picked.LocalPath??file?.TryGetLocalPath();
                var doc=Doc;
                if(path==null)
                {
                    if(file==null)throw new IOException(S.Unavailable);
                    if(!file.Name.EndsWith(ext,StringComparison.OrdinalIgnoreCase)&&
                        !(ext==".jpg"&&file.Name.EndsWith(".jpeg",StringComparison.OrdinalIgnoreCase)))
                        throw new IOException(S.Extension);
                    var provider=new StreamTarget(file.Path,file.Name,file.OpenWriteAsync,
                        async()=>(await file.GetBasicPropertiesAsync())?.Size,file.OpenReadAsync);
                    await provider.EnsureNew(doc.Draft.ProviderId);
                    var response=await Ask(S.ProviderQuestion,
                        S.ProviderExplanation,
                        S.SaveCopy,S.AnotherName,S.Cancel);
                    if(response==1)continue;
                    if(response!=0)return null;
                    retained=true;return new(null,file,provider);
                }
                if(!Path.HasExtension(path))path+=ext;
                var target=await Task.Run(()=>{
                    var dest=Destination.Prepare(path,File.Exists(path),locations,doc.Draft.Original,doc.Draft.FileName,doc.FilePath);
                    dest.Protect(doc.Draft);
                    return dest;
                });
                if(target.Expected!=null)
                {
                    int c=await Ask(S.Exists,Path.GetFileName(path)+S.ExistsExplanation,S.NewName,S.Replace,S.Cancel);
                    if(c==0)continue;
                    if(c!=1)return null;
                }
                return new(target);
            }
            finally{if(!retained)file?.Dispose();}
        }
    }
    async Task<bool> SaveProject(bool saveAs)
    {
        if(work==null||!await ResolveBeforeAction())return false;
        var doc=Doc;
        if(!saveAs&&doc.FilePath!=null&&(doc.ReadOnly||!await Task.Run(()=>MatchesSaved(doc))))
        {
            if(await Ask(S.SaveAsHint,S.Outside,S.SaveAs,S.Cancel)!=0)return false;
            saveAs=true;
        }
        for(;;)
        {
            try{return await SaveProjectCopy(doc,saveAs);}
            catch(DestinationConflictException ex)
            {
                if(exitAfterWork||await Ask(S.SaveAsHint,ex.Message,S.SaveAs,S.Cancel)!=0)return false;
                saveAs=true;
            }
        }
    }
    async Task<bool> SaveProjectCopy(Workspace doc,bool saveAs)
    {
        bool choose=saveAs||doc.FilePath==null;
        using var choice=choose?await ChooseDestination(S.Save,SafeName(doc.Document.Name),".imedproj"):
            new OutputChoice(new Destination(doc.FilePath!,doc.Version));
        if(choice==null)return false;
        if(choice.Provider is {} provider)
        {
            var snapshot=doc.Document;
            var result=await Busy(S.Saving,token=>publisher.SendAsync(provider,doc.Draft.ProviderId,
                target=>Task.Run(()=>publisher.Save(target,doc.Draft,snapshot,TextRasterizer.FontSet,token),token),token));
            doc.SavedCopy();Status(result.Verified?S.ProjectSaved:S.ProviderSaved);return true;
        }
        var dest=choice.Local!;
        var lease=choose?await Task.Run(()=>ProjectLease.TryOpen(locations,dest.Path)):doc.Lease;
        if(lease==null)throw new DestinationConflictException(S.AnotherWriter);
        try
        {
            var snapshot=doc.Document;
            var version=await Busy(S.Saving,token=>Task.Run(()=>{
                var saved=publisher.Save(dest,doc.Draft,snapshot,TextRasterizer.FontSet,token);
                var stamp=FileStamp.Capture(dest.Path);
                if(stamp.Sha256!=saved.Hash)throw new DestinationConflictException(S.ErrorProjectConflict);
                return stamp;
            },token));
            doc.Saved(dest.Path,version,lease);Status(S.ProjectSaved);return true;
        }
        finally {if(lease!=doc.Lease)lease.Dispose();}
    }
    static bool MatchesSaved(Workspace doc)
    {
        try{return File.Exists(doc.FilePath)&&doc.Version==FileStamp.Capture(doc.FilePath!);}
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException){return false;}
    }
    static string SafeName(string value)
    {
        var invalid=Path.GetInvalidFileNameChars();
        var text=new string(value.Select(c=>invalid.Contains(c)?'_':c).Take(180).ToArray()).Trim(' ','.');
        return text.Length>0?text:S.Image;
    }
    internal Task<Receipt> RenderOutput(Destination destination,Draft draft,Manifest snapshot,OutputOptions options,
        CancellationToken token=default,IProgress<Stage>? progress=null)=>
        Heavy(()=>publisher.Export(renderer,destination,draft,snapshot,options,token,progress),token);
    async Task ExportImage(bool copy)
    {
        if(work==null||!await ResolveBeforeAction())return;
        var doc=Doc;var snapshot=doc.Document;
        OutputInput? request;
        if(copy)
        {
            var native=new OutputOptions(OutputKind.Png,History.Current.Output(doc.Source));
            var size=await Task.Run(()=>MemoryPlan.Propose(doc.Draft.FileName,snapshot,native,true));
            if(size==null){await Ask(S.TooLarge,S.NoSize,S.Okay);return;}
            if(size==native.Size)request=new(native);
            else
            {
                if(await Ask(S.TooLarge,string.Format(S.TrySize,native.Size,size),S.ChooseSize,S.Cancel)!=0)return;
                request=await ExportDialog(snapshot,true,native with{Size=size.Value});
            }
        }
        else request=await ExportDialog(snapshot,false);
        while(request!=null)
        {
            CancelPreview();
            var opt=request.Options;
            try
            {
                if(!copy){await PublishImage(doc,snapshot,opt,request.File!);return;}
                var clipboard=Clipboard??throw new IOException(S.NoClipboard);
                using var raw=await Busy(S.Copying,token=>Heavy(()=>renderer.Render(doc.Draft.FileName,
                    snapshot.Source,snapshot.Recipe,opt.Size,token,clipboard:true),token));
                var image=CopyPixels(raw);
                try{await clipboard.SetBitmapAsync(image);}
                catch{image.Dispose();throw;}
                clipboardImage?.Dispose();clipboardImage=image;Status(string.Format(S.Copied,opt.Size));return;
            }
            catch(InsufficientMemoryException)
            {
                var safe=await Task.Run(()=>MemoryPlan.Propose(doc.Draft.FileName,snapshot,opt,copy,smaller:true));
                if(safe==null){await Ask(S.TooLarge,S.NoSize,S.Okay);return;}
                if(await Ask(S.TooLarge,string.Format(S.TrySize,opt.Size,safe),S.ChooseSize,S.Cancel)!=0)return;
                request=await ExportDialog(snapshot,copy,opt with{Size=safe.Value});
            }
        }
    }
    async Task PublishImage(Workspace doc,Manifest snapshot,OutputOptions opt,PickedOutput initial)
    {
        PickedOutput? item=initial;
        for(;;)
        {
            try{await WriteImage(doc,snapshot,opt,item);return;}
            catch(DestinationConflictException ex)
            {
                if(exitAfterWork||await Ask(S.Exists,ex.Message,S.NewName,S.Cancel)!=0)return;
                item=null;
            }
        }
    }
    async Task WriteImage(Workspace doc,Manifest snapshot,OutputOptions opt,PickedOutput? initial)
    {
        using var choice=await ChooseDestination(S.ExportImage,ExportName(snapshot),opt.Extension,initial);
        if(choice==null)return;
        var progress=new Progress<Stage>(stage=>{if(exporting&&activeJob?.IsCancellationRequested==false)BusyText.Text=S.Get(stage.ToString());});
        exporting=true;Receipt receipt;
        try
        {
            receipt=await Busy(S.Preparing,token=>{
                Task<Receipt> Write(Destination target)=>RenderOutput(target,doc.Draft,snapshot,opt,token,progress);
                return choice.Provider is {} provider?publisher.SendAsync(provider,doc.Draft.ProviderId,Write,token,progress):Write(choice.Local!);
            });
        }
        finally{exporting=false;}
        doc.SetExport(opt);
        string result=$"{opt.Size} px   ·   {Bytes(receipt.Bytes)}";
        Status((receipt.Verified?S.Exported:S.Sent)+result);
        if(exitAfterWork)return;
        if(choice.Provider is {} remote)
        {
            await Ask(receipt.Verified?S.ImageExported:S.ImageSent,remote.Name+"\n"+result+
                (receipt.Verified?"":S.ProviderUnverified),S.Done);
            return;
        }
        var dest=choice.Local!;
        int pick=await Ask(S.ImageExported,Path.GetFileName(dest.Path)+"\n"+result,S.Done,S.OpenImage,S.Folder);
        if(pick==1)await Launcher.LaunchFileInfoAsync(new FileInfo(dest.Path));
        if(pick==2)await Launcher.LaunchUriAsync(new Uri(Path.GetDirectoryName(dest.Path)!+Path.DirectorySeparatorChar));
    }
}
