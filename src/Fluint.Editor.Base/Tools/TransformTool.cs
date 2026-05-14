using Fluint.Editor.Base.Transform;
using Fluint.Layer.DependencyInjection;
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

    public TransformTool(ModulePacket packet)
    {
        _system    = packet.GetSingleton<IGeometrySystem>();
        _undoStack = packet.GetSingleton<IUndoStack>();
    }

    public TransformSession CurrentSession(IViewportContext ctx)
        => ctx.GetState<TransformToolState>().Session;

    public void Begin(IViewportContext context)
    {
        context.AddState(new TransformToolState());
        context.OnTick += OnTick;
    }

    private void OnTick(object sender, TickEventArgs e)
    {
        if (sender is not IViewportContext ctx || !ctx.Focused) return;
        if (ctx.Camera == null || ctx.Viewport == null || ctx.InputManager == null) return;

        var input    = ctx.InputManager;
        var state    = ctx.GetState<TransformToolState>();
        var vp       = ctx.Viewport;
        var viewProj = ctx.Camera.GetViewMatrix() * ctx.Camera.GetProjectionMatrix();
        var vpSize   = new Vector2(vp.Width, vp.Height);
        var mouse    = input.MouseLocation;

        // Undo / Redo
        if (input.IsKeyPressed(Key.LeftControl))
        {
            if (input.IsKeyPressed(Key.LeftShift) && input.WasKeyPressed(Key.Z))
            { _undoStack.Redo(); return; }
            if (input.WasKeyPressed(Key.Z))
            { _undoStack.Undo(); return; }
        }

        // Active session input
        if (state.Session != null)
        {
            var session = state.Session;

            if (input.WasKeyPressed(Key.X)) session.SetConstraint(AxisConstraint.X);
            if (input.WasKeyPressed(Key.Y)) session.SetConstraint(AxisConstraint.Y);
            if (input.WasKeyPressed(Key.Z)) session.SetConstraint(AxisConstraint.Z);

            for (var k = Key.D0; k <= Key.D9; k++)
                if (input.WasKeyPressed(k)) session.AppendNumericInput((char)('0' + (k - Key.D0)));
            if (input.WasKeyPressed(Key.Minus))     session.AppendNumericInput('-');
            if (input.WasKeyPressed(Key.Period))    session.AppendNumericInput('.');
            if (input.WasKeyPressed(Key.Backspace)) session.AppendNumericInput('\b');

            if (input.WasKeyPressed(Key.Enter) || input.WasMouseButtonPressed(MouseButton.Left))
            {
                session.Confirm();
                state.Session = null;
                return;
            }
            if (input.WasKeyPressed(Key.Escape) || input.WasMouseButtonPressed(MouseButton.Right))
            {
                session.Cancel();
                state.Session = null;
                return;
            }

            session.Update(input.MouseMovementDelta, viewProj, vpSize, mouse);
            return;
        }

        // Start new session
        if (input.WasKeyPressed(Key.G) || input.WasKeyPressed(Key.T))
            state.Session = new TransformSession(TransformType.Translate, AxisConstraint.Free, _system, _undoStack);
        else if (input.WasKeyPressed(Key.S))
            state.Session = new TransformSession(TransformType.Scale, AxisConstraint.Free, _system, _undoStack);
        else if (input.WasKeyPressed(Key.R))
            state.Session = new TransformSession(TransformType.Rotate, AxisConstraint.Free, _system, _undoStack);
    }
}
