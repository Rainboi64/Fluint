//
// Dimensions.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Tools;

/// <summary>Writes the size of a box beside it.</summary>
internal static class Dimensions
{
    public static void Draw(IMapPainter painter, LevelBounds box, ThemeColor color)
    {
        var view = painter.View;
        var size = box.Size;
        if (view.IsFlat)
        {
            var (min, max) = BoxHandles.Rectangle(view, box);
            Label(new Vector2((min.X + max.X) * 0.5f, max.Y + 20), size[(int)view.Across]);
            Label(new Vector2(max.X + 36, (min.Y + max.Y) * 0.5f), size[(int)view.Along]);
            return;
        }

        // At the three edges that meet in the lowest corner on the viewer's side.
        var corner = new Vector3(view.Forward.X > 0 ? box.Min.X : box.Max.X, box.Min.Y, view.Forward.Z > 0 ? box.Min.Z : box.Max.Z);
        for (var axis = 0; axis < 3; axis++)
        {
            var middle = corner;
            middle[axis] = box.Center[axis];
            if (axis == 1)
            {
                // The upright edge at the right end, where it does not cross the picture of the box.
                var right = view.Right;
                middle.X = right.X > 0 ? box.Max.X : box.Min.X;
                middle.Z = right.Z > 0 ? box.Max.Z : box.Min.Z;
            }

            if (view.TryToScreen(middle, out var screen))
            {
                Label(screen + new Vector2(axis == 1 ? 30 : 0, axis == 1 ? 0 : 16), size[axis]);
            }
        }

        return;

        // A face that is picked has no height, and nobody needs to read that.
        void Label(Vector2 at, float length)
        {
            if (length > 0)
            {
                painter.Label(at, Snapping.Metres(length), color);
            }
        }
    }
}
