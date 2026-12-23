using Fluint.Editor.Base.Transform;
using Fluint.Editor.Base.Viewport;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Transform;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Tools;

/// <summary>
///     Starts a grab / scale / rotate session from the keyboard (G or T, S, R). Always on: the shortcuts work
///     whichever tool is active.
///     <para>
///         The session itself is a modal operation (<see cref="TransformOperation" />). This tool only starts
///         it; from the next frame on, the tool manager routes all input to the session until it is confirmed
///         or cancelled.
///     </para>
/// </summary>
public class TransformTool : ITool
{
    private readonly IGeometrySystem _system;
    private readonly IUndoStack      _undoStack;
    private readonly ILogger         _logger;

    public TransformTool(ModulePacket packet)
    {
        _system    = packet.GetSingleton<IGeometrySystem>();
        _undoStack = packet.GetSingleton<IUndoStack>();
        _logger    = packet.GetSingleton<ILogger>();
    }

    public bool AlwaysOn => true;

    /// <summary>The viewport's running transform session, or <c>null</c>.</summary>
    public static TransformSession CurrentSession(IViewportContext ctx)
        => (ctx.Tools.Modal as TransformOperation)?.Session;

    public void Activate(IViewportContext context)
    {
        _logger.Debug("[TransformTool] Activate — transform shortcuts attached to viewport");
    }

    public void Deactivate(IViewportContext context)
    {
    }

    public void Tick(IViewportContext ctx, InputFrame input)
    {
        if (ctx.Tools.Modal is not null) return;

        // Shortcuts are edges with exact modifiers: one press starts one session, and Ctrl+S (save) is not S.
        TransformType type;
        if (input.IsShortcutJustPressed(Key.G) || input.IsShortcutJustPressed(Key.T)) type = TransformType.Translate;
        else if (input.IsShortcutJustPressed(Key.S))                                  type = TransformType.Scale;
        else if (input.IsShortcutJustPressed(Key.R))                                  type = TransformType.Rotate;
        else return;

        var session = new TransformSession(type, AxisConstraint.Free, _system, _undoStack);
        if (session.TargetCount == 0)
        {
            _logger.Debug("[TransformTool] Nothing selected — {0} not started", type);
            return;
        }

        if (ctx.Tools.TryBeginModal(new TransformOperation(session, _logger)))
        {
            input.ConsumeKeyboard();
            _logger.Information("[TransformTool] Session started — {0}", type);
        }
    }

    /// <summary>
    ///     A keyboard-started transform session, run as a modal operation: mouse movement transforms the
    ///     selection; X/Y/Z constrain to an axis; digits type an exact amount; Enter or a left click confirms;
    ///     Escape or a right click cancels.
    /// </summary>
    public sealed class TransformOperation : IModalOperation
    {
        private readonly ILogger _logger;

        public TransformOperation(TransformSession session, ILogger logger)
        {
            Session = session;
            _logger = logger;
        }

        public TransformSession Session
        {
            get;
        }

        public bool Tick(IViewportContext ctx, InputFrame input)
        {
            // Edges throughout: a key held for half a second must type one digit, not thirty.
            if (input.IsShortcutJustPressed(Key.X)) { Session.SetConstraint(AxisConstraint.X); _logger.Debug("[TransformTool] Constraint → X"); }
            if (input.IsShortcutJustPressed(Key.Y)) { Session.SetConstraint(AxisConstraint.Y); _logger.Debug("[TransformTool] Constraint → Y"); }
            if (input.IsShortcutJustPressed(Key.Z)) { Session.SetConstraint(AxisConstraint.Z); _logger.Debug("[TransformTool] Constraint → Z"); }

            for (var k = Key.D0; k <= Key.D9; k++)
                if (input.IsShortcutJustPressed(k)) Session.AppendNumericInput((char)('0' + (k - Key.D0)));
            if (input.IsShortcutJustPressed(Key.Minus))     Session.AppendNumericInput('-');
            if (input.IsShortcutJustPressed(Key.Period))    Session.AppendNumericInput('.');
            if (input.IsShortcutJustPressed(Key.Backspace)) Session.AppendNumericInput('\b');

            if (input.IsShortcutJustPressed(Key.Enter) || input.IsMouseButtonJustPressed(MouseButton.Left))
            {
                Session.Confirm();
                _logger.Information("[TransformTool] Session confirmed — type={0}", Session.Type);
                return false;
            }
            if (input.IsShortcutJustPressed(Key.Escape) || input.IsMouseButtonJustPressed(MouseButton.Right))
            {
                Session.Cancel();
                _logger.Information("[TransformTool] Session cancelled — type={0}", Session.Type);
                return false;
            }

            var vpPos = new Vector2(ctx.Location.X, ctx.Location.Y);
            Session.Update(input.Raw.MouseMovementDelta, ViewportPicking.ViewProjectionOf(ctx),
                ViewportPicking.SizeOf(ctx), input.Raw.MouseLocation, vpPos);
            return true;
        }

        public void Cancel(IViewportContext ctx)
        {
            Session.Cancel();
            _logger.Information("[TransformTool] Session cancelled — type={0}", Session.Type);
        }
    }
}
