using Fluint.Editor.Base.Transform;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Transform;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.StateManagement;

namespace Fluint.Editor.Base.Tools;

public class TransformTool : ITool
{
    private sealed class TransformToolState : IState
    {
        public TransformSession Session;
    }

    private readonly IGeometrySystem _system;
    private readonly IUndoStack      _undoStack;
    private readonly ILogger         _logger;

    public TransformTool(ModulePacket packet)
    {
        _system    = packet.GetSingleton<IGeometrySystem>();
        _undoStack = packet.GetSingleton<IUndoStack>();
        _logger    = packet.GetSingleton<ILogger>();
    }

    public TransformSession CurrentSession(IViewportContext ctx)
        => ctx.GetState<TransformToolState>().Session;

    public void Begin(IViewportContext context)
    {
        context.AddState(new TransformToolState());
        context.OnTick += OnTick;
        _logger.Debug("[TransformTool] Begin — transform tool attached to viewport");
    }

    private void OnTick(object sender, TickEventArgs e)
    {
        if (sender is not IViewportContext ctx || !ctx.Focused) return;
        if (ctx.Camera is null || ctx.Viewport is null || ctx.InputManager is null) return;

        var input    = ctx.InputManager;
        var state    = ctx.GetState<TransformToolState>();
        var vp       = ctx.Viewport;
        var viewProj = ctx.Camera.GetViewMatrix() * ctx.Camera.GetProjectionMatrix();
        var vpSize   = new Vector2(vp.Width, vp.Height);
        var mouse    = input.MouseLocation;

        // Undo / Redo
        if (input.IsKeyReleased(Key.LeftControl))
        {
            if (input.IsKeyPressed(Key.LeftShift) && input.IsKeyPressed(Key.Z))
            {
                _undoStack.Redo();
                _logger.Information("[TransformTool] Redo");
                return;
            }
            if (input.IsKeyPressed(Key.Z))
            {
                _undoStack.Undo();
                _logger.Information("[TransformTool] Undo");
                return;
            }
        }

        // Active session input
        if (state.Session != null)
        {
            var session = state.Session;

            if (input.WasKeyPressed(Key.X)) { session.SetConstraint(AxisConstraint.X); _logger.Debug("[TransformTool] Constraint → X"); }
            if (input.WasKeyPressed(Key.Y)) { session.SetConstraint(AxisConstraint.Y); _logger.Debug("[TransformTool] Constraint → Y"); }
            if (input.WasKeyPressed(Key.Z)) { session.SetConstraint(AxisConstraint.Z); _logger.Debug("[TransformTool] Constraint → Z"); }

            for (var k = Key.D0; k <= Key.D9; k++)
                if (input.WasKeyPressed(k)) session.AppendNumericInput((char)('0' + (k - Key.D0)));
            if (input.WasKeyPressed(Key.Minus))     session.AppendNumericInput('-');
            if (input.WasKeyPressed(Key.Period))    session.AppendNumericInput('.');
            if (input.WasKeyPressed(Key.Backspace)) session.AppendNumericInput('\b');

            if (input.WasKeyPressed(Key.Enter) || input.WasMouseButtonPressed(MouseButton.Left))
            {
                session.Confirm();
                _logger.Information("[TransformTool] Session confirmed — type={0}", session.Type);
                state.Session = null;
                return;
            }
            if (input.WasKeyPressed(Key.Escape) || input.WasMouseButtonPressed(MouseButton.Right))
            {
                session.Cancel();
                _logger.Information("[TransformTool] Session cancelled — type={0}", session.Type);
                state.Session = null;
                return;
            }

            var vpPos = new Vector2(ctx.Location.X, ctx.Location.Y);
            session.Update(input.MouseMovementDelta, viewProj, vpSize, mouse, vpPos);
            return;
        }

        // Start new session
        if (input.WasKeyPressed(Key.G) || input.WasKeyPressed(Key.T))
        {
            state.Session = new TransformSession(TransformType.Translate, AxisConstraint.Free, _system, _undoStack);
            _logger.Information("[TransformTool] Session started — Translate");
        }
        else if (input.WasKeyPressed(Key.S))
        {
            state.Session = new TransformSession(TransformType.Scale, AxisConstraint.Free, _system, _undoStack);
            _logger.Information("[TransformTool] Session started — Scale");
        }
        else if (input.WasKeyPressed(Key.R))
        {
            state.Session = new TransformSession(TransformType.Rotate, AxisConstraint.Free, _system, _undoStack);
            _logger.Information("[TransformTool] Session started — Rotate");
        }
    }
}
