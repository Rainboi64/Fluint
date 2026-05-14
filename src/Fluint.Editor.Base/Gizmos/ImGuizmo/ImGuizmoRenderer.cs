using System;
using Fluint.Layer.Mathematics;
using ImGuiNET;
using SNV2 = System.Numerics.Vector2;

namespace Fluint.Editor.Base.Gizmos.ImGuizmo;

/// <summary>
/// Draws translate/rotate/scale gizmo handles to an ImDrawListPtr.
/// Colors ported from ImGuizmo Style constructor defaults.
/// </summary>
public static class ImGuizmoRenderer
{
    // Colors from ImGuizmo Style defaults
    private static readonly Vector4 ColorX      = new(0.666f, 0.000f, 0.000f, 1.000f);
    private static readonly Vector4 ColorY      = new(0.000f, 0.666f, 0.000f, 1.000f);
    private static readonly Vector4 ColorZ      = new(0.000f, 0.000f, 0.666f, 1.000f);
    private static readonly Vector4 ColorPlaneX = new(0.666f, 0.000f, 0.000f, 0.380f);
    private static readonly Vector4 ColorPlaneY = new(0.000f, 0.666f, 0.000f, 0.380f);
    private static readonly Vector4 ColorPlaneZ = new(0.000f, 0.000f, 0.666f, 0.380f);
    private static readonly Vector4 ColorHover  = new(1.000f, 1.000f, 1.000f, 1.000f);
    private static readonly Vector4 ColorActive = new(1.000f, 0.850f, 0.000f, 1.000f);

    private const int CircleSegments = 64;

    // ── Translate ─────────────────────────────────────────────────────────

    public static void DrawTranslate(ImDrawListPtr dl, Vector3 origin, float screenFactor,
                                     GizmoHandle hovered, GizmoHandle active,
                                     Matrix viewProj, Vector2 vpPos, Vector2 vpSize)
    {
        (Vector3 axis, Vector4 color, GizmoHandle handle)[] axes = {
            (Vector3.UnitX, ColorX, GizmoHandle.TranslateX),
            (Vector3.UnitY, ColorY, GizmoHandle.TranslateY),
            (Vector3.UnitZ, ColorZ, GizmoHandle.TranslateZ),
        };
        foreach (var (axis, color, handle) in axes)
        {
            var col  = PickColor(color, handle, hovered, active);
            var from = ImGuizmoMath.WorldToScreen(origin,                       viewProj, vpPos, vpSize);
            var to   = ImGuizmoMath.WorldToScreen(origin + axis * screenFactor, viewProj, vpPos, vpSize);
            dl.AddLine(ToV2(from), ToV2(to), ImGuizmoMath.PackColor(col), 2f);
            DrawArrowHead(dl, from, to, col, 6f);
        }

        (Vector3 u, Vector3 v, Vector4 fill, GizmoHandle planeHandle)[] planes = {
            (Vector3.UnitX, Vector3.UnitY, ColorPlaneZ, GizmoHandle.TranslateXY),
            (Vector3.UnitX, Vector3.UnitZ, ColorPlaneY, GizmoHandle.TranslateXZ),
            (Vector3.UnitY, Vector3.UnitZ, ColorPlaneX, GizmoHandle.TranslateYZ),
        };
        foreach (var (u, v, fill, planeHandle) in planes)
        {
            var col = PickColor(fill, planeHandle, hovered, active);
            float lo = 0.5f * screenFactor;
            float hi = 0.8f * screenFactor;
            var p0 = ToV2(ImGuizmoMath.WorldToScreen(origin + u * lo + v * lo, viewProj, vpPos, vpSize));
            var p1 = ToV2(ImGuizmoMath.WorldToScreen(origin + u * hi + v * lo, viewProj, vpPos, vpSize));
            var p2 = ToV2(ImGuizmoMath.WorldToScreen(origin + u * hi + v * hi, viewProj, vpPos, vpSize));
            var p3 = ToV2(ImGuizmoMath.WorldToScreen(origin + u * lo + v * hi, viewProj, vpPos, vpSize));
            dl.AddQuadFilled(p0, p1, p2, p3, ImGuizmoMath.PackColor(col));
        }
    }

    // ── Rotate ────────────────────────────────────────────────────────────

