//
// CatchMark.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Catching;

/// <summary>The small mark on what the mouse has caught, and the word beside it.</summary>
internal static class CatchMark
{
    private const float TextSize = 12;

    // From an endless line only a part around the place is drawn, in points.
    private const float Most = 4000;

    public static void Draw(IMapPainter painter, MapCatch caught, bool hasWord, ILocalizationManager? texts)
    {
        var view = painter.View;
        if (!view.TryToScreen(caught.At, out var at))
        {
            return;
        }

        if (caught.Line is var (from, to) && caught.Kind is not CatchKind.Corner and not CatchKind.Crossing && view.ClipToFront(ref from, ref to)
            && view.TryToScreen(from, out var a) && view.TryToScreen(to, out var b))
        {
            if (caught.Kind is CatchKind.Edge or CatchKind.Middle)
            {
                painter.Line(a, b, ThemeColor.Accent, 1.5f);
            }
            else
            {
                Dots(painter, at, a);
                Dots(painter, at, b);
            }
        }

        const float half = 4;
        var (x, y) = (new Vector2(half, 0), new Vector2(0, half));
        switch (caught.Kind)
        {
            case CatchKind.Corner:
                painter.Fill(at - x - y, at + x + y, ThemeColor.Accent, 1, 1);
                break;
            case CatchKind.Middle:
                painter.Triangle(at - y * 1.3f, at + x * 1.2f + y * 0.8f, at - x * 1.2f + y * 0.8f, ThemeColor.Accent);
                break;
            case CatchKind.Center:
                painter.Handle(at, ThemeColor.Accent, false, true);
                break;
            case CatchKind.Crossing:
                painter.Line(at - x - y, at + x + y, ThemeColor.Accent, 2);
                painter.Line(at - x + y, at + x - y, ThemeColor.Accent, 2);
                break;
            default:
                painter.Fill(at - (x + y) * 0.6f, at + (x + y) * 0.6f, ThemeColor.Accent, 1, half);
                break;
        }

        if (hasWord)
        {
            var word = caught.Word ?? WordOf(caught.Kind, texts);
            var place = at + new Vector2(12, -22);
            place.X = place.X + painter.WidthOf(word, TextSize) > view.Size.X - 4 ? at.X - 12 - painter.WidthOf(word, TextSize) : place.X;
            place.Y = place.Y < 4 ? at.Y + 8 : place.Y;
            painter.Text(place, word, ThemeColor.Accent, TextSize);
        }
    }

    public static string WordOf(CatchKind kind, ILocalizationManager? texts)
    {
        return kind switch
        {
            CatchKind.Corner => texts.Text("catch.corner", "Corner"),
            CatchKind.Middle => texts.Text("catch.middle", "Middle"),
            CatchKind.Center => texts.Text("catch.center", "Centre"),
            CatchKind.Crossing => texts.Text("catch.crossing", "Crossing"),
            CatchKind.Edge => texts.Text("catch.edge", "On the edge"),
            CatchKind.Along => texts.Text("catch.along", "Along the edge"),
            CatchKind.Square => texts.Text("catch.square", "Square to the edge"),
            _ => texts.Text("catch.guide", "Guide")
        };
    }

    private static void Dots(IMapPainter painter, Vector2 from, Vector2 to)
    {
        const float dot = 2, gap = 4;
        var length = Vector2.Distance(from, to);
        if (length < 1)
        {
            return;
        }

        var way = (to - from) / length;
        // Not past the border of the view: that could be thousands.
        length = System.Math.Min(length, System.Math.Min(Most, painter.View.Size.X + painter.View.Size.Y));
        for (var at = 0f; at < length; at += dot + gap)
        {
            painter.Line(from + way * at, from + way * System.Math.Min(at + dot, length), ThemeColor.Accent, 1.5f);
        }
    }
}
