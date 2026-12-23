using System;
using Fluint.Layer.Graphics;
using Fluint.Layer.Mathematics;
using ImGuiNET;
using SNV2 = System.Numerics.Vector2;

namespace Fluint.Editor.Base.Gizmos;

/// <summary>
/// Draws a fixed-size orientation cube in the top-right viewport corner.
/// Uses a rotation-only VP so the widget never scales with world distance.
/// </summary>
public sealed class ViewCubeRenderer
{
    private const float CubeSize = 80f;
    private const float Padding  = 10f;

    // Half-extent used in the fixed orthographic projection
    private const float OrthoHalf = 1.4f;

    private static readonly (Vector3 normal, string label, uint color)[] Faces = [
        ( Vector3.UnitX, "X+", 0xFF4444CC),
        (-Vector3.UnitX, "X-", 0xFF334499),
        ( Vector3.UnitY, "Y+", 0xFF44CC44),
        (-Vector3.UnitY, "Y-", 0xFF339933),
        ( Vector3.UnitZ, "Z+", 0xFFCC4444),
        (-Vector3.UnitZ, "Z-", 0xFF994433),
    ];

    private readonly ICamera _camera;

    public ViewCubeRenderer(ICamera camera)
    {
        _camera = camera;
    }

    public void Tick(Vector2 mousePos, bool mouseClicked, Vector2 vpPos, Vector2 vpSize)
    {
        var dl = ImGui.GetWindowDrawList();

        var origin = new SNV2(
            vpPos.X + vpSize.X - CubeSize - Padding,
            vpPos.Y + Padding
        );

        // Rotation-only view (strip translation row so widget ignores camera distance)
        var view = _camera.GetViewMatrix();
        view.M41 = 0f; view.M42 = 0f; view.M43 = 0f;

        // Fixed orthographic projection — always maps the same world-unit range to CubeSize
        var ortho    = Matrix.OrthoOffCenterRH(-OrthoHalf, OrthoHalf, -OrthoHalf, OrthoHalf, -10f, 10f);
        var widgetVP = view * ortho;

        dl.AddRectFilled(origin, origin + new SNV2(CubeSize, CubeSize), 0x88000000, 4f);
        dl.AddRect      (origin, origin + new SNV2(CubeSize, CubeSize), 0xFF888888, 4f);

        foreach (var (normal, label, color) in Faces)
        {
            // Back-face cull: transform normal through rotation-only view.
            // In RH view space the camera looks at -Z, so Z > 0 means facing camera.
            // viewNormal.Z = dot(normal, -Front) using v*M convention.
            var viewNormal = Vector4.Transform(new Vector4(normal, 0f), view);
            if (viewNormal.Z < 0f) continue;

            var clip = Vector4.Transform(new Vector4(normal, 1f), widgetVP);
            if (MathF.Abs(clip.W) < float.Epsilon) continue;

            var ndc      = new Vector2(clip.X / clip.W, clip.Y / clip.W);
            var localPos = new SNV2(
                (ndc.X *  0.5f + 0.5f) * CubeSize,
                (1f - (ndc.Y * 0.5f + 0.5f)) * CubeSize
            );
            var screenPos = origin + localPos;
            float r       = CubeSize * 0.18f;

            dl.AddCircleFilled(screenPos, r, color);
            dl.AddText(screenPos - new SNV2(6, 6), 0xFFFFFFFF, label);

            if (mouseClicked)
            {
                var mp = new SNV2(mousePos.X, mousePos.Y);
                if ((mp - screenPos).LengthSquared() < r * r)
                    SnapCameraToAxis(normal);
            }
        }
    }

    private void SnapCameraToAxis(Vector3 normal)
    {
        float dist = (_camera.Position - Vector3.Zero).Length();
        if (dist < 0.01f) dist = 5f;
        _camera.Position = normal * dist;
        _camera.Yaw      = MathF.Atan2(-normal.Z, -normal.X) * 180f / MathF.PI + 180f;
        _camera.Pitch    = MathF.Asin(normal.Y) * 180f / MathF.PI * -1f;
        _camera.UpdateVectors();
    }
}