    public static void DrawRotate(ImDrawListPtr dl, Vector3 origin, float screenFactor,
                                  GizmoHandle hovered, GizmoHandle active,
                                  Matrix viewProj, Vector2 vpPos, Vector2 vpSize)
    {
        (Vector3 axis, Vector3 tangent, Vector4 color, GizmoHandle handle)[] rings = {
            (Vector3.UnitX, Vector3.UnitY, ColorX, GizmoHandle.RotateX),
            (Vector3.UnitY, Vector3.UnitZ, ColorY, GizmoHandle.RotateY),
            (Vector3.UnitZ, Vector3.UnitX, ColorZ, GizmoHandle.RotateZ),
        };
        float ringRadius = screenFactor * 1.2f;
        foreach (var (axis, tangent, color, handle) in rings)
        {
            var col      = PickColor(color, handle, hovered, active);
            var bitangent = Vector3.Cross(axis, tangent);
            DrawCircle3D(dl, origin, tangent, bitangent, ringRadius, viewProj, vpPos, vpSize,
                         ImGuizmoMath.PackColor(col), 2f);
        }
        var screenC  = ToV2(ImGuizmoMath.WorldToScreen(origin, viewProj, vpPos, vpSize));
        float outerR = screenFactor * 1.4f * 60f;
        var outerCol = PickColor(new Vector4(0.8f, 0.8f, 0.8f, 0.6f), GizmoHandle.RotateScreen, hovered, active);
        dl.AddCircle(screenC, outerR, ImGuizmoMath.PackColor(outerCol), CircleSegments, 1.5f);
    }

    // ── Scale ─────────────────────────────────────────────────────────────

    public static void DrawScale(ImDrawListPtr dl, Vector3 origin, float screenFactor,
                                 GizmoHandle hovered, GizmoHandle active,
                                 Matrix viewProj, Vector2 vpPos, Vector2 vpSize)
    {
        (Vector3 axis, Vector4 color, GizmoHandle handle)[] axes = {
            (Vector3.UnitX, ColorX, GizmoHandle.ScaleX),
            (Vector3.UnitY, ColorY, GizmoHandle.ScaleY),
            (Vector3.UnitZ, ColorZ, GizmoHandle.ScaleZ),
        };
        foreach (var (axis, color, handle) in axes)
        {
            var col  = PickColor(color, handle, hovered, active);
            var from = ImGuizmoMath.WorldToScreen(origin,                       viewProj, vpPos, vpSize);
            var to   = ImGuizmoMath.WorldToScreen(origin + axis * screenFactor, viewProj, vpPos, vpSize);
            dl.AddLine(ToV2(from), ToV2(to), ImGuizmoMath.PackColor(col), 2f);
            DrawScaleCube(dl, to, 5f, ImGuizmoMath.PackColor(col));
        }
        var center    = ToV2(ImGuizmoMath.WorldToScreen(origin, viewProj, vpPos, vpSize));
        var centerCol = PickColor(new Vector4(0.9f, 0.9f, 0.9f, 1f), GizmoHandle.ScaleXYZ, hovered, active);
        dl.AddRectFilled(center - new SNV2(5, 5), center + new SNV2(5, 5), ImGuizmoMath.PackColor(centerCol));
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private static Vector4 PickColor(Vector4 def, GizmoHandle handle, GizmoHandle hovered, GizmoHandle active)
    {
        if (active  == handle) return ColorActive;
        if (hovered == handle) return ColorHover;
        return def;
    }

    private static void DrawArrowHead(ImDrawListPtr dl, Vector2 from, Vector2 to, Vector4 col, float size)
    {
        var  dir = to - from;
        float len = dir.Length();
        if (len < float.Epsilon) return;
        dir /= len;
        var perp = new Vector2(-dir.Y, dir.X) * size;
        var tip  = ToV2(to);
        var b1   = ToV2(to - dir * (size * 2) + perp);
        var b2   = ToV2(to - dir * (size * 2) - perp);
        dl.AddTriangleFilled(tip, b1, b2, ImGuizmoMath.PackColor(col));
    }

    private static void DrawCircle3D(ImDrawListPtr dl, Vector3 center,
                                     Vector3 tangent, Vector3 bitangent, float radius,
                                     Matrix viewProj, Vector2 vpPos, Vector2 vpSize,
                                     uint color, float thickness)
    {
        var prev = SNV2.Zero;
        for (int i = 0; i <= CircleSegments; i++)
        {
            float a  = i * MathF.PI * 2f / CircleSegments;
            var   wp = center + (tangent * MathF.Cos(a) + bitangent * MathF.Sin(a)) * radius;
            var   sp = ToV2(ImGuizmoMath.WorldToScreen(wp, viewProj, vpPos, vpSize));
            if (i > 0) dl.AddLine(prev, sp, color, thickness);
            prev = sp;
        }
    }

    private static void DrawScaleCube(ImDrawListPtr dl, Vector2 center, float half, uint color)
    {
        var c = ToV2(center);
        dl.AddRectFilled(c - new SNV2(half, half), c + new SNV2(half, half), color);
    }

    private static SNV2 ToV2(Vector2 v) => new(v.X, v.Y);
}
