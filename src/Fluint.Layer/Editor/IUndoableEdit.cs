namespace Fluint.Layer.Editor;

public interface IUndoableEdit
{
    void Execute();
    void Undo();
}
