using System.ComponentModel;
using System.Runtime.CompilerServices;
using Editor.Core;
using Editor.Export;
using Editor.Persistence;

namespace Editor.Desktop;

public enum Tool { Select,Crop,Adjust,Filters,Text,Draw,Shapes }

public sealed class Workspace : INotifyPropertyChanged,IDisposable
{
    readonly RecoveryQueue queue;
    Recipe? saved;
    string recovery=nameof(S.Saved);
    public Draft Draft {get;}
    public History History {get;}
    public Manifest Document {get;private set;}
    public SizeI Source=>Document.Source.Upright;
    public string? FilePath {get;private set;}
    public FileStamp? Version {get;private set;}
    public ProjectLease? Lease {get;private set;}
    public bool ReadOnly=>FilePath!=null&&Lease==null;
    public bool Modified=>saved!=History.Current;
    public string Caption=>(FilePath==null?Document.Name:Path.GetFileNameWithoutExtension(FilePath))+(Modified?"  •":"")+(ReadOnly?S.ReadOnly:"");
    public string ProjectState=>Modified?S.Modified:S.ProjectSaved;
    public string Recovery=>S.Get(recovery);
    public bool CanUndo=>History.CanUndo;
    public bool CanRedo=>History.CanRedo;
    public bool CanReset=>!History.Editing&&History.Current!=Recipe.Original;
    public event PropertyChangedEventHandler? PropertyChanged;
    public Workspace(DraftStore store,Draft draft,string? file=null,FileStamp? version=null,ProjectLease? lease=null)
    {
        Draft=draft;Document=draft.Document;History=new(Document.Recipe,Source);
        queue=new(store,draft);FilePath=file;Version=version;Lease=lease;
        if(file!=null&&Document.Revision==Document.SavedRevision)saved=Document.Recipe;
        if(draft.FromBackup)recovery=nameof(S.Backup);
    }
    public void Refresh([CallerMemberName]string? _=null)=>PropertyChanged?.Invoke(this,new(null));
    public void Committed()
    {
        Document=Document.Update(History.Current,checked(Document.Revision+1));
        _=SaveRecovery();
    }
    public void Saved(string path, FileStamp stamp,ProjectLease lease)
    {
        if(lease!=Lease)Lease?.Dispose();
        FilePath=path;Version=stamp;Lease=lease;saved=History.Current;
        Document=Document with{SavedRevision=Document.Revision};
        _=SaveRecovery();
    }
    public void SavedCopy()
    {
        Lease?.Dispose();Lease=null;FilePath=null;Version=null;saved=History.Current;
        Document=Document with{SavedRevision=Document.Revision};
        _=SaveRecovery();
    }
    public void SetExport(OutputOptions opt)
    {
        Document=Document with{Export=opt};_=SaveRecovery();
    }
    public async Task<bool> SaveRecovery()
    {
        recovery=nameof(S.SavingRecovery);Refresh();
        var job=queue.Enqueue(Document);
        try
        {
            await job;
            if(job==queue.Last)recovery=nameof(S.Saved);
            return true;
        }
        catch
        {
            if(job==queue.Last)recovery=nameof(S.FailedRecovery);
            return false;
        }
        finally{Refresh();}
    }
    public async Task<bool> Flush()
    {
        try{await queue.Last;return true;} catch{return false;}
    }
    public ProjectLease? DetachLease(){var lease=Lease;Lease=null;return lease;}
    public void Dispose()=>Lease?.Dispose();
}
