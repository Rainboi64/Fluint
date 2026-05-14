using Fluint.Layer.Graphics.API;

namespace Fluint.Layer.Editor;

[Initialization(InitializationMethod.Singleton)]
public interface IUndoStack : IModule
{
    void Push(ICommand command);
    void Undo();
    void Redo();
    void Clear();
}
