//
// Places.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Boxes;

/// <summary>Boxes that calculate with places.</summary>
public sealed class Places : IScriptBoxes
{
    private const int MostPoints = 1_000_000;

    [ScriptBox("turn", "Turns a place: first around its own upright axis, then it leans over to where it looks.", Output = "place")]
    public static Pose Turn(Pose from, [Value("In degrees. 0 looks to the north, 90 to the west.", Unit = "°")] double around = 0, [Value("In degrees. 90 lies flat.", Unit = "°")] double tilt = 0)
    {
        return from.ToWorld(new Pose(Vector3.Zero, Pose.About(LevelAxis.Y, around) * Pose.About(LevelAxis.X, -tilt)));
    }

    [ScriptBox("go", "A place some way from another one, as that one is turned.", Output = "place")]
    public static Pose Go(Pose from, [Value("In metres, to where it looks.", Unit = "m")] double ahead = 0, [Value("In metres.", Unit = "m")] double up = 0, [Value("In metres.", Unit = "m")] double right = 0)
    {
        return from.ToWorld(Pose.At(new Vector3((float)right, (float)up, (float)-ahead)));
    }

    [ScriptBox("on-surface", "The nearest place on what a living thing grows on: a floor, a slope, a wall or a ceiling. When it grows on nothing, the place itself.", Output = "place")]
    public static (Pose Place, bool Found) OnSurface(IScript script, Pose at, [Value("Whether it stands straight on the surface then, instead of staying turned as it is.")] bool turn = true,
        [Value("How far in front of the surface, in metres. Less than 0 is inside.", Unit = "m")] double lift = 0,
        [Value("Whether it lies on the surface, for something that creeps or climbs: its up leads along the surface, where it went before as far as that is possible, and its front faces away from it.")] bool lie = false,
        [Value("Whether to look only straight above and below. Past an edge nothing is found then.")] bool upright = false)
    {
        if (script.On(at.Position, upright ? new Vector3(0, 1, 0) : default) is not { } found)
        {
            return (at, false);
        }

        var place = at with { Position = (found.Position + (Double3)found.Direction * lift).ToVector3() };
        return (lie ? place with { Rotation = Lying(place, found.Direction) } : turn ? place.Upright(found.Direction) : place, true);
    }

    [ScriptBox("look-at", "A place that is turned so that it looks at another one, as upright as that allows.", Output = "place")]
    public static Pose LookAt([Value("What is turned.")] Pose @from, [Value("Where it looks.")] Pose to)
    {
        return @from.Position == to.Position ? @from : @from with { Rotation = Looking((Double3)to.Position - @from.Position, @from.Rotation) };
    }

    [ScriptBox("box-around", "The upright box around places: the middle of its underside, and how large it is.")]
    public static (Pose Place, double Wide, double High, double Deep) BoxAround([Value("What it goes around.")] ScriptList<Pose> places)
    {
        if (places.Count == 0)
        {
            return (Pose.Identity, 0, 0, 0);
        }

        var (min, max) = (places[0].Position, places[0].Position);
        foreach (var place in places)
        {
            (min, max) = (Vector3.Min(min, place.Position), Vector3.Max(max, place.Position));
        }

        return (Pose.At(new Vector3((min.X + max.X) / 2, min.Y, (min.Z + max.Z) / 2)), max.X - min.X, max.Y - min.Y, max.Z - min.Z);
    }

