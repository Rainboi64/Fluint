using System;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Tools;

/// <summary>
///     Camera navigation: the always-on layer beneath the active tool.
///     <para>
///         Trackpad gestures work at any time. Holding the MOVE_CAMERA binding (Space) starts fly navigation
///         as a modal operation: while it runs it sits above the active tool in the input chain and consumes
///         everything, so W/A/S/D and the left mouse button steer the camera and nothing else. That is why
///         Space+S flies backward instead of starting a Scale.
///     </para>
/// </summary>
public class CameraTool : ITool
{
    private const string MoveCameraBinding = "MOVE_CAMERA";

    private readonly ModulePacket _packet;
    private readonly ILogger      _logger;

    public CameraTool(ModulePacket packet)
    {
        _packet = packet;
        _logger = packet.GetSingleton<ILogger>();
    }

    public bool AlwaysOn => true;

    public void Activate(IViewportContext context)
    {
        var state = new CameraToolState(_packet.CreateScoped<IMouseCapture>());
        state.MouseCapture.Begin(context.UIContext.Window);
        state.Fly = new FlyOperation(this, state);
        context.AddState(state);

        _logger.Debug("[CameraTool] Activate — camera navigation attached to viewport");
    }

    public void Deactivate(IViewportContext context)
    {
        context.RemoveState<CameraToolState>();
    }

    public void Tick(IViewportContext ctx, InputFrame input)
    {
        var state = ctx.GetState<CameraToolState>();

        // While flying, FlyOperation.Tick has already run this frame, higher up the chain.
        if (ReferenceEquals(ctx.Tools.Modal, state.Fly)) return;

        state.MouseCapture.Update();
        ApplyGestures(ctx, input);

        if (input.IsBindingHeld(MoveCameraBinding) && ctx.Tools.TryBeginModal(state.Fly))
        {
            input.ConsumeKeyboard();
        }
    }

    // ── Gesture camera control (trackpad) ────────────────────────────────

    private void ApplyGestures(IViewportContext ctx, InputFrame input)
    {
        // Gestures are pointer input: they belong to the viewport under the cursor.
        if (!input.MouseAvailable) return;

        var gesture = ctx.GestureManager.Snapshot;

        if (gesture.MagnificationDelta != 0f)
        {
            if (ctx.Camera.ProjectionMode == ProjectionMode.Orthogonal)
            {
                ctx.Camera.Zoom = Math.Clamp(
                    ctx.Camera.Zoom - gesture.MagnificationDelta * 0.5f,
                    0.01f, 100f);
            }
            else
            {
                ctx.Camera.Fov = Math.Clamp(
                    ctx.Camera.Fov - gesture.MagnificationDelta * 0.5f,
                    10f, 120f);
            }
            _logger.Verbose("[CameraTool] Pinch-zoom — fov={0:F2} zoom={1:F2}", ctx.Camera.Fov, ctx.Camera.Zoom);
        }

        if (gesture.PanDelta != Vector2.Zero && input.Raw.IsKeyHeld(Key.LeftShift))
        {
            ctx.Camera.Position +=
                ctx.Camera.Right * (-gesture.PanDelta.X * 0.01f) +
                ctx.Camera.Up   * ( gesture.PanDelta.Y * 0.01f);
            _logger.Verbose("[CameraTool] Trackpad pan — pos={0}", ctx.Camera.Position);
        }

        if (gesture.RotationDelta != 0f)
        {
            ctx.Camera.Yaw += gesture.RotationDelta * (180f / MathF.PI) * 0.5f;
            ctx.Camera.UpdateVectors();
            _logger.Verbose("[CameraTool] Trackpad rotate — yaw={0:F2}", ctx.Camera.Yaw);
        }
    }

    // ── MOVE_CAMERA (Space held) ─────────────────────────────────────────

