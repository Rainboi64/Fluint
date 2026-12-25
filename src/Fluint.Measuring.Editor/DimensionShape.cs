//
// DimensionShape.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Measuring.Editor;

/// <summary>A dimension as it is drawn in one view: thin lines with short slanted ticks, and the number in a gap of the line.</summary>
internal sealed class DimensionShape
{
    private const float TextSize = 12, Gap = 5, Tick = 3.6f, Outside = 13;

    // Shorter than this on the screen it says nothing, and only covers what is there.
    private const float Shortest = 9;

    // What the hand hits beside a line, in points.
    private const float Reach = 5;

    private readonly List<(Vector2 From, Vector2 To, float Width, bool IsMain)> _lines = [];
    private readonly List<Vector2> _lost = [];
    private Vector2 _textAt;
    private float _angle, _textWidth;
    private string? _text;

    private DimensionShape()
    {
    }

    /// <summary>How it looks in a view, or null when nothing of it is to be seen there.</summary>
    public static DimensionShape? Of(MapView view, DimensionReading reading, Func<string, float>? widthOf = null)
    {
        if (IsFromTheSide(view, reading))
        {
            return null;
        }

        var text = Texts.NumberOf(reading);
        var shape = new DimensionShape { _text = text, _textWidth = widthOf?.Invoke(text) ?? text.Length * 7 };
        var isSeen = reading.Kind switch
        {
            DimensionKind.Angle when !reading.IsLost => shape.Arc(view, reading),
            DimensionKind.Circle => shape.Round(view, reading),
            _ => shape.Straight(view, reading)
        };
        return isSeen ? shape : null;
    }

    // As in a drawing: a flat view shows what is drawn in its plane. From its thin side a dimension only lies over what it measures,
    // also when it leans a little because its line goes on at the depth of the one before.
    private static bool IsFromTheSide(MapView view, DimensionReading reading)
    {
        if (!view.IsFlat)
        {
            return false;
        }

        var normal = reading.Kind switch
        {
            DimensionKind.Circle => reading.Axis,
            DimensionKind.Angle when !reading.IsLost => Double3.Cross(reading.LineFrom - reading.Center, reading.LineTo - reading.Center),
            _ => Double3.Cross(reading.LineTo - reading.LineFrom, (reading.LineFrom + reading.LineTo) * 0.5 - reading.Middle)
        };
        return normal.Length > 1e-6 && Math.Abs(Vector3.Dot(normal.Normalized().ToVector3(), view.Forward)) < 0.5f;
    }

    private bool Straight(MapView view, DimensionReading reading)
    {
        var (from, to) = (reading.LineFrom.ToVector3(), reading.LineTo.ToVector3());
        if (Lines.InView(view, from, to, 40) is not var (start, end))
        {
            return false;
        }

        var isWhole = view.TryToScreen(from, out var a) & view.TryToScreen(to, out var b);
        var length = isWhole ? Vector2.Distance(a, b) : float.PositiveInfinity;
        if (length < Shortest)
        {
            return false;
        }

        var way = end - start;
        way.Normalize();
        var side = new Vector2(-way.Y, way.X);
        var outwards = side;
        if (view.TryToScreen(reading.From.ToVector3(), out var thing) && isWhole)
        {
            outwards = Vector2.Dot(a - thing, side) < 0 ? -side : side;
        }

        Extension(view, reading.From, reading.LineFrom);
        Extension(view, reading.To, reading.LineTo);
        // The number stands in the middle of what can be seen of the line.
        Number(start, end, way, outwards, length);
        if (view.TryToScreen(from, out a))
        {
            AddTick(a, way, side);
        }

        if (view.TryToScreen(to, out b))
        {
            AddTick(b, way, side);
        }

        Lose(view, reading);
        return true;
    }

    private void Number(Vector2 start, Vector2 end, Vector2 way, Vector2 outwards, float length)
    {
        var middle = (start + end) / 2;
        var half = _textWidth / 2 + 4;
        _angle = Upright(way);
        if (length > _textWidth + 24)
        {
            _textAt = middle;
            _lines.Add((start, middle - way * half, 1, true));
            _lines.Add((middle + way * half, end, 1, true));
            return;
        }

        _textAt = middle + outwards * Outside;
        _lines.Add((start, end, 1, true));
    }

    // From left to right, and what is about upright from the bottom to the top.
    private static float Upright(Vector2 way)
    {
        var angle = MathF.Atan2(way.Y, way.X);
        const float steepest = 75 * MathF.PI / 180;
        return angle > steepest ? angle - MathF.PI : angle <= steepest - MathF.PI ? angle + MathF.PI : angle;
    }

    private void Extension(MapView view, Double3 from, Double3 to)
    {
        if (!view.TryToScreen(from.ToVector3(), out var start) || !view.TryToScreen(to.ToVector3(), out var end) || Vector2.Distance(start, end) <= Gap)
        {
            return;
        }

        var way = end - start;
        way.Normalize();
        _lines.Add((start + way * Gap, end + way * Gap, 0.7f, false));
    }

    private void AddTick(Vector2 at, Vector2 way, Vector2 side)
    {
        var slanted = (way + side) * Tick;
        _lines.Add((at - slanted, at + slanted, 1.4f, false));
    }

