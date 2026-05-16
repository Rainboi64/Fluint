using System;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Tools;

public class CameraTool : ITool
{
    private readonly ModulePacket _packet;
    private readonly ILogger      _logger;

    public CameraTool(ModulePacket packet)
    {
        _packet = packet;
        _logger = packet.GetSingleton<ILogger>();
    }

    public void Begin(IViewportContext context)
    {
        var state = new CameraToolState(_packet.CreateScoped<IMouseCapture>());
        state.MouseCapture.Begin(context.UIContext.Window);
        context.AddState(state);
        context.OnTick += OnTick;

        _logger.Debug("[CameraTool] Begin — camera tool attached to viewport");
    }

    private void OnTick(object sender, TickEventArgs e)
    {
        if (sender is not IViewportContext ctx || !ctx.Focused) return;
        if (ctx.Camera is null || ctx.Viewport is null || ctx.InputManager is null) return;

        var state = ctx.GetState<CameraToolState>();

        // ── Gesture camera control (trackpad) ────────────────────────────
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

        if (gesture.PanDelta != Vector2.Zero && ctx.InputManager.IsKeyPressed(Key.LeftShift))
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

        // ── MOVE_CAMERA (Space held) ──────────────────────────────────────
        state.MouseCapture.Update();

        if (ctx.BindingsManager.Get("MOVE_CAMERA") != InputState.Repeat || ctx.InputManager.IsMouseButtonPressed(MouseButton.Middle))
            return;

        ctx.Camera.Zoom -= ctx.InputManager.MouseScrollDelta.Y / 100f;

        if (ctx.InputManager.IsMouseButtonPressed(MouseButton.Button1))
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

        if (ctx.InputManager.WasKeyPressed(Key.K))
        {
            var prev = ctx.Camera.ProjectionMode;
            ctx.Camera.ProjectionMode = prev == ProjectionMode.Orthogonal
                ? ProjectionMode.Prespective
                : ProjectionMode.Orthogonal;
            _logger.Information("[CameraTool] Projection toggled: {0} → {1}",
                prev, ctx.Camera.ProjectionMode);
        }

        var boost = ctx.InputManager.IsKeyPressed(Key.LeftShift) ? 20f : 10f;
        var move  = Vector3.Zero;

        if (ctx.InputManager.IsKeyPressed(Key.W))
            move += ctx.Camera.ProjectionMode == ProjectionMode.Orthogonal ? ctx.Camera.Up    : ctx.Camera.Front;
        if (ctx.InputManager.IsKeyPressed(Key.S))
            move -= ctx.Camera.ProjectionMode == ProjectionMode.Orthogonal ? ctx.Camera.Up    : ctx.Camera.Front;
        if (ctx.InputManager.IsKeyPressed(Key.A))
            move -= ctx.Camera.Right;
        if (ctx.InputManager.IsKeyPressed(Key.D))
            move += ctx.Camera.Right;

        if (move != Vector3.Zero)
        {
            ctx.Camera.Position += Vector3.Normalize(move) * boost * (float)e.Time;
            _logger.Verbose("[CameraTool] Fly — pos={0}", ctx.Camera.Position);
        }
    }
}
