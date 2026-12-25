//
// Strokes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Values;

namespace Fluint.Flows.Boxes;

[FlowNode("along", "Walks along the line that a living object grows from, or around its area, and sends a space at every step.")]
[RunsOnce]
[Out<Space>("out", "One at every step, as long as a step and as high as the object may become. Its X axis goes along the line.")]
[Out<Space>("between", "One from each step to the next. Its X axis goes from one to the other, also up and down.")]
public sealed class Along : FlowNode<Along.Options>
{
    // Points that were drawn by hand turn a little everywhere. From about 30 degrees on it is a corner, and a corner gets a step.
    private const double StraightOn = 0.866;

    protected override void Run(IFlow flow, Options settings)
    {
        var from = Stroke.Of(flow);
        if (from.Kind == StrokeKind.Point)
        {
            throw new ScriptException("", "It walks along a line, and this grows from a single point.", "Draw a line or an area, and let the flow say \"takes\":[\"line\"].");
        }

        // First the steps, then what it stands on: a step is as long on a slope as it is on the plane that the line was drawn on.
        var steps = Walk(from, settings.Every, out var isClosed);
        for (var i = 0; i < steps.Count; i++)
        {
            steps[i] = steps[i] with { At = flow.On(steps[i].At.ToVector3(), new Vector3(0, 1, 0))?.Position ?? steps[i].At };
        }

        var (output, between) = (flow.Output("out"), flow.Output("between"));
        for (var i = 0; i < steps.Count; i++)
        {
            var (at, way, length) = steps[i];
            output.Send(new Space(new Pose(at.ToVector3(), Pose.RotationFromAxes(Stroke.Up, way with { Y = 0 })), new Vector3((float)length, from.Height, (float)length),
                default(PieceName).Child(settings.Name, i + 1)));
            if (i + 1 == steps.Count && !isClosed)
            {
                break;
            }

            // Up stays as upright as it can be, so what is between two steps on a slope does not lean to the side.
            var chord = steps[(i + 1) % steps.Count].At - at;
            var side = Double3.Cross(chord, Stroke.Up);
            var up = side.LengthSquared <= 1e-12 * chord.LengthSquared ? Stroke.Up : Double3.Cross(side, chord);
            between.Send(new Space(new Pose((at + chord * 0.5).ToVector3(), Pose.RotationFromAxes(up, chord)), new Vector3((float)chord.Length, from.Height, (float)chord.Length),
                default(PieceName).Child("between", i + 1)));
        }
    }

    private static List<Step> Walk(GrownFrom from, double every, out bool isClosed)
    {
        var points = new List<Double3>();
        foreach (var point in from.Points)
        {
            if (points.Count == 0 || (points[^1] - point).LengthSquared > 1e-8)
            {
                points.Add(point);
            }
        }

        isClosed = !from.IsLine;
        if (isClosed && points.Count > 1 && (points[0] - points[^1]).LengthSquared <= 1e-8)
        {
            points.RemoveAt(points.Count - 1);
        }

        isClosed &= points.Count > 2;
        if (points.Count < 2)
        {
            throw new ScriptException("", "The line has no length.", "Draw it longer.");
        }

        if (isClosed)
        {
            points.Add(points[0]);
        }

        var ways = Enumerable.Range(0, points.Count - 1).Select(i => (points[i + 1] - points[i]).Normalized()).ToList();
        var steps = new List<Step>();
        for (var start = 0; start < ways.Count;)
        {
            // One stretch without a corner.
            var end = start + 1;
            while (end < ways.Count && Double3.Dot(ways[end - 1], ways[end]) >= StraightOn)
            {
                end++;
            }

            var length = 0.0;
            for (var i = start; i < end; i++)
            {
                length += (points[i + 1] - points[i]).Length;
            }

            if (length / every > Stroke.Most)
            {
                throw new ScriptException("", string.Create(CultureInfo.InvariantCulture, $"The line is {length:0} m long, which is too many steps of {every} m."), "Make the steps longer.");
            }

            var count = Math.Max(1, (int)Math.Round(length / every));
            var step = length / count;
            var (segment, before) = (start, 0.0);
            for (var k = 0; k < count; k++)
            {
                var wanted = step * k;
                double part;
                while (before + (part = (points[segment + 1] - points[segment]).Length) < wanted && segment + 1 < end)
                {
                    before += part;
                    segment++;
                }

                steps.Add(new Step(points[segment] + ways[segment] * (wanted - before), ways[segment], step));
            }

            if (end == ways.Count && !isClosed)
            {
                steps.Add(new Step(points[^1], ways[^1], step));
            }

            start = end;
        }

        return steps;
    }

    private readonly record struct Step(Double3 At, Double3 Way, double Length);

    public sealed class Options
    {
        [Value("What the steps are called. It is a part of the names of the pieces.")]
        public string Name { get; init; } = "step";

        [Value("How long a step is, in metres. It becomes a little longer or shorter, so that one ends at every corner.", Min = 0.01)]
        public double Every { get; init; } = 1;
    }
}

