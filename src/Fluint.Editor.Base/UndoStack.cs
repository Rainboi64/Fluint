using System.Collections.Generic;
using Fluint.Layer.Editor;

namespace Fluint.Editor.Base;

public class UndoStack : IUndoStack
{
    private readonly Stack<IUndoableEdit> _undo = new();
    private readonly Stack<IUndoableEdit> _redo = new();

    public void Push(IUndoableEdit command)
    {
        command.Execute();
        _undo.Push(command);
        _redo.Clear();
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        var cmd = _undo.Pop();
        cmd.Undo();
        _redo.Push(cmd);
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        var cmd = _redo.Pop();
        cmd.Execute();
        _undo.Push(cmd);
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