    private bool Arc(MapView view, DimensionReading reading)
    {
        const int steps = 32;
        var (tip, one, two) = (reading.Center, (reading.LineFrom - reading.Center).Normalized(), (reading.LineTo - reading.Center).Normalized());
        var (radius, angle) = (reading.Radius, (reading.Value ?? 0) * Math.PI / 180);
        var across = (two - one * Double3.Dot(one, two)).Normalized();
        var points = new List<Vector2>(steps + 1);
        for (var i = 0; i <= steps; i++)
        {
            var turn = angle * i / steps;
            if (!view.TryToScreen((tip + (one * Math.Cos(turn) + across * Math.Sin(turn)) * radius).ToVector3(), out var point))
            {
                return false;
            }

            points.Add(point);
        }

        var length = 0f;
        for (var i = 0; i < steps; i++)
        {
            length += Vector2.Distance(points[i], points[i + 1]);
        }

        if (length < 2 || !view.TryToScreen(tip.ToVector3(), out var center))
        {
            return false;
        }

        var middle = points[steps / 2];
        var isInside = length > _textWidth + 24;
        var outwards = middle - center;
        outwards = outwards.Length() > 0.5f ? outwards / outwards.Length() : new Vector2(0, -1);
        _textAt = isInside ? middle : middle + outwards * (Outside + _textWidth / 4);
        var gap = _textWidth / 2 + 4;
        for (var i = 0; i < steps; i++)
        {
            if (!isInside || (Vector2.Distance(points[i], middle) > gap && Vector2.Distance(points[i + 1], middle) > gap))
            {
                _lines.Add((points[i], points[i + 1], 1, true));
            }
        }

        Extension(view, reading.From, reading.LineFrom);
        Extension(view, reading.To, reading.LineTo);
        End(points[0], points[1]);
        End(points[^1], points[^2]);
        return true;

        void End(Vector2 at, Vector2 next)
        {
            var way = next - at;
            if (way.Length() > 1e-3f)
            {
                way.Normalize();
                AddTick(at, way, new Vector2(-way.Y, way.X));
            }
        }
    }

    // Through the centre to the other side for a whole circle, and from the centre for a part of one. The number is beside its end.
    private bool Round(MapView view, DimensionReading reading)
    {
        var way = (reading.LineTo - reading.Center).Normalized();
        var begin = reading.IsRadius || reading.IsLost ? reading.Center : reading.Center - way * reading.Radius;
        // Pulled into the circle, the line still ends at it.
        var far = Math.Max(reading.Radius, (reading.LineTo - reading.Center).Length);
        if (!view.TryToScreen(begin.ToVector3(), out var from) || !view.TryToScreen((reading.Center + way * reading.Radius).ToVector3(), out var rim) ||
            !view.TryToScreen((reading.Center + way * far).ToVector3(), out var to) || Vector2.Distance(from, to) < Shortest)
        {
            return false;
        }

        var on = to - from;
        on.Normalize();
        var side = new Vector2(-on.Y, on.X);
        _lines.Add((from, to, 1, true));
        if (!reading.IsLost)
        {
            AddTick(rim, on, side);
            if (!reading.IsRadius)
            {
                AddTick(from, on, side);
            }
        }

        var right = on.X >= -0.05f ? 1 : -1;
        _lines.Add((to, to + new Vector2(right * (_textWidth + 8), 0), 1, true));
        _textAt = to + new Vector2(right * (_textWidth / 2 + 5), -8);
        Lose(view, reading);
        return true;
    }

    private void Lose(MapView view, DimensionReading reading)
    {
        if (reading.IsFromLost && view.TryToScreen(reading.From.ToVector3(), out var from))
        {
            _lost.Add(from);
        }

        if (reading is { IsToLost: true, Kind: not DimensionKind.Circle } && view.TryToScreen(reading.To.ToVector3(), out var to))
        {
            _lost.Add(to);
        }
    }

    public bool IsAt(Vector2 point)
    {
        if (_text != null && Math.Abs(Along(point)) <= _textWidth / 2 + 3 && Math.Abs(Beside(point)) <= TextSize / 2 + 3)
        {
            return true;
        }

        foreach (var (from, to, _, isMain) in _lines)
        {
            if (isMain && Lines.DistanceTo(point, from, to) <= Reach)
            {
                return true;
            }
        }

        return false;
    }

    private float Along(Vector2 point)
    {
        return Vector2.Dot(point - _textAt, new Vector2(MathF.Cos(_angle), MathF.Sin(_angle)));
    }

    private float Beside(Vector2 point)
    {
        return Vector2.Dot(point - _textAt, new Vector2(-MathF.Sin(_angle), MathF.Cos(_angle)));
    }

    /// <param name="canvas">Where to.</param>
    /// <param name="isStrong">Selected, being made or under the mouse.</param>
    public void Draw(ICanvas canvas, bool isStrong)
    {
        var isLost = _text == "?";
        CanvasColor color = isLost ? ThemeColor.Problem : isStrong ? ThemeColor.Accent : ThemeColor.Muted;
        foreach (var (from, to, width, isMain) in _lines)
        {
            if (isLost && isMain)
            {
                Lines.Dashed(canvas, from, to, color, width, 4, 3);
            }
            else
            {
                canvas.Line(from, to, color, isStrong && isMain ? width + 0.4f : width);
            }
        }

        foreach (var at in _lost)
        {
            canvas.Fill(at - new Vector2(3.5f, 3.5f), at + new Vector2(3.5f, 3.5f), ThemeColor.Problem, 1, 3.5f);
        }

        canvas.TurnedText(_textAt, _text!, isLost || isStrong ? color : ThemeColor.Text, _angle, TextSize);
    }

    public static float WidthOf(ICanvas canvas, string text)
    {
        return canvas.WidthOf(text, TextSize);
    }
}