    [ScriptBox("points-in-area", "Places that lie scattered in an area, one in every square of a grid. When the corners change, those that are still inside stay where they are.", Output = "places")]
    public static ScriptList<Pose> InArea(IScript script, ScriptDice dice, [Value("The corners of the area.")] ScriptList<Pose> points,
        [Value("How large a square is, in metres.", Min = 0.01, Unit = "m")] double every = 1, [Value("0 puts them in straight rows, 1 anywhere in their square.", Min = 0, Max = 1)] double chance = 1,
        [Value("Whether each looks somewhere else.")] bool turn = true)
    {
        var (middle, wide, _, deep) = BoxAround(points);
        var (west, east) = (Math.Floor((middle.Position.X - wide / 2) / every) + 0.0, Math.Floor((middle.Position.X + wide / 2) / every));
        var (north, south) = (Math.Floor((middle.Position.Z - deep / 2) / every) + 0.0, Math.Floor((middle.Position.Z + deep / 2) / every));
        if (points.Count < 3)
        {
            return ScriptList<Pose>.Empty;
        }

        if (!((east - west + 1) * (south - north + 1) <= MostPoints))
        {
            throw new ScriptException("", string.Create(CultureInfo.InvariantCulture, $"The area is too large for something every {every} m."), "Put them farther apart.");
        }

        var places = new List<Pose>();
        for (var z = north; z <= south; z++)
        {
            script.Stopping.ThrowIfCancellationRequested();
            for (var x = west; x <= east; x++)
            {
                // Chance comes from the square and not from how many came before.
                var own = new ScriptDice(SeededDice.Mix(dice.Seed, SquareName(x, z)));
                var (ax, az) = ((x + 0.5 + (own.Fraction() - 0.5) * chance) * every, (z + 0.5 + (own.Fraction(1) - 0.5) * chance) * every);
                if (Contains(points, ax, az))
                {
                    places.Add(new Pose(new Vector3((float)ax, (float)HeightAt(points, ax, az), (float)az), turn ? Pose.About(LevelAxis.Y, own.Fraction(2) * 360) : Quaternion.Identity));
                }
            }
        }

        return new ScriptList<Pose>([.. places]);
    }

    [ScriptBox("square-name", "What the square of a grid is called that a place is in, such as \"3,-2\". It stays the same as long as something is in that square, so it is a good name for a round.", Output = "name")]
    public static string SquareOf([Value("What is in it.")] Pose place, [Value("How large a square is, in metres. The same as for the box that made the places.", Min = 0.01, Unit = "m")] double every = 1)
    {
        return SquareName(Math.Floor(place.Position.X / every) + 0.0, Math.Floor(place.Position.Z / every) + 0.0);
    }

