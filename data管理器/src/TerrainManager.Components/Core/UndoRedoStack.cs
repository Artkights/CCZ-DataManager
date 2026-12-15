using CCZModStudio.Models;

namespace TerrainMapManager.Core;

/// <summary>笔划级撤销/重做双栈。命令直接复用链接的 TerrainCellEditCommand（Execute/Undo）。
/// 容量 100，超出丢栈底。Execute 后压 undo 清 redo。</summary>
public sealed class UndoRedoStack
{
    public const int Capacity = 100;

    private readonly LinkedList<IMapEditCommand> _undo = new();
    private readonly LinkedList<IMapEditCommand> _redo = new();

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;

    public void Execute(IMapEditCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Execute();
        _undo.AddLast(command);
        Trim(_undo);
        _redo.Clear();
    }

    public IMapEditCommand? Undo()
    {
        if (_undo.Last is null) return null;
        var command = _undo.Last.Value;
        _undo.RemoveLast();
        command.Undo();
        _redo.AddLast(command);
        return command;
    }

    public IMapEditCommand? Redo()
    {
        if (_redo.Last is null) return null;
        var command = _redo.Last.Value;
        _redo.RemoveLast();
        command.Execute();
        _undo.AddLast(command);
        return command;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    private static void Trim(LinkedList<IMapEditCommand> stack)
    {
        while (stack.Count > Capacity) stack.RemoveFirst();
    }
}
