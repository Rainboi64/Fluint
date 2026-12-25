//
// JointMarks.cs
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
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>A joint as it is drawn.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Kind">What it does.</param>
/// <param name="At">Its place at rest.</param>
/// <param name="Axis">Its axis at rest.</param>
/// <param name="To">For gears and cables: the other end at rest, for a cable where it leaves the wheels.</param>
/// <param name="Mover">An object that moves with it, or null when it stands still.</param>
/// <param name="OtherMover">The same for the other end.</param>
internal readonly record struct JointMark(StableId Id, JointKind Kind, Double3 At, Double3 Axis, Double3 To, Entity? Mover, Entity? OtherMover)
{
    /// <summary>For a cable: the radii of its wheels with their signs. See <see cref="Cable" />.</summary>
    public (double From, double To) Radii
    {
        get;
        init;
    }

    /// <summary>The spring in it, or null.</summary>
    public SpringMark? Spring
    {
        get;
        init;
    }

    public bool IsLine => Kind is JointKind.Gears or JointKind.Cable;
}

/// <summary>The joints of a level, collected again only when the level has changed.</summary>
internal sealed class JointMarks
{
    // How far from a mark a click still counts, in points: quiet ones, and those that stand out and are larger.
    private const float Reach = 6, ClearReach = 11;

    // How much larger and wider a mark is that stands out.
    private const float ClearSize = 1.35f, ClearWeight = 1.25f;

    private (LevelDocument? Document, long Revision) _of;

    public IReadOnlyList<JointMark> All
    {
        get;
        private set;
    } = [];

    public void Update(LevelDocument document)
    {
        if (_of == (document, document.Revision))
        {
            return;
        }

        _of = (document, document.Revision);
        var marks = new List<JointMark>();
        var movers = new Dictionary<StableId, Entity?>();
        SpringEnds? ends = null;
        foreach (var row in document.Registry.View<Joint>())
        {
            var (entity, joint) = (row.Entity, row.Item1);
            if (document.IsHidden(entity))
            {
                continue;
            }

            var pose = document.PoseOf(entity);
            var (at, axis) = ((Double3)pose.Position, pose.DirectionToWorld(new Double3(0, 1, 0)));
            var cable = document.Registry.TryGet<Cable>(entity, out var line) ? line : default;
            Vector3 other = joint.Kind == JointKind.Cable ? cable.Other : document.Registry.TryGet<GearPair>(entity, out var gears) ? gears.Other : Vector3.Zero;
            marks.Add(new JointMark(document.IdOf(entity), joint.Kind, at, axis, at + pose.DirectionToWorld(other), MoverOf(joint.Part), MoverOf(joint.On))
            {
                Radii = (cable.Radius, cable.OnRadius),
                Spring = document.Registry.TryGet<JointSpring>(entity, out var spring) && spring.Stiffness > 0
                    ? joint.Kind == JointKind.Hinge ? new SpringMark(at, spring.Relaxed * Math.PI / 180)
                    : joint.Kind == JointKind.Slider ? new SpringMark((ends ??= new SpringEnds(document)).Of(joint, at, axis, spring.Relaxed), spring.Relaxed) : null
                    : null
            });
        }

        All = marks;
        return;

        Entity? MoverOf(StableId part)
        {
            if (movers.TryGetValue(part, out var known))
            {
                return known;
            }

            Entity? found = null;
            if (!part.IsNone && document.Registry.TryGetEntity(part, out var entity))
            {
                found = document.KindOf(entity) != LevelObjectKind.Group ? entity
                    : document.AllMembersOf(entity).Where(member => document.KindOf(member) is not (LevelObjectKind.Group or LevelObjectKind.Joint)).Select(member => (Entity?)member).FirstOrDefault();
            }

            movers.Add(part, found);
            return found;
        }
    }