[FlowNode("scatter", "Sends spaces that lie scattered in the area that a living object grows from.")]
[RunsOnce]
[Out<Space>("out", "As wide as they are apart, and as high as the object may become. When the area changes, those that are still in it stay where they are.")]
public sealed class Scatter : FlowNode<Scatter.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var from = Stroke.Of(flow);
        if (from.Kind is StrokeKind.Point or StrokeKind.Line)
        {
            throw new ScriptException("", "It fills an area, and this grows from a point or a line.", "Draw an area, and let the flow say \"takes\":[\"area\"].");
        }

        var (min, max, every) = (from.Bounds.Min, from.Bounds.Max, settings.Every);
        var (west, east, north, south) = (Math.Floor(min.X / every), Math.Floor(max.X / every), Math.Floor(min.Z / every), Math.Floor(max.Z / every));
        if ((east - west + 1) * (south - north + 1) > Stroke.Most)
        {
            throw new ScriptException("", string.Create(CultureInfo.InvariantCulture, $"The area is too large for something every {every} m."), "Put them further apart.");
        }

        var output = flow.Output("out");
        for (var z = north; z <= south; z++)
        {
            flow.Stopping.ThrowIfCancellationRequested();
            for (var x = west; x <= east; x++)
            {
                // Its name says in which square it is, counted from the middle of the object. So its chance does not depend on the outline.
                var space = new Space(Pose.Identity, new Vector3((float)every, from.Height, (float)every),
                    default(PieceName).Child(string.Create(CultureInfo.InvariantCulture, $"{settings.Name} {x},{z}")));
                var at = new Double3((x + 0.5 + (flow.Random(space.Id) - 0.5) * settings.Chance) * every, 0, (z + 0.5 + (flow.Random(space.Id, 1) - 0.5) * settings.Chance) * every);
                // Past the edge of what it grows on there is nothing to lie on.
                if (Stroke.Contains(from.Points, at.X, at.Z)
                    && flow.On((at with { Y = Stroke.HeightAt(from.Points, at.X, at.Z) }).ToVector3(), new Vector3(0, 1, 0)) is { } spot)
                {
                    var place = new Pose(spot.Position,
                        settings.Turn ? Pose.About(LevelAxis.Y, flow.Random(space.Id, 2) * 360) : Quaternion.Identity);
                    output.Send(new Space(place, space.Size, space.Name));
                }
            }
        }
    }

    public sealed class Options
    {
        [Value("What they are called. It is a part of the names of the pieces.")]
        public string Name { get; init; } = "spot";

        [Value("How far apart they are, in metres.", Min = 0.01)]
        public double Every { get; init; } = 1;

        [Value("0 puts them in straight rows, 1 anywhere.", Min = 0, Max = 1)]
        public double Chance { get; init; } = 1;

        [Value("Each looks somewhere else.")]
        public bool Turn { get; init; } = true;
    }
}

public enum Stance
{
    /// <summary>It is turned as before.</summary>
    AsBefore,

    /// <summary>Its up leads away from the surface.</summary>
    Away,

    /// <summary>Its up leads along the surface, where it went before as far as that is possible, and its front faces away from it.</summary>
    Along
}

[FlowNode("on", "Puts every space on the nearest place of what the living object grows on: a floor, a slope, a wall or a ceiling. When it grows on nothing, they stay where they are.")]
[Reach(0)]
[In<Space>("in", "The spaces.")]
[Out<Space>("out", "The same on the surface.")]
public sealed class OnBox : FlowNode<OnBox.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var output = flow.Output("out");
        foreach (var space in flow.Read<Space>("in"))
        {
            var found = flow.On(space.Place.Position);
            var place = space.Place with { Position = (found.Position + (Double3)found.Direction * settings.Lift).ToVector3() };
            place = settings.Turn switch
            {
                Stance.Away => place.Upright(found.Direction),
                Stance.Along => place with { Rotation = Lying(place, found.Direction) },
                _ => place
            };
            output.Send(new Space(place, space.Size, space.Name, space.Value));
        }
    }

    private static Quaternion Lying(Pose place, Double3 away)
    {
        var up = place.DirectionToWorld(Stroke.Up);
        var along = up - away * Double3.Dot(up, away);
        // It came straight out of the surface or goes straight into it. Then its front says where to.
        along = along.LengthSquared > 1e-6 ? along : place.DirectionToWorld(new Double3(0, 0, -1));
        return Pose.RotationFromAxes(along - away * Double3.Dot(along, away), Double3.Cross(along, away));
    }

    public sealed class Options
    {
        [Value("Whether it is turned as well: \"away\" leads its height away from the surface, and \"along\" along it, for something that creeps or climbs.")]
        public Stance Turn { get; init; }

        [Value("How far in front of the surface, in metres. Less than 0 puts it inside.")]
        public double Lift { get; init; }
    }
}

/// <summary>What the boxes that begin with a stroke share.</summary>
internal static class Stroke
{
    public const int Most = 1_000_000;

    public static readonly Double3 Up = new(0, 1, 0);

    public static GrownFrom Of(IFlow flow)
    {
        return flow.GrownFrom ?? throw new ScriptException("", "This flow grows a living object, and here it runs on a level.", "Use grow of level-edit.");
    }

    /// <summary>Seen from above.</summary>
    public static bool Contains(IReadOnlyList<Vector3> outline, double x, double z)
    {
        var isInside = false;
        for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
        {
            double ax = outline[i].X, az = outline[i].Z, bx = outline[j].X, bz = outline[j].Z;
            if (az > z != bz > z && x < (bx - ax) * (z - az) / (bz - az) + ax)
            {
                isInside = !isInside;
            }
        }

        return isInside;
    }

    /// <summary>How high the area is there. It is only known at the corners, and the nearer ones count more.</summary>
    public static double HeightAt(IReadOnlyList<Vector3> outline, double x, double z)
    {
        var (sum, weights) = (0.0, 0.0);
        foreach (var corner in outline)
        {
            var weight = 1 / ((corner.X - x) * (corner.X - x) + (corner.Z - z) * (corner.Z - z) + 1e-9);
            (sum, weights) = (sum + corner.Y * weight, weights + weight);
        }

        return sum / weights;
    }
}
