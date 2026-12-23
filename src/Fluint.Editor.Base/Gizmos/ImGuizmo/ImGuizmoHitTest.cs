using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Gizmos.ImGuizmo;

/// <summary>
/// Returns the GizmoHandle under the cursor.
/// Logic ported from the per-operation hit-test sections of ImGuizmo.cpp.
/// Priority order matches the original: translate axes → plane quads →
/// screen-translate → rotate rings → scale tips → outer ring → center cube.
/// </summary>
public static class ImGuizmoHitTest
{
    private const float AxisHitPx   = 12f;
    private const float RingHitPx   =  8f;
    private const float ScreenBoxPx = 10f;
    private const float PlaneMin    = 0.5f;
    private const float PlaneMax    = 0.8f;

    public static GizmoHandle Test(Vector2 mousePos, Vector3 gizmoOrigin, float screenFactor,
                                   Matrix viewProj, Vector2 viewportPos, Vector2 viewportSize,
                                   GizmoHandle activeOperation)
    {
        var (rayOrigin, rayDir) = ImGuizmoMath.BuildRay(mousePos, viewportPos, viewportSize, viewProj);
        var screenOrigin        = ImGuizmoMath.WorldToScreen(gizmoOrigin, viewProj, viewportPos, viewportSize);

        var axisHit = TestTranslateAxes(mousePos, gizmoOrigin, screenFactor, viewProj, viewportPos, viewportSize);
        if (axisHit != GizmoHandle.None) return axisHit;

        var planeHit = TestTranslatePlanes(rayOrigin, rayDir, gizmoOrigin, screenFactor, viewProj, viewportPos, viewportSize);
        if (planeHit != GizmoHandle.None) return planeHit;

        if ((mousePos - screenOrigin).Length() < ScreenBoxPx)
            return GizmoHandle.TranslateScreen;

        var rotHit = TestRotateRings(mousePos, rayOrigin, rayDir, gizmoOrigin, screenFactor, viewProj, viewportPos, viewportSize);
        if (rotHit != GizmoHandle.None) return rotHit;

        var scaleHit = TestScaleHandles(mousePos, gizmoOrigin, screenFactor, viewProj, viewportPos, viewportSize);
        if (scaleHit != GizmoHandle.None) return scaleHit;

        float dist       = (mousePos - screenOrigin).Length();
        float outerRadius = screenFactor * 1.4f * 60f;
        if (dist >= outerRadius - 4f && dist <= outerRadius + 4f)
            return GizmoHandle.RotateScreen;

        if ((mousePos - screenOrigin).Length() < ScreenBoxPx * 1.2f)
            return GizmoHandle.ScaleXYZ;

        return GizmoHandle.None;
    }

    private static GizmoHandle TestTranslateAxes(Vector2 mousePos, Vector3 origin, float sf,
                                                  Matrix vp, Vector2 vpPos, Vector2 vpSize)
    {
        (Vector3 axis, GizmoHandle handle)[] axes = [
            (Vector3.UnitX, GizmoHandle.TranslateX),
            (Vector3.UnitY, GizmoHandle.TranslateY),
            (Vector3.UnitZ, GizmoHandle.TranslateZ),
        ];
        foreach (var (axis, handle) in axes)
        {
            var start   = ImGuizmoMath.WorldToScreen(origin + axis * sf * 0.1f, vp, vpPos, vpSize);
            var end     = ImGuizmoMath.WorldToScreen(origin + axis * sf,        vp, vpPos, vpSize);
            var closest = ImGuizmoMath.PointOnSegment(mousePos, start, end);
            if ((closest - mousePos).Length() < AxisHitPx) return handle;
        }
        return GizmoHandle.None;
    }

    private static GizmoHandle TestTranslatePlanes(Vector3 rayO, Vector3 rayD, Vector3 origin, float sf,
                                                   Matrix vp, Vector2 vpPos, Vector2 vpSize)
    {
        (Vector3 u, Vector3 v2, Vector4 plane, GizmoHandle handle)[] quads = [
            (Vector3.UnitX, Vector3.UnitY, ImGuizmoMath.BuildPlane(origin, Vector3.UnitZ), GizmoHandle.TranslateXY),
            (Vector3.UnitX, Vector3.UnitZ, ImGuizmoMath.BuildPlane(origin, Vector3.UnitY), GizmoHandle.TranslateXZ),
            (Vector3.UnitY, Vector3.UnitZ, ImGuizmoMath.BuildPlane(origin, Vector3.UnitX), GizmoHandle.TranslateYZ),
        ];
        foreach (var (u, v2, plane, handle) in quads)
        {
            float t = ImGuizmoMath.IntersectRayPlane(rayO, rayD, plane);
            if (t < 0f) continue;
            var   hit  = rayO + rayD * t;
            var   diff = hit  - origin;
            float du   = Vector3.Dot(diff, u)  / sf;
            float dv   = Vector3.Dot(diff, v2) / sf;
            if (du >= PlaneMin && du <= PlaneMax && dv >= PlaneMin && dv <= PlaneMax) return handle;
        }
        return GizmoHandle.None;
    }

    private static GizmoHandle TestRotateRings(Vector2 mousePos, Vector3 rayO, Vector3 rayD,
                                               Vector3 origin, float sf, Matrix vp,
                                               Vector2 vpPos, Vector2 vpSize)
    {
        (Vector3 normal, GizmoHandle handle)[] rings = [
            (Vector3.UnitX, GizmoHandle.RotateX),
            (Vector3.UnitY, GizmoHandle.RotateY),
            (Vector3.UnitZ, GizmoHandle.RotateZ),
        ];
        float ringRadius = sf * 1.2f;
        foreach (var (normal, handle) in rings)
        {
            var   plane     = ImGuizmoMath.BuildPlane(origin, normal);
            float t         = ImGuizmoMath.IntersectRayPlane(rayO, rayD, plane);
            if (t < 0f) continue;
            var   hit       = rayO + rayD * t;
            var   localHit  = hit - origin;
            var   onRing    = localHit - normal * Vector3.Dot(localHit, normal);
            if (onRing.LengthSquared() < float.Epsilon) continue;
            var   ringPoint = origin + Vector3.Normalize(onRing) * ringRadius;
            var   screenRing = ImGuizmoMath.WorldToScreen(ringPoint, vp, vpPos, vpSize);
            if ((mousePos - screenRing).Length() < RingHitPx) return handle;
        }
        return GizmoHandle.None;
    }

    private static GizmoHandle TestScaleHandles(Vector2 mousePos, Vector3 origin, float sf,
                                                Matrix vp, Vector2 vpPos, Vector2 vpSize)
    {
        (Vector3 axis, GizmoHandle handle)[] axes = [
            (Vector3.UnitX, GizmoHandle.ScaleX),
            (Vector3.UnitY, GizmoHandle.ScaleY),
            (Vector3.UnitZ, GizmoHandle.ScaleZ),
        ];
        foreach (var (axis, handle) in axes)
        {
            var tipCenter = ImGuizmoMath.WorldToScreen(origin + axis * sf, vp, vpPos, vpSize);
            if ((mousePos - tipCenter).Length() < AxisHitPx) return handle;
        }
        return GizmoHandle.None;
    }
}
