using System;
using Fluint.Layer.Editor;

namespace Fluint.Editor.Base;

public class EditorModeManager : IEditorModeManager
{
    public EditorMode Mode { get; private set; } = EditorMode.Object;
    public event Action<EditorMode> ModeChanged;

    public void ToggleMode()
    {
        Mode = Mode == EditorMode.Object ? EditorMode.Edit : EditorMode.Object;
        ModeChanged?.Invoke(Mode);
    }
}
