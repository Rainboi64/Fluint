//
// SpringMarks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>A spring as it is drawn.</summary>
/// <param name="End">Where it is held by what the part moves on, at rest. The other end is at the joint.</param>
/// <param name="Relaxed">Where the joint is when it does not pull: radians for a hinge, metres for a slider.</param>
internal readonly record struct SpringMark(Double3 End, double Relaxed);

/// <summary>
///     Where the springs of sliders end. A spring in a level is only a force, so its end is what one would build: the nearest thing along the axis that the part
///     moves on.
/// </summary>
internal sealed class SpringEnds(LevelDocument document)
{
    // What is farther away than so many times the size of the part has nothing to do with it.
    private const double Farthest = 10;
    private const double Nearly = 1e-3;

    private List<LevelBounds>? _still;

    public Double3 Of(Joint joint, Double3 at, Double3 axis, double relaxed)
    {
        var size = document.Registry.TryGetEntity(joint.Part, out var part) && document.BoundsOf(part) is { } own ? Math.Max(own.Size.X, Math.Max(own.Size.Y, own.Size.Z)) : 1;
        var things = joint.On.IsNone ? _still ??= Still() : document.Registry.TryGetEntity(joint.On, out var on) ? BoxesOf(on) : [];
        var (beside, around) = ((double?)null, (double?)null);
        foreach (var box in things)
        {
            if (Along(box, at, axis) is not { } reach)
            {
                continue;
            }

            if (reach.Least > Nearly || reach.Most < -Nearly)
            {
                var near = reach.Least > 0 ? reach.Least : reach.Most;
                beside = Math.Abs(near) < Math.Abs(beside ?? size * Farthest) ? near : beside;
                continue;
            }

            // The part is in it, like a piston. A spring that pushes stands behind the part.
            var end = relaxed > 0 || (relaxed == 0 && -reach.Least > reach.Most) ? reach.Least : reach.Most;
            around = Math.Abs(end) > Nearly && Math.Abs(end) < Math.Abs(around ?? size * Farthest) ? end : around;
        }

        // With nothing there, one that pushes stands behind the part and all others hang from above.
        return at + axis * (beside ?? around ?? size * (relaxed != 0 ? -Math.Sign(relaxed) : axis.Y < -Nearly ? -1 : 1));
    }

    private List<LevelBounds> Still()
    {
        var moving = new HashSet<Entity>();
        foreach (var row in document.Registry.View<Joint>())
        {
            if (row.Item1.Carries && document.Registry.TryGetEntity(row.Item1.Part, out var part))
            {
                moving.Add(part);
                moving.UnionWith(document.AllMembersOf(part));
            }
        }

        return Boxes(document.Objects().Where(entity => !moving.Contains(entity)));
    }

    private List<LevelBounds> BoxesOf(Entity entity)
    {
        return Boxes(document.KindOf(entity) == LevelObjectKind.Group ? document.AllMembersOf(entity) : [entity]);
    }

    // Of a group each member by itself, because between them there may be nothing.
    private List<LevelBounds> Boxes(IEnumerable<Entity> entities)
    {
        return [.. entities.Where(entity => document.KindOf(entity) is not (LevelObjectKind.Group or LevelObjectKind.Joint) && !document.IsHelper(entity)).Select(document.BoundsOf).OfType<LevelBounds>()];
    }

    // From where to where a line is in a box, counted from its point.
    private static (double Least, double Most)? Along(LevelBounds box, Double3 at, Double3 axis)
    {
        var (least, most) = (double.NegativeInfinity, double.PositiveInfinity);
        foreach (var (place, way, from, to) in (ReadOnlySpan<(double, double, double, double)>)
                 [(at.X, axis.X, box.Min.X, box.Max.X), (at.Y, axis.Y, box.Min.Y, box.Max.Y), (at.Z, axis.Z, box.Min.Z, box.Max.Z)])
        {
            if (Math.Abs(way) < 1e-6)
            {
                if (place < from - Nearly || place > to + Nearly)
                {
                    return null;
                }

                continue;
            }

            var (one, other) = ((from - place) / way, (to - place) / way);
            (least, most) = (Math.Max(least, Math.Min(one, other)), Math.Min(most, Math.Max(one, other)));
        }

        return least <= most && double.IsFinite(least) ? (least, most) : null;
    }
}

