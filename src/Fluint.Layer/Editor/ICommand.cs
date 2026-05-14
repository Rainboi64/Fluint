namespace Fluint.Layer.Editor;

public interface ICommand
{
    void Execute();
    void Undo();
}
