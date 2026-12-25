//
// Cursor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Others;

/// <summary>
///     How the cursor of somebody else looks: an arrow whose tip is the place, and a tag with the name in their colour. It has the
///     same size at any distance. Small squares and dots belong to the person at the screen.
/// </summary>
internal static class Cursor
{
    private const float Height = 19, Padding = 6, Rounding = 3, Spark = 9;

    // What is kept free around the person's own pointer: the square they build with, and the size that is written under it.
    private static readonly (Vector2 From, Vector2 To) OwnPlace = (new(-45, -16), new(45, 46));

    /// <param name="own">The person's own pointer in this view, or null when it is elsewhere. The tag makes room for it.</param>
    /// <param name="tags">Where there are tags already. This one is added.</param>
    public static void Draw(IMapPainter painter, Vector3 place, Somebody who, float opacity, Vector2? own, List<(Vector2 From, Vector2 To)> tags)
    {
        var isInFront = painter.View.TryToScreen(place, out var at);
        var (color, dark) = (who.Color with { Opacity = opacity }, (CanvasColor)ThemeColor.Backdrop with { Opacity = opacity });
        if (!isInFront || at.X < 0 || at.Y < 0 || at.X > painter.Size.X || at.Y > painter.Size.Y)
        {
            Hint();
            return;
        }

        // The same arrow twice, the dark one a little larger, so that it can be seen on lines of any colour.
        Arrow(at - new Vector2(1.6f, 2.8f), 1.32f, dark);
        Arrow(at, 1, color);

        var note = who.Pointer!.Note;
        var mark = who.IsAgent ? Spark + 4 : 0;
        var name = Padding * 2 + mark + painter.WidthOf(who.Name);
        var size = new Vector2(name + (note.Length > 0 ? painter.WidthOf(note) + Padding : 0), Height);
        var corner = PlaceOfTag(size);
        tags.Add((corner, corner + size));

        // The note is what they say, and stands on a dark plate behind the coloured one with the name.
        if (note.Length > 0)
        {
            painter.Fill(corner, corner + size, dark, 0.92f, Rounding);
            painter.Text(corner + new Vector2(name, 3), note, (CanvasColor)ThemeColor.Text with { Opacity = opacity });
        }

        var ink = (CanvasColor)who.Ink with { Opacity = opacity };
        painter.Fill(corner, corner + new Vector2(name - (note.Length > 0 ? Padding / 2 : 0), Height), color, 1, Rounding);
        if (who.IsAgent)
        {
            Star(corner + new Vector2(Padding + Spark / 2, Height / 2), Spark / 2, ink);
        }

        painter.Text(corner + new Vector2(Padding + mark, 3), who.Name, ink);
        return;

        // Out of sight: only a small arrowhead at the border, on the way there. The camera stays where the person has put it.
        void Hint()
        {
            const float margin = 12, length = 9, half = 6;
            var (middle, room) = (painter.Size * 0.5f, painter.Size * 0.5f - new Vector2(margin, margin));
            var away = at - middle;
            // What is behind the camera is around the corner, never above or below the picture.
            away = isInFront ? away : new Vector2(away.X < 0 ? -1 : 1, 0);
            if (room.X <= 0 || room.Y <= 0 || !float.IsFinite(away.X) || !float.IsFinite(away.Y) || away.LengthSquared() == 0)
            {
                return;
            }

            var tip = middle + away * Math.Min(room.X / Math.Max(Math.Abs(away.X), 1e-6f), room.Y / Math.Max(Math.Abs(away.Y), 1e-6f));
            var ahead = Vector2.Normalize(away);
            var aside = new Vector2(-ahead.Y, ahead.X);
            Head(1.7f, dark);
            Head(0, color);

            void Head(float more, CanvasColor with)
            {
                var back = tip - ahead * (length + more);
                painter.Triangle(tip + ahead * more * 1.6f, back + aside * (half + more), back - aside * (half + more), with);
            }
        }

        // Beside the arrow, on the first side where it covers neither the person's own pointer nor another tag. Always inside of
        // the view: a name that is cut off is no use.
        Vector2 PlaceOfTag(Vector2 size)
        {
            Span<Vector2> sides = [new(11, 15), new(14, -Height - 20), new(-size.X - 8, -Height - 20), new(-size.X - 8, 15), new(14, 50), new(-size.X - 8, 50)];
            var first = Inside(at + sides[0]);
            foreach (var side in sides)
            {
                var from = Inside(at + side);
                if (!(own is { } pointer && Meets(from, from + size, pointer + OwnPlace.From, pointer + OwnPlace.To))
                    && !tags.Exists(tag => Meets(from, from + size, tag.From, tag.To)))
                {
                    return from;
                }
            }

            return first;
        }

        Vector2 Inside(Vector2 corner)
        {
            return Vector2.Max(Vector2.Min(corner, painter.Size - new Vector2(size.X + 4, Height + 4)), new Vector2(4, 4));
        }

        static bool Meets(Vector2 from, Vector2 to, Vector2 otherFrom, Vector2 otherTo)
        {
            return from.X < otherTo.X && otherFrom.X < to.X && from.Y < otherTo.Y && otherFrom.Y < to.Y;
        }

        // Its tip is the place. Two triangles, because it has a notch at the back, and a narrow one over the seam between them.
        void Arrow(Vector2 tip, float scale, CanvasColor with)
        {
            var (notch, left, right) = (tip + new Vector2(4.2f, 10.6f) * scale, tip + new Vector2(0, 15) * scale, tip + new Vector2(10.6f, 10.6f) * scale);
            painter.Triangle(tip, notch, left, with);
            painter.Triangle(tip, right, notch, with);
            painter.Triangle(tip, Vector2.Lerp(notch, right, 0.15f), Vector2.Lerp(notch, left, 0.15f), with);
        }

        // Says that it is an agent: a star with four points.
        void Star(Vector2 center, float radius, CanvasColor with)
        {
            var (x, y, waist) = (new Vector2(radius, 0), new Vector2(0, radius), radius * 0.3f);
            painter.Triangle(center - y, center + new Vector2(waist, 0), center - new Vector2(waist, 0), with);
            painter.Triangle(center + y, center - new Vector2(waist, 0), center + new Vector2(waist, 0), with);
            painter.Triangle(center - x, center - new Vector2(0, waist), center + new Vector2(0, waist), with);
            painter.Triangle(center + x, center + new Vector2(0, waist), center - new Vector2(0, waist), with);
        }
    }
}
