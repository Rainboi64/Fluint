//
// PixelPainter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Graphics.API;

namespace Fluint.Editor.Map.Speed;

/// <summary>Draws what the marks of the editor draw into the points of a picture. Lines and areas only: a film has no window that could write.</summary>
internal sealed class PixelPainter(MapView view, byte[] pixels) : IMapPainter
{
    private static readonly ThemeValues Theme = new();

    public MapView View => view;

    public Vector2 Size => view.Size;

    public Vector2? Pointer => null;

    public bool IsHeld => false;

    public Vector2 Position => Vector2.Zero;

    public Vector2 Scale => Vector2.One;

    public void Line(Vector3 from, Vector3 to, CanvasColor color, float width = 1.5f)
    {
        if (view.TryToScreen(from, out var a) && view.TryToScreen(to, out var b))
        {
            Line(a, b, color, width);
        }
    }

    public void Line(Vector2 from, Vector2 to, CanvasColor color, float width = 1.5f)
    {
        var way = to - from;
        var length = Math.Max(way.LengthSquared(), 1e-6f);
        Paint(Vector2.Min(from, to) - new Vector2(width), Vector2.Max(from, to) + new Vector2(width), color, at =>
        {
            var part = Math.Clamp(Vector2.Dot(at - from, way) / length, 0, 1);
            return width / 2 + 0.5f - Vector2.Distance(at, from + way * part);
        });
    }

    public void Triangle(Vector2 a, Vector2 b, Vector2 c, CanvasColor color)
    {
        Area([a, b, c], color);
    }

    public void Area(ReadOnlySpan<Vector2> corners, CanvasColor color)
    {
        var (all, least, most, turn) = (corners.ToArray(), corners[0], corners[0], 0f);
        for (var i = 0; i < all.Length; i++)
        {
            var (from, to) = (all[i], all[(i + 1) % all.Length]);
            (least, most, turn) = (Vector2.Min(least, from), Vector2.Max(most, from), turn + from.X * to.Y - from.Y * to.X);
        }

        Paint(least, most, color, at =>
        {
            var inside = float.MaxValue;
            for (var i = 0; i < all.Length; i++)
            {
                var (from, way) = (all[i], all[(i + 1) % all.Length] - all[i]);
                if (way.LengthSquared() > 1e-6f)
                {
                    inside = Math.Min(inside, (way.X * (at.Y - from.Y) - way.Y * (at.X - from.X)) / way.Length() * Math.Sign(turn));
                }
            }

            return inside + 0.5f;
        });
    }

    public void Rectangle(Vector2 from, Vector2 to, CanvasColor color, bool dashed = false)
    {
    }

    public void Handle(Vector2 center, CanvasColor color, bool isHot, bool round = false)
    {
    }

    public void Label(Vector2 center, string text, CanvasColor color)
    {
    }

    public void Fill(Vector2 from, Vector2 to, CanvasColor color, float opacity = 1, float rounding = 0)
    {
    }

    public void Text(Vector2 at, string text, CanvasColor color, float size = 13)
    {
    }

    public float WidthOf(string text, float size = 13)
    {
        return 0;
    }

    public void Image(TextureView picture, Vector2 from, Vector2 to)
    {
    }

    // How much of each point is covered, from 0 to 1.
    private void Paint(Vector2 least, Vector2 most, CanvasColor color, Func<Vector2, float> covers)
    {
        var (rgb, width, height) = (color.In(Theme), (int)view.Size.X, (int)view.Size.Y);
        for (var y = Math.Max(0, (int)least.Y - 1); y <= Math.Min(height - 1, (int)most.Y + 1); y++)
        {
            for (var x = Math.Max(0, (int)least.X - 1); x <= Math.Min(width - 1, (int)most.X + 1); x++)
            {
                var part = Math.Clamp(covers(new Vector2(x + 0.5f, y + 0.5f)), 0, 1) * color.Opacity;
                for (var i = 0; i < 3 && part > 0; i++)
                {
                    ref var point = ref pixels[(y * width + x) * 4 + i];
                    point = (byte)(point + ((int)((rgb >> (16 - 8 * i)) & 255) - point) * part);
                }
            }
        }
    }
}