    /// <summary>The joint whose mark is at a point of a view, or null.</summary>
    public JointMark? At(LevelMotion motion, MapView view, Vector2 point, bool isClear)
    {
        JointMark? best = null;
        var least = isClear ? ClearReach : Reach;
        foreach (var mark in All)
        {
            var (from, to) = EndsOf(motion, mark);
            if (mark.IsLine)
            {
                // The middle of the line, so that it does not hide the hinges at its ends.
                from = (from + to) / 2;
            }

            if (view.TryToScreen(from.ToVector3(), out var place) && Vector2.Distance(place, point) is var distance && distance < least)
            {
                (best, least) = (mark, distance);
            }
        }

        return best;
    }

    /// <summary>Where the ends of a joint are now. Only a line has two different ones.</summary>
    public static (Double3 From, Double3 To) EndsOf(LevelMotion motion, JointMark mark)
    {
        var (from, to) = (Moved(motion, mark.Mover, mark.At), mark.IsLine ? Moved(motion, mark.OtherMover, mark.To) : default);
        if (mark.Kind == JointKind.Cable)
        {
            return Tangent(from, mark.Radii.From, to, mark.Radii.To, Turned(motion, mark.Mover, mark.Axis));
        }

        return (from, mark.IsLine ? to : from);
    }

    /// <param name="motion">Where the parts are now.</param>
    /// <param name="painter">The view.</param>
    /// <param name="mark">What to draw.</param>
    /// <param name="color">In which colour.</param>
    /// <param name="isClear">Whether it stands out: larger and wider, with a dark rim that keeps it apart from the lines behind it.</param>
    public static void Draw(LevelMotion motion, IMapPainter painter, JointMark mark, CanvasColor color, bool isClear)
    {
        if (isClear)
        {
            Draw(motion, painter, mark, (CanvasColor)ThemeColor.Pane with { Opacity = 0.75f }, ClearSize, ClearWeight, 2.5f);
        }

        Draw(motion, painter, mark, color, isClear ? ClearSize : 1, isClear ? ClearWeight : 1, 0);
    }

