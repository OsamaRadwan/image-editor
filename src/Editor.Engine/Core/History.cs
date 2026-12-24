namespace Editor.Core;

// Recipes share unchanged mark records and stroke arrays. History never owns bitmaps.
public sealed class History(Recipe start, SizeI source)
{
    private sealed record Entry(Recipe Before,Recipe After,long Cost);
    readonly LinkedList<Entry> undo=new(),redo=new();
    long bytes;
    Recipe? draft;
    public Recipe Current {get; private set;}=start;
    public Recipe Visible => draft??Current;
    public bool Editing => draft!=null;
    public bool CanUndo => !Editing&&undo.Count>0;
    public bool CanRedo => !Editing&&redo.Count>0;
    public int Count => undo.Count;
    public void Begin(){ if (Editing) throw new InvalidOperationException(S.ErrorActiveEdit); draft=Current; }
    public void Preview(Recipe next)
    {
        if(!Editing) throw new InvalidOperationException(S.ErrorNoSession);
        Rules.Check(next,source); draft=next;
    }
    public void Cancel()=>draft=null;
    public bool Apply()
    {
        if(draft==null)return false;
        var pending=draft; draft=null;
        return Commit(pending);
    }
    static long Extra(Recipe x,Recipe y)
    {
        var retained=new HashSet<Mark>(y.Marks,ReferenceEqualityComparer.Instance);
        return x.Marks.Where(m=>!retained.Contains(m)).Sum(m=>320L+2*m.Text.Length+16L*m.Points.Length);
    }
    public bool Commit(Recipe next)
    {
        if(Editing) throw new InvalidOperationException(S.ErrorActiveEdit);
        if(next==Current) return false;
        Rules.Check(next,source);
        foreach(var e in redo) bytes-=e.Cost;
        redo.Clear();
        long cost=512L+8L*(Current.Marks.Length+next.Marks.Length)+Extra(Current,next)+Extra(next,Current);
        undo.AddLast(new Entry(Current,next,cost)); bytes+=cost;
        while(undo.Count>100||bytes>16*Rules.MiB){bytes-=undo.First!.Value.Cost; undo.RemoveFirst();}
        Current=next;return true;
    }
    public bool Undo()
    {
        if(!CanUndo)return false;
        var e=undo.Last!.Value;undo.RemoveLast();redo.AddLast(e);Current=e.Before;return true;
    }
    public bool Redo()
    {
        if(!CanRedo)return false;
        var e=redo.Last!.Value;redo.RemoveLast();undo.AddLast(e);Current=e.After;return true;
    }
}
