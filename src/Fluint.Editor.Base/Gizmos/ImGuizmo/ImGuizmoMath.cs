using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Gizmos.ImGuizmo;

/// <summary>
/// Pure static math helpers ported from ImGuizmo.cpp.
/// No ImGui, no engine state — all types are Fluint.Layer.Mathematics.
/// </summary>
public static class ImGuizmoMath
{
    private const float GizmoSizeClipSpace = 0.1f;

    /// <summary>
    /// Projects a world-space position to viewport pixel coordinates.
    /// Equivalent to ImGuizmo's internal WorldToPos.
    /// </summary>
    public static Vector2 WorldToScreen(Vector3 worldPos, Matrix viewProj,
                                        Vector2 viewportPos, Vector2 viewportSize)
    {
        var clip = Vector4.Transform(new Vector4(worldPos, 1f), viewProj);
        if (MathF.Abs(clip.W) < float.Epsilon) return viewportPos + viewportSize * 0.5f;
        var ndc = new Vector2(clip.X / clip.W, clip.Y / clip.W);
        return new Vector2(
            (ndc.X * 0.5f + 0.5f) * viewportSize.X + viewportPos.X,
            (1f - (ndc.Y * 0.5f + 0.5f)) * viewportSize.Y + viewportPos.Y
        );
    }

    /// <summary>
    /// Screen factor that scales world-unit gizmo elements to constant pixel size.
    /// Equivalent to ImGuizmo's ComputeContext / mScreenFactor (gizmoSizeClipSpace = 0.1).
    /// </summary>
    public static float ComputeScreenFactor(Vector3 worldOrigin, Matrix viewProj, Vector2 viewportSize,
                                            float gizmoSizeClipSpace = GizmoSizeClipSpace)
    {
        var p0 = Vector4.Transform(new Vector4(worldOrigin,                        1f), viewProj);
        var p1 = Vector4.Transform(new Vector4(worldOrigin + new Vector3(1, 0, 0), 1f), viewProj);
        if (MathF.Abs(p0.W) < float.Epsilon) return 1f;
        p0 /= p0.W; p1 /= p1.W;

        // Compute in pixel space so aspect ratio cancels out: 1 world unit along X and Y
        // both produce the same pixel footprint for a standard perspective projection.
        float clipLen = new Vector2(
            (p1.X - p0.X) * viewportSize.X * 0.5f,
            (p1.Y - p0.Y) * viewportSize.Y * 0.5f
        ).Length();

        float desiredPixels = gizmoSizeClipSpace * MathF.Min(viewportSize.X, viewportSize.Y) * 0.5f;
        return clipLen > float.Epsilon ? desiredPixels / clipLen : 1f;
    }

    /// <summary>
    /// Ray–plane intersection. Plane is (normal.xyz, d) — point P is on plane when dot(P,n)+d=0.
    /// Returns t ≥ 0 on hit, negative on miss/parallel.
    /// Equivalent to ImGuizmo's IntersectRayPlane.
    /// </summary>
    public static float IntersectRayPlane(Vector3 rayOrigin, Vector3 rayDir, Vector4 plane)
    {
        var  normal = new Vector3(plane.X, plane.Y, plane.Z);
        float denom = Vector3.Dot(rayDir, normal);
        if (MathF.Abs(denom) < 1e-6f) return -1f;
        float num = -(Vector3.Dot(rayOrigin, normal) + plane.W);
        return num / denom;
    }

    /// <summary>Builds a plane through <paramref name="point"/> with the given normal.</summary>
    public static Vector4 BuildPlane(Vector3 point, Vector3 normal)
    {
        var n = Vector3.Normalize(normal);
        return new Vector4(n.X, n.Y, n.Z, -Vector3.Dot(n, point));
    }

    /// <summary>
    /// Closest point on segment [a,b] to point p (2D screen space).
    /// Equivalent to ImGuizmo's PointOnSegment.
    /// </summary>
    public static Vector2 PointOnSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var   ab   = b - a;
        float len2 = Vector2.Dot(ab, ab);
        if (len2 < float.Epsilon) return a;
        float t = MathF.Max(0f, MathF.Min(1f, Vector2.Dot(p - a, ab) / len2));
        return a + ab * t;
    }

    /// <summary>Builds a ray from a viewport pixel position using the inverse view-projection.</summary>
    public static (Vector3 origin, Vector3 direction) BuildRay(
        Vector2 mousePos, Vector2 viewportPos, Vector2 viewportSize, Matrix viewProj)
    {
        float ndcX =  (mousePos.X - viewportPos.X) / viewportSize.X *  2f - 1f;
        float ndcY = -((mousePos.Y - viewportPos.Y) / viewportSize.Y * 2f - 1f);

        var invVP    = Matrix.Invert(viewProj);
        var nearClip = new Vector4(ndcX, ndcY, 0f, 1f);
        var farClip  = new Vector4(ndcX, ndcY, 1f, 1f);

        var nearW = Vector4.Transform(nearClip, invVP); nearW /= nearW.W;
        var farW  = Vector4.Transform(farClip,  invVP); farW  /= farW.W;

        var origin = new Vector3(nearW.X, nearW.Y, nearW.Z);
        var dir    = Vector3.Normalize(new Vector3(farW.X - nearW.X, farW.Y - nearW.Y, farW.Z - nearW.Z));
        return (origin, dir);
    }

    /// <summary>Packs a Vector4 (0–1 RGBA) into ImGui's ABGR uint color.</summary>
    public static uint PackColor(Vector4 c)
    {
        uint r = (uint)MathF.Round(MathF.Max(0, MathF.Min(1, c.X)) * 255f);
        uint g = (uint)MathF.Round(MathF.Max(0, MathF.Min(1, c.Y)) * 255f);
        uint b = (uint)MathF.Round(MathF.Max(0, MathF.Min(1, c.Z)) * 255f);
        uint a = (uint)MathF.Round(MathF.Max(0, MathF.Min(1, c.W)) * 255f);
        return (a << 24) | (b << 16) | (g << 8) | r;
    }

    /// <summary>Screen-space distance between two world points.</summary>
    public static float ScreenDistance(Vector3 a, Vector3 b, Matrix viewProj,
                                       Vector2 viewportPos, Vector2 viewportSize)
        => (WorldToScreen(a, viewProj, viewportPos, viewportSize) -
            WorldToScreen(b, viewProj, viewportPos, viewportSize)).Length();
}
