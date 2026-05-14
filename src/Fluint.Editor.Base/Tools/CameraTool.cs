//
// CameraTool.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using System;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Gizmos;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Tools;

public class CameraTool : ITool
{
    private readonly ModulePacket _packet;
    private readonly IGizmoCameraCube _cameraCube;

    public CameraTool(ModulePacket packet)
    {
        _packet = packet;
        _cameraCube = _packet.CreateScoped<IGizmoCameraCube>();
        var gizmoProvider = _packet.GetSingleton<IGizmoProvider>();
    }

    public void Begin(IViewportContext context)
    {
        var state = new CameraToolState(_packet.CreateScoped<IMouseCapture>());
        state.MouseCapture.Begin(context.UIContext.Window);
        _cameraCube.Camera = context.Camera;

        context.AddState(state);
        context.OnTick += ViewportOnTick;
    }

    private void ViewportOnTick(object sender, TickEventArgs e)
    {
        if (sender is not IViewportContext context)
        {
            return;
        }

        if (!context.Focused)
        {
            return;
        }

        var state = context.GetState<CameraToolState>();

        // ── Gesture camera control (trackpad, always active when focused) ──
        var gesture = context.GestureManager.Snapshot;

        if (gesture.MagnificationDelta != 0f)
        {
            if (context.Camera.ProjectionMode == ProjectionMode.Orthogonal)
            {
                context.Camera.Zoom = Math.Clamp(
                    context.Camera.Zoom - gesture.MagnificationDelta * 0.5f,
                    0.01f, 100f);
            }
            else
            {
                context.Camera.Fov = Math.Clamp(
                    context.Camera.Fov - gesture.MagnificationDelta * 0.5f,
                    10f, 120f);
            }
        }

        if (gesture.PanDelta != Vector2.Zero)
        {
            context.Camera.Position +=
                context.Camera.Right * (-gesture.PanDelta.X * 0.01f) +
                context.Camera.Up   * ( gesture.PanDelta.Y * 0.01f);
        }

        if (gesture.RotationDelta != 0f)
        {
            context.Camera.Yaw += gesture.RotationDelta * (180f / MathF.PI) * 0.5f;
            context.Camera.UpdateVectors();
        }
        // ── End gesture block ─────────────────────────────────────────────

        state.MouseCapture.Update();
        const float camBoost = 0.1f;

        if (context.BindingsManager.Get("MOVE_CAMERA") != InputState.Repeat)
        {
            return;
        }

        context.Camera.Zoom -= context.InputManager.MouseScrollDelta.Y / 100f;

        if (context.InputManager.IsMouseButtonPressed(MouseButton.Button1))
        {
            state.MouseCapture.Capture();
            context.Camera.Pitch = state.MouseCapture.Y * camBoost;
            context.Camera.Yaw = state.MouseCapture.X * camBoost;
        }

        if (context.InputManager.WasKeyPressed(Key.K) && !context.InputManager.IsKeyPressed(Key.K))
        {
            context.Camera.ProjectionMode = context.Camera.ProjectionMode == ProjectionMode.Orthogonal
                ? ProjectionMode.Prespective
                : ProjectionMode.Orthogonal;
        }

        var boost = context.InputManager.IsKeyPressed(Key.LeftShift) ? 20f : 10f;
        var movementVec = Vector3.Zero;

        if (context.InputManager.IsKeyPressed(Key.W))
        {
            if (context.Camera.ProjectionMode == ProjectionMode.Orthogonal)
            {
                movementVec -= context.Camera.Up;
            }
            else
            {
                movementVec -= context.Camera.Front;
            }
        }

        if (context.InputManager.IsKeyPressed(Key.S))
        {
            if (context.Camera.ProjectionMode == ProjectionMode.Orthogonal)
            {
                movementVec += context.Camera.Up;
            }
            else
            {
                movementVec += context.Camera.Front;
            }
        }

        if (context.InputManager.IsKeyPressed(Key.A))
        {
            movementVec -= context.Camera.Right;
        }

        if (context.InputManager.IsKeyPressed(Key.D))
        {
            movementVec += context.Camera.Right;
        }

        context.Camera.Position += Vector3.Normalize(movementVec) * boost * (float)e.Time;
    }
}
