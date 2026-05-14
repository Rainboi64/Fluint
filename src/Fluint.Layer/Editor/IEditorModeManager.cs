using System;
using Fluint.Layer.Graphics.API;

namespace Fluint.Layer.Editor;

[Initialization(InitializationMethod.Singleton)]
public interface IEditorModeManager : IModule
{
    EditorMode Mode { get; }
    void ToggleMode();
    event Action<EditorMode> ModeChanged;
}