/// <summary>Draws springs as thin lines: a zigzag that gets longer and shorter, and a spiral that is wound up and let go.</summary>
internal static class SpringMarks
{
    // In points: how far a zigzag goes to each side, how long one of its turns is at rest, and from where to where a spiral goes.
    private const float Wing = 3.5f, Turn = 6, Inner = 6, Outer = 15;
    private const int LeastTurns = 2, MostTurns = 12;

    // How often a relaxed spiral goes around, and how far it can be let go and wound up in the picture.
    private const double Around = 2.5, LeastAround = 0.75, MostAround = 6;

    /// <param name="painter">The view.</param>
    /// <param name="from">Where it is held.</param>
    /// <param name="to">Where the part is.</param>
    /// <param name="atRest">How long it is on the screen while the machine stands still. This gives the number of turns, so that a longer spring has wider ones and not more.</param>
    /// <param name="color">In which colour.</param>
    /// <param name="size">How much larger than usual.</param>
    /// <param name="width">Of the line.</param>
    public static void Straight(IMapPainter painter, Double3 from, Double3 to, double atRest, CanvasColor color, float size, float width)
    {
        if (!painter.View.TryToScreen(from.ToVector3(), out var start) || !painter.View.TryToScreen(to.ToVector3(), out var end))
        {
            return;
        }

        var along = end - start;
        var length = along.Length();
        if (length < 2)
        {
            return;
        }

        var turns = (int)Math.Clamp(atRest / (Turn * size), LeastTurns, MostTurns);
        var side = new Vector2(-along.Y, along.X) * (Math.Min(Wing * size, length / 2) / length);

        // A short straight piece at each end, and between them half a wing, whole ones, and half a one again.
        const float straight = 0.1f;
        var before = start;
        for (var i = 0; i <= turns * 2; i++)
        {
            var next = start + along * (straight + (1 - 2 * straight) * i / (turns * 2)) + (i == 0 || i == turns * 2 ? Vector2.Zero : i % 2 == 0 ? side : -side);
            painter.Line(before, next, color, width);
            before = next;
        }

        painter.Line(before, end, color, width);
    }

    /// <param name="painter">The view.</param>
    /// <param name="middle">Where the hinge is.</param>
    /// <param name="u">A direction across the axis that turns with what the part turns on. There the spring is held.</param>
    /// <param name="v">The direction that comes a quarter of a turn after it.</param>
    /// <param name="angle">How far the part has turned away from where the spring is relaxed, in radians.</param>
    /// <param name="color">In which colour.</param>
    /// <param name="size">How much larger than usual.</param>
    /// <param name="width">Of the line.</param>
    public static void Turning(IMapPainter painter, Double3 middle, Double3 u, Double3 v, double angle, CanvasColor color, float size, float width)
    {
        const int parts = 20;
        var view = painter.View;
        if (!view.TryToScreen(middle.ToVector3(), out var center))
        {
            return;
        }

        // It lies flat around the axis, so from the side it is only a line.
        var metres = view.MetresPerPoint(middle.ToVector3());
        var (across, up) = (view.ToScreen((middle + u * metres).ToVector3()) - center, view.ToScreen((middle + v * metres).ToVector3()) - center);
        var all = Math.Clamp(Around * Math.Tau + angle, LeastAround * Math.Tau, MostAround * Math.Tau);
        var count = (int)Math.Ceiling(all / Math.Tau * parts);
        var before = At(0);
        for (var i = 1; i <= count; i++)
        {
            var next = At(i / (double)count);
            painter.Line(before, next, color, width);
            before = next;
        }

        return;

        Vector2 At(double part)
        {
            var (sin, cos) = Math.SinCos(all * part);
            return center + (across * (float)cos + up * (float)sin) * ((float)(Outer + (Inner - Outer) * part) * size);
        }
    }
}
