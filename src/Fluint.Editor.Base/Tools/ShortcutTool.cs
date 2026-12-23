using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Tools;

/// <summary>
///     The shortcuts that belong to the editor rather than to one tool: undo, redo, and switching between
///     Object and Edit mode. Always on.
/// </summary>
public class ShortcutTool : ITool
{
    private readonly IGeometrySystem    _system;
    private readonly IEditorModeManager _modeManager;
    private readonly IUndoStack         _undoStack;
    private readonly ILogger            _logger;

    public ShortcutTool(ModulePacket packet)
    {
        _system      = packet.GetSingleton<IGeometrySystem>();
        _modeManager = packet.GetSingleton<IEditorModeManager>();
        _undoStack   = packet.GetSingleton<IUndoStack>();
        _logger      = packet.GetSingleton<ILogger>();
    }

    public bool AlwaysOn => true;

    public void Activate(IViewportContext context)
    {
    }

    public void Deactivate(IViewportContext context)
    {
    }

    public void Tick(IViewportContext ctx, InputFrame input)
    {
        // Ctrl held (a level) + Z pressed (an edge). Shortcuts match their modifiers exactly, so
        // Ctrl+Shift+Z is redo and never also undo.
        if (input.IsShortcutJustPressed(Key.Z, Key.LeftControl, Key.LeftShift))
        {
            _undoStack.Redo();
            input.ConsumeKeyboard();
            _logger.Information("[ShortcutTool] Redo");
        }
        else if (input.IsShortcutJustPressed(Key.Z, Key.LeftControl))
        {
            _undoStack.Undo();
            input.ConsumeKeyboard();
            _logger.Information("[ShortcutTool] Undo");
        }
        else if (input.IsBindingJustPressed("GRID_SIZE_INCREASE"))
        {
            ctx.Grid.Offsets = new Vector2(ctx.Grid.Offsets.X + 2, ctx.Grid.Offsets.Y + 2);
            input.ConsumeKeyboard();
        }
        else if (input.IsShortcutJustPressed(Key.Tab))
        {
            if (!EditorModeTransitions.Toggle(_modeManager, _system))
            {
                _logger.Information("[ShortcutTool] There is no mesh to edit — staying in {0} mode", _modeManager.Mode);
            }
            else
            {
                _logger.Information("[ShortcutTool] Mode toggled → {0}", _modeManager.Mode);
            }

            input.ConsumeKeyboard();
        }
    }
}
