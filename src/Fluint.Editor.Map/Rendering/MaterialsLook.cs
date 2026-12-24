//
// MaterialsLook.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels.Looks;

namespace Fluint.Editor.Map.Rendering;

/// <summary>What a level looks like. It is here and not with the other looks because a view shows it when its own look is missing or broken.</summary>
[ViewLook(ViewLooks.Materials, "Materials", 10, Description = "The images and colours of the materials, in the light.")]
public sealed class MaterialsLook : IViewLook
{
    public void Draw(IViewFrame frame)
    {
        frame.DrawFaces(new FacePass());
        frame.DrawGround();
        frame.DrawLines(new LinePass { Opacity = frame.IsInside ? 0.8f : 0.32f, Fading = frame.IsInside ? null : LineFading.Usual });
    }
}
