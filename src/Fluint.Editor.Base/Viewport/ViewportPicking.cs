//
// ViewportPicking.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using Fluint.Editor.Base.Gizmos.ImGuizmo;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Viewport;

/// <summary>
///     The one place that converts between the pixels of a viewport and the 3D world, so every tool agrees on
///     where a click lands.
///     <para>
///         Everything here works in viewport-local pixels: (0, 0) is the top-left corner of the viewport's
///         picture and Y grows downward. That is <see cref="Layer.Editor.Tools.InputFrame.Pointer" />. The raw
///         mouse position is relative to the window instead, so it is off by wherever the panel sits.
///     </para>
/// </summary>
public static class ViewportPicking
{
    /// <summary>The world-space ray that starts under <paramref name="pointer" /> and goes into the scene.</summary>
    public static Ray RayThrough(IViewportContext context, Vector2 pointer)
    {
        return RayThrough(pointer, SizeOf(context), ViewProjectionOf(context));
    }

    public static Ray RayThrough(Vector2 pointer, Vector2 viewportSize, Matrix viewProjection)
    {
        var (origin, direction) = ImGuizmoMath.BuildRay(pointer, Vector2.Zero, viewportSize, viewProjection);
        return new Ray(origin, direction);
    }

    /// <summary>Where a world-space point appears in the viewport, in viewport-local pixels.</summary>
    public static Vector2 WorldToPointer(IViewportContext context, Vector3 world)
    {
        return WorldToPointer(world, SizeOf(context), ViewProjectionOf(context));
    }

    public static Vector2 WorldToPointer(Vector3 world, Vector2 viewportSize, Matrix viewProjection)
    {
        return ImGuizmoMath.WorldToScreen(world, viewProjection, Vector2.Zero, viewportSize);
    }

    public static Vector2 SizeOf(IViewportContext context)
    {
        return new Vector2(context.Viewport.Width, context.Viewport.Height);
    }

    public static Matrix ViewProjectionOf(IViewportContext context)
    {
        return context.Camera.GetViewMatrix() * context.Camera.GetProjectionMatrix();
    }
}