    private static string SquareName(double x, double z)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{x},{z}");
    }

    [ScriptBox("ground-below", "The place straight below or above on a surface of the level, or on what a living thing grows on. Of several the nearest one.")]
    public static (Pose Place, bool Exists, double Slope) GroundBelow(IScript script, [Value("Where to look from.")] Pose at, [Value("Whether it stands straight on the surface then, instead of staying turned as it is.")] bool turn = false)
    {
        if (script.On(at.Position, new Vector3(0, 1, 0)) is not { } found)
        {
            return (at, false, 0);
        }

        var place = at with { Position = found.Position };
        return (turn ? place.Upright(found.Direction) : place, true, Math.Acos(Math.Clamp(found.Direction.Y, -1, 1)) * 180 / Math.PI);
    }

    [ScriptBox("points-along", "Places along a line, all equally far from each other. They look along it.", Output = "places")]
    public static ScriptList<Pose> Along([Value("The points of the line.")] ScriptList<Pose> points, [Value("How far from one to the next, in metres. It is changed a little, so that it comes out even.", Min = 0.001, Unit = "m")] double every = 1,
        [Value("Whether it leads back from the last point to the first.")] bool closed = false, [Value("Whether there is also one at every corner. Between two corners they are equally far from each other.")] bool corners = false)
    {
        var line = new List<Pose>(points.Count + 1);
        foreach (var point in points)
        {
            if (line.Count == 0 || ((Double3)point.Position - line[^1].Position).LengthSquared > 1e-8)
            {
                line.Add(point);
            }
        }

        if (closed && line.Count > 1 && ((Double3)line[0].Position - line[^1].Position).LengthSquared <= 1e-8)
        {
            line.RemoveAt(line.Count - 1);
        }

        if (line.Count < 2)
        {
            return points;
        }

        if (closed)
        {
            line.Add(line[0]);
        }

        var places = new List<Pose>();
        for (var start = 0; start < line.Count - 1;)
        {
            var to = start + 1;
            while (to < line.Count - 1 && !(corners && IsCorner(line[to - 1], line[to], line[to + 1])))
            {
                to++;
            }

            Divide(line, start, to, every, to == line.Count - 1 && !closed, places);
            start = to;
        }

        return new ScriptList<Pose>([.. places]);
    }

    /// <summary>Places on a part of a line, without the last one, which is where the next part begins.</summary>
    private static void Divide(List<Pose> line, int start, int to, double every, bool withLast, List<Pose> places)
    {
        var length = 0.0;
        for (var i = start; i < to; i++)
        {
            length += Way(i).Length;
        }

        if (!(length / every + places.Count <= MostPoints))
        {
            throw new ScriptException("", string.Create(CultureInfo.InvariantCulture, $"The line is {length:0} m long, which is too many places with {every} m between them."), "Put them farther apart.");
        }

        var steps = Math.Max(1, (int)Math.Round(length / every));
        var (part, before) = (start, 0.0);
        for (var i = 0; i < steps + (withLast ? 1 : 0); i++)
        {
            var wanted = length * i / steps;
            while (part < to - 1 && before + Way(part).Length <= wanted)
            {
                before += Way(part++).Length;
            }

            var way = Way(part);
            var along = way * (1 / way.Length);
            places.Add(new Pose(((Double3)line[part].Position + along * Math.Min(wanted - before, way.Length)).ToVector3(), Along(along, line[part].Rotation)));
        }

        Double3 Way(int i)
        {
            return (Double3)line[i + 1].Position - line[i].Position;
        }
    }

    /// <summary>What was drawn by hand turns a little everywhere. From about 30 degrees on it is a corner.</summary>
    private static bool IsCorner(Pose before, Pose at, Pose after)
    {
        return Double3.Dot(((Double3)at.Position - before.Position).Normalized(), ((Double3)after.Position - at.Position).Normalized()) < 0.866;
    }

    /// <summary>Upright, whatever the line does.</summary>
    private static Quaternion Along(Double3 way, Quaternion otherwise)
    {
        var up = new Double3(0, 1, 0);
        var side = Double3.Cross(way, up);
        return side.LengthSquared < 1e-12 ? otherwise : Pose.RotationFromAxes(up, side);
    }

    /// <param name="way">Where to look.</param>
    /// <param name="otherwise">How it is turned when it looks straight up or down, where nothing is upright.</param>
    private static Quaternion Looking(Double3 way, Quaternion otherwise)
    {
        var up = new Double3(0, 1, 0);
        var side = Double3.Cross(way, up);
        return side.LengthSquared <= 1e-12 * way.LengthSquared ? otherwise : Pose.RotationFromAxes(Double3.Cross(side, way), side);
    }

    private static Quaternion Lying(Pose place, Double3 away)
    {
        var up = place.DirectionToWorld(new Double3(0, 1, 0));
        var along = up - away * Double3.Dot(up, away);

        // It came straight out of the surface or goes straight into it. Then its front says where to.
        along = along.LengthSquared > 1e-6 ? along : place.DirectionToWorld(new Double3(0, 0, -1));
        return Pose.RotationFromAxes(along - away * Double3.Dot(along, away), Double3.Cross(along, away));
    }

    /// <summary>Seen from above.</summary>
    private static bool Contains(ScriptList<Pose> outline, double x, double z)
    {
        var isInside = false;
        for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
        {
            var (a, b) = ((Double3)outline[i].Position, (Double3)outline[j].Position);
            if (a.Z > z != b.Z > z && x < (b.X - a.X) * (z - a.Z) / (b.Z - a.Z) + a.X)
            {
                isInside = !isInside;
            }
        }

        return isInside;
    }

    /// <summary>How high the area is there. It is only known at the corners, and the nearer ones count more.</summary>
    private static double HeightAt(ScriptList<Pose> outline, double x, double z)
    {
        var (sum, weights) = (0.0, 0.0);
        foreach (var corner in outline)
        {
            var at = corner.Position;
            var weight = 1 / ((at.X - x) * (at.X - x) + (at.Z - z) * (at.Z - z) + 1e-9);
            (sum, weights) = (sum + at.Y * weight, weights + weight);
        }

        return sum / weights;
    }
}
