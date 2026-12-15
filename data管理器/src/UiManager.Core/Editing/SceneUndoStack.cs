namespace UiManager.Core.Editing;

/// <summary>基于闭包的最小撤销栈：只存改动的前/后值，不存整份文档。</summary>
public sealed class SceneUndoStack
{
    private readonly List<Entry> _undo = new();
    private readonly List<Entry> _redo = new();
    private readonly int _limit;

    public SceneUndoStack(int limit = 200) => _limit = limit;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int Count => _undo.Count;
    public string? NextUndo => CanUndo ? _undo[^1].Description : null;
    public string? NextRedo => CanRedo ? _redo[^1].Description : null;

    public void Push(string description, Action undo, Action redo)
    {
        _undo.Add(new Entry(description, undo, redo));
        if (_undo.Count > _limit) _undo.RemoveAt(0);
        _redo.Clear();
    }

    public bool Undo()
    {
        if (!CanUndo) return false;
        var entry = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        entry.Undo();
        _redo.Add(entry);
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo) return false;
        var entry = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        entry.Redo();
        _undo.Add(entry);
        return true;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    private sealed record Entry(string Description, Action Undo, Action Redo);
}
