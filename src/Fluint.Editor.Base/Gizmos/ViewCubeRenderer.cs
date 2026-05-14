using System;
using Fluint.Layer.Graphics;
using Fluint.Layer.Mathematics;
using ImGuiNET;
using SNV2 = System.Numerics.Vector2;

namespace Fluint.Editor.Base.Gizmos;

/// <summary>
/// Draws a small orientation cube in the top-right viewport corner.
/// Clicking a face snaps the camera to that axis.
/// Inspired by ImGuizmo's ViewManipulate.
/// </summary>
public sealed class ViewCubeRenderer
{
    private const float CubeSize = 80f;
    private const float Padding  = 10f;

    private static readonly (Vector3 normal, string label, uint color)[] Faces = {
        ( Vector3.UnitX, "X+", 0xFF4444CC),
        (-Vector3.UnitX, "X-", 0xFF334499),
        ( Vector3.UnitY, "Y+", 0xFF44CC44),
        (-Vector3.UnitY, "Y-", 0xFF339933),
        ( Vector3.UnitZ, "Z+", 0xFFCC4444),
        (-Vector3.UnitZ, "Z-", 0xFF994433),
    };

    private readonly ICamera _camera;

    public ViewCubeRenderer(ICamera camera)
    {
        _camera = camera;
    }

    /// <summary>
    /// Call inside the viewport ImGui Begin/End block.
    /// mousePos: absolute screen mouse position (ImGui coordinates).
    /// mouseClicked: true on the frame LMB was pressed.
    /// vpPos, vpSize: viewport pixel position and dimensions.
    /// </summary>
    public void Tick(Vector2 mousePos, bool mouseClicked, Vector2 vpPos, Vector2 vpSize)
    {
        var dl = ImGui.GetWindowDrawList();

        var origin = new SNV2(
            vpPos.X + vpSize.X - CubeSize - Padding,
            vpPos.Y + Padding
        );

        var viewProj = _camera.GetViewMatrix() * _camera.GetProjectionMatrix();

        dl.AddRectFilled(origin, origin + new SNV2(CubeSize, CubeSize), 0x88000000, 4f);
        dl.AddRect(origin, origin + new SNV2(CubeSize, CubeSize), 0xFF888888, 4f);

        foreach (var (normal, label, color) in Faces)
        {
            var clip = Vector4.Transform(new Vector4(normal * 0.5f, 1f), viewProj);
            if (clip.W <= 0f || clip.Z / clip.W < 0f) continue;

            var ndc      = new Vector2(clip.X / clip.W, clip.Y / clip.W);
            var localPos = new SNV2(
                (ndc.X * 0.5f + 0.5f) * CubeSize,
                (1f - (ndc.Y * 0.5f + 0.5f)) * CubeSize
            );
            var screenPos = origin + localPos;
            float r       = CubeSize * 0.2f;

            dl.AddCircleFilled(screenPos, r, color);
            dl.AddText(screenPos - new SNV2(6, 6), 0xFFFFFFFF, label);

            if (mouseClicked)
            {
                var mp = new SNV2(mousePos.X, mousePos.Y);
                var d  = mp - screenPos;
                if (d.LengthSquared() < r * r)
                    SnapCameraToAxis(normal);
            }
        }
    }

    private void SnapCameraToAxis(Vector3 normal)
    {
        float dist = (_camera.Position - Vector3.Zero).Length();
        if (dist < 0.01f) dist = 5f;
        _camera.Position = normal * dist;
        _camera.Yaw   = MathF.Atan2(-normal.Z, -normal.X) * 180f / MathF.PI + 180f;
        _camera.Pitch = MathF.Asin(normal.Y) * 180f / MathF.PI * -1f;
        _camera.UpdateVectors();
    }
}