    /// <summary>Fly navigation. Runs from the frame after MOVE_CAMERA goes down until it comes up.</summary>
    private sealed class FlyOperation : IModalOperation
    {
        private readonly CameraToolState _state;
        private readonly CameraTool      _tool;

        public FlyOperation(CameraTool tool, CameraToolState state)
        {
            _tool  = tool;
            _state = state;
        }

        public bool Tick(IViewportContext ctx, InputFrame input)
        {
            _state.MouseCapture.Update();
            _tool.ApplyGestures(ctx, input);

            if (!input.IsBindingHeld(MoveCameraBinding))
            {
                _state.IsOrbiting = false;
                return false;
            }

            _tool.Fly(ctx, input, _state);
            return true;
        }

        public void Cancel(IViewportContext ctx)
        {
            _state.IsOrbiting = false;
        }
    }

    private void Fly(IViewportContext ctx, InputFrame input, CameraToolState state)
    {
        // The middle button belongs to the sketch tool; leave the camera alone while it is down.
        if (input.Raw.IsMouseButtonHeld(MouseButton.Middle)) return;

        ctx.Camera.Zoom -= input.ScrollDelta.Y / 100f;

        if (input.IsMouseButtonHeld(MouseButton.Left))
        {
            state.MouseCapture.Capture();

            if (!state.IsOrbiting)
            {
                state.OrbitTarget   = Vector3.Zero;
                state.OrbitDistance = MathF.Max(0.1f, Vector3.Distance(ctx.Camera.Position, state.OrbitTarget));
                state.LastCaptureX  = state.MouseCapture.X;
                state.LastCaptureY  = state.MouseCapture.Y;
                state.IsOrbiting    = true;
            }

            var dx = state.MouseCapture.X - state.LastCaptureX;
            var dy = state.MouseCapture.Y - state.LastCaptureY;
            state.LastCaptureX = state.MouseCapture.X;
            state.LastCaptureY = state.MouseCapture.Y;

            ctx.Camera.Yaw   += dx * 0.1f;
            ctx.Camera.Pitch -= dy * 0.1f;
            ctx.Camera.Position = state.OrbitTarget - ctx.Camera.Front * state.OrbitDistance;

            _logger.Debug("[CameraTool] Orbit — pitch={0:F2} yaw={1:F2} pos={2}",
                ctx.Camera.Pitch, ctx.Camera.Yaw, ctx.Camera.Position);
        }
        else
        {
            state.IsOrbiting = false;
        }

        // An edge: one press flips the projection once, however long K stays down.
        if (input.IsKeyJustPressed(Key.K))
        {
            var prev = ctx.Camera.ProjectionMode;
            ctx.Camera.ProjectionMode = prev == ProjectionMode.Orthogonal
                ? ProjectionMode.Prespective
                : ProjectionMode.Orthogonal;
            _logger.Information("[CameraTool] Projection toggled: {0} → {1}",
                prev, ctx.Camera.ProjectionMode);
        }

        // Levels: movement continues for as long as the keys are held.
        var boost = input.IsKeyHeld(Key.LeftShift) ? 20f : 10f;
        var move  = Vector3.Zero;

        if (input.IsKeyHeld(Key.W))
            move += ctx.Camera.ProjectionMode == ProjectionMode.Orthogonal ? ctx.Camera.Up    : ctx.Camera.Front;
        if (input.IsKeyHeld(Key.S))
            move -= ctx.Camera.ProjectionMode == ProjectionMode.Orthogonal ? ctx.Camera.Up    : ctx.Camera.Front;
        if (input.IsKeyHeld(Key.A))
            move -= ctx.Camera.Right;
        if (input.IsKeyHeld(Key.D))
            move += ctx.Camera.Right;

        if (move != Vector3.Zero)
        {
            ctx.Camera.Position += Vector3.Normalize(move) * boost * (float)input.Time;
            _logger.Verbose("[CameraTool] Fly — pos={0}", ctx.Camera.Position);
        }
    }
}