    private static void Draw(LevelMotion motion, IMapPainter painter, JointMark mark, CanvasColor color, float size, float weight, float rim)
    {
        var (length, wing, radius) = (13 * size, 3.5f * size, 4.5f * size);
        var view = painter.View;
        var (from, to) = EndsOf(motion, mark);
        if (mark.IsLine)
        {
            painter.Line(from.ToVector3(), to.ToVector3(), color, Wide(mark.Kind == JointKind.Cable ? 2 : 1));
            if (view.TryToScreen(((from + to) / 2).ToVector3(), out var middle))
            {
                Diamond(middle, 3 * size);
            }

            return;
        }

        if (mark.Spring is { } spring)
        {
            var (value, on) = (motion.Joints.TryGetValue(mark.Id, out var state) ? state.Value : 0, Moved(motion, mark.OtherMover, spring.End));
            if (mark.Kind == JointKind.Hinge)
            {
                var (u, v) = PolygonMath.PlaneAxes(mark.Axis);
                SpringMarks.Turning(painter, from, Turned(motion, mark.OtherMover, u), Turned(motion, mark.OtherMover, v), value - spring.Relaxed, color, size, Wide(1));
            }
            else
            {
                SpringMarks.Straight(painter, on, from, (mark.At - spring.End).Length / view.MetresPerPoint(mark.At.ToVector3()), color, size, Wide(1.2f));
            }
        }

        if (!view.TryToScreen(from.ToVector3(), out var center) || center.X < -length || center.Y < -length || center.X > view.Size.X + length || center.Y > view.Size.Y + length)
        {
            return;
        }

        // The spring of a slider already shows which way it goes, and arrows would hide it.
        if (mark.Kind == JointKind.Fixed || mark is { Kind: JointKind.Slider, Spring: not null })
        {
            Diamond(center, mark.Kind == JointKind.Fixed ? radius : 3 * size);
            return;
        }

        if (mark.Kind == JointKind.Cam)
        {
            // A round thing and what lies on it, which is farther away while it does not touch.
            var top = center - new Vector2(0, radius * (motion.Joints.TryGetValue(mark.Id, out var state) && state.Forces is { Gap: > 0 } ? 1.9f : 1));
            Ring(painter, center, radius, color, Wide(1.2f));
            painter.Line(top - new Vector2(radius * 1.5f, 0), top + new Vector2(radius * 1.5f, 0), color, Wide(1.5f));
            return;
        }

        // As long on the screen as the axis lies across the view: a hinge that is looked at along its axis is only a circle.
        var metres = view.MetresPerPoint(from.ToVector3());
        var axis = Turned(motion, mark.Mover, mark.Axis) * metres;
        var along = view.ToScreen((from + axis).ToVector3()) - center;
        if (mark.Kind == JointKind.Hinge)
        {
            Ring(painter, center, radius, color, Wide(1.2f));
            painter.Line(center - along * length, center - along * radius, color, Wide(1));
            painter.Line(center + along * radius, center + along * length, color, Wide(1));
            return;
        }

        painter.Line(center - along * length, center + along * length, color, Wide(1.5f));
        if (along.Length() > 0.2f)
        {
            var side = new Vector2(-along.Y, along.X);
            foreach (var end in (ReadOnlySpan<float>)[-1, 1])
            {
                var tip = center + along * (length * end);
                painter.Line(tip, tip - along * (wing * end) + side * wing, color, Wide(1.5f));
                painter.Line(tip, tip - along * (wing * end) - side * wing, color, Wide(1.5f));
            }
        }
        else
        {
            Diamond(center, radius);
        }

        return;

        float Wide(float width)
        {
            return width * weight + rim;
        }

        void Diamond(Vector2 at, float reach)
        {
            Span<Vector2> corners = [at + new Vector2(0, -reach), at + new Vector2(reach, 0), at + new Vector2(0, reach), at + new Vector2(-reach, 0)];
            for (var i = 0; i < 4; i++)
            {
                painter.Line(corners[i], corners[(i + 1) % 4], color, Wide(1.2f));
            }
        }
    }

    public static void Ring(ICanvas painter, Vector2 center, float radius, CanvasColor color, float width = 1.2f)
    {
        const int sides = 14;
        var before = center + new Vector2(radius, 0);
        for (var i = 1; i <= sides; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / sides);
            var next = center + new Vector2(cos, sin) * radius;
            painter.Line(before, next, color, width);
            before = next;
        }
    }

    /// <summary>The straight line that touches two wheels. A radius is positive when the middle of the wheel is on the left of the line, looked at with the axis pointing at you.</summary>
    public static (Double3 From, Double3 To) Tangent(Double3 first, double radius, Double3 second, double otherRadius, Double3 axis)
    {
        var between = second - first;
        between -= axis * Double3.Dot(between, axis);
        var (distance, height) = (between.Length, otherRadius - radius);
        if (distance <= Math.Abs(height) || distance < 1e-9)
        {
            return (first, second); // One wheel is inside of the other.
        }

        var straight = between / distance;
        var (sin, cos) = (-height / distance, Math.Sqrt(1 - height * height / (distance * distance)));
        var along = straight * cos + Double3.Cross(axis, straight) * sin;
        var left = Double3.Cross(axis, along);
        return (first - left * radius, second - left * otherRadius);
    }

    private static Double3 Moved(LevelMotion motion, Entity? mover, Double3 point)
    {
        return mover is { } entity && motion.PartOf(entity) is { } part ? part.Motion.Moved(point) : point;
    }

    private static Double3 Turned(LevelMotion motion, Entity? mover, Double3 direction)
    {
        return mover is { } entity && motion.PartOf(entity) is { } part ? part.Motion.Turned(direction) : direction;
    }
}
