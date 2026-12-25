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
    public static Pose OnSurface(IScript script, Pose at, [Value("Whether it stands straight on the surface then, instead of staying turned as it is.")] bool turn = true,
        [Value("How far in front of the surface, in metres. Less than 0 is inside.", Unit = "m")] double lift = 0)
    {
        if (script.On(at.Position) is not { } found)
        {
            return at;
        }

        var place = at with { Position = (found.Position + (Double3)found.Direction * lift).ToVector3() };
        return turn ? place.Upright(found.Direction) : place;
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
        [Value("Whether it leads back from the last point to the first.")] bool closed = false)
    {
        var count = points.Count < 2 ? 0 : points.Count - (closed ? 0 : 1);
        var length = 0.0;
        for (var i = 0; i < count; i++)
        {
            length += Way(i).Length;
        }

        if (length <= 0 || !double.IsFinite(length))
        {
            return points;
        }

        if (length / every > MostPoints)
        {
            throw new ScriptException("", string.Create(CultureInfo.InvariantCulture, $"The line is {length:0} m long, which is too many places with {every} m between them."), "Put them farther apart.");
        }

        var steps = Math.Max(1, (int)Math.Round(length / every));
        var places = new List<Pose>(steps + 1);
        var (part, before) = (0, 0.0);
        for (var i = 0; i < steps + (closed ? 0 : 1); i++)
        {
            var wanted = length * i / steps;
            while (part < count - 1 && before + Way(part).Length <= wanted)
            {
                before += Way(part++).Length;
            }

            var way = Way(part);
            if (way.Length <= 0)
            {
                continue;
            }

            var along = way * (1 / way.Length);
            var at = (Double3)points[part].Position + along * Math.Min(wanted - before, way.Length);
            var side = Double3.Cross(along, new Double3(0, 1, 0));
            places.Add(new Pose(at.ToVector3(), side.LengthSquared < 1e-12 ? points[part].Rotation : Pose.RotationFromAxes(new Double3(0, 1, 0), side)));
        }

        return new ScriptList<Pose>([.. places]);

        Double3 Way(int i)
        {
            return (Double3)points[(i + 1) % points.Count].Position - points[i].Position;
        }
    }
}
