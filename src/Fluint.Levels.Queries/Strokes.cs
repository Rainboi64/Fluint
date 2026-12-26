//
// Strokes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Queries;

/// <summary>Works out where the copies of a stroke stand.</summary>
/// <param name="triangulator">For the outside of what is there.</param>
public sealed class Strokes(ISolidTriangulator triangulator) : IStrokes
{
    // What a person clicks on and what is worked out here differ a little, because the screen uses floats.
    private const double Touching = 0.02;

    // Steeper than halfway, a wall has an up that people see.
    private const double Steep = 0.7071;

    private static readonly Double3 Up = new(0, 1, 0);

    private readonly ConditionalWeakTable<LevelDocument, Known> _known = [];
    private readonly Surfaces _surfaces = new(triangulator);

    public ISurface SurfaceFor(LevelDocument document, string prefab)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_known.TryGetValue(document, out var known) && known.Revision == document.ContentRevision && known.Prefab == prefab)
        {
            return known.Surface;
        }

        var made = new Known(_surfaces.Of(document, document.Objects().Where(entity => CanPaintOn(document, document.IdOf(entity), prefab))), document.ContentRevision, prefab);
        _known.AddOrUpdate(document, made);
        return made.Surface;
    }

    public bool CanPaintOn(LevelDocument document, StableId thing, string prefab)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.Registry.TryGetEntity(thing, out var entity) && !document.IsHidden(entity) && document.KindOf(entity) switch
        {
            LevelObjectKind.Solid or LevelObjectKind.Repeat or LevelObjectKind.Ground => true,
            LevelObjectKind.Copy => document.Registry.Get<PrefabLink>(entity).Path != prefab,
            _ => false
        };
    }

    public ImmutableArray<Pose> Plan(LevelDocument document, Stroke stroke)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(stroke);
        var brush = stroke.Brush;
        Check(stroke);
        var ground = stroke.On == null ? SurfaceFor(document, brush.Prefab)
            : _surfaces.Of(document, stroke.On.Select(id => document.Registry.TryGetEntity(id, out var entity) ? entity : Entity.Null).Where(entity => !entity.IsNull));
        var spots = stroke.Points.Select(point => Touch(ground, point, stroke.On == null ? Touching : double.PositiveInfinity)).ToList();
        var things = Along(ground, brush, spots, stroke.Seed ?? unchecked(BitConverter.SingleToInt32Bits(stroke.Points[0].X) * 397 ^ BitConverter.SingleToInt32Bits(stroke.Points[0].Z)));
        return things.Count > 0 ? [.. things.Select(spot => PoseAt(spot.At, spot.Away, brush.Upright))]
            : throw new LevelEditException("nothing_painted", "There is nothing under this stroke that something could stand on.", "Draw it somewhere else.");
    }

    private static Spot Touch(ISurface ground, Vector3 point, double reach)
    {
        return ground.Find(point) is { } found && ((Double3)found.Position - point).Length <= reach ? new Spot(found.Position, found.Direction, true) : new Spot(point, Up, false);
    }

    private static Pose PoseAt(Double3 at, Double3 away, bool isUpright)
    {
        var pose = Pose.At(at.ToVector3());
        return isUpright ? pose
            // On a wall, what was north points up. So the same thing looks the same all around a tower.
            : Math.Abs(away.Y) < Steep ? pose with { Rotation = Pose.RotationFromAxes(away, Double3.Cross(Up, away)) }
            : pose.Upright(away);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Many things along a stroke
    // ---------------------------------------------------------------------------------------------------------

    private static List<Spot> Along(ISurface ground, Brush brush, List<Spot> spots, int seed)
    {
        var length = 0.0;
        for (var i = 1; i < spots.Count; i++)
        {
            length += (spots[i].At - spots[i - 1].At).Length;
        }

        double spacing = brush.Spacing, width = brush.Width;
        if (length < 1e-4)
        {
            return [spots[0]];
        }

        var rows = (long)Math.Floor(width / spacing + 1e-6) + 1;
        var steps = (long)Math.Floor(length / spacing + 1e-6) + 1;
        if (rows * steps > Stroke.MostThings)
        {
            throw new LevelEditException("too_many", $"This stroke would make {rows * steps} copies, and {Stroke.MostThings} is the most.", "Put them further apart, or draw several strokes.");
        }

        var found = new List<Spot>();
        var taken = new Crowd(spacing * 0.499);
        var (segment, before) = (0, 0.0);
        for (var step = 0; step < steps; step++)
        {
            var wanted = Math.Min(step * spacing, length);
            double part;
            while (before + (part = (spots[segment + 1].At - spots[segment].At).Length) < wanted && segment + 2 < spots.Count)
            {
                before += part;
                segment++;
            }

            var (from, to) = (spots[segment], spots[segment + 1]);
            var ratio = part > 0 ? Math.Clamp((wanted - before) / part, 0, 1) : 0;
            var reach = Math.Max(Math.Max(part, width), 1);
            if (Between(ground, from, to, ratio, reach) is not { } middle)
            {
                continue;
            }

            var way = (to.At - from.At).Normalized();
            var side = Double3.Cross(way, middle.Away).Normalized();
            for (var row = 0; row < rows; row++)
            {
                var index = step * (int)rows + row;
                var ahead = (Chance(seed, index, 0) - 0.5) * brush.Chance * spacing;
                var aside = (row - (rows - 1) * 0.5) * spacing + (Chance(seed, index, 1) - 0.5) * brush.Chance * Math.Min(spacing, width);
                var spot = middle;
                if (ahead != 0 || aside != 0)
                {
                    var at = middle.At + way * ahead + side * aside;
                    // Straight onto the surface and not to the nearest place, or everything past an edge would stand in a row on it.
                    if (!middle.IsOnSomething)
                    {
                        spot = middle with { At = at };
                    }
                    else if (Onto(ground, at, middle.Away, reach) is { } below)
                    {
                        spot = below;
                    }
                    else
                    {
                        continue;
                    }
                }

                // Somebody who goes back and forth fills up the gaps and does not plant everything twice.
                if (taken.TryAdd(spot.At))
                {
                    found.Add(spot);
                }
            }
        }

        return found;
    }

    // Between two points of a stroke the surface can go up or down, or there can be a step.
    private static Spot? Between(ISurface ground, Spot from, Spot to, double ratio, double reach)
    {
        var at = from.At + (to.At - from.At) * ratio;
        var (near, far) = ratio < 0.5 ? (from, to) : (to, from);
        return !near.IsOnSomething ? new Spot(at, Up, false)
            : Onto(ground, at, near.Away, reach) ?? (!far.IsOnSomething ? null : Onto(ground, at, far.Away, reach));
    }

    private static Spot? Onto(ISurface ground, Double3 at, Double3 away, double reach)
    {
        return ground.Find(at.ToVector3(), away.ToVector3()) is { } found && ((Double3)found.Position - at).Length <= reach
            ? new Spot(found.Position, found.Direction, true)
            : null;
    }

    // The same number for the same seed and place, so the preview shows what will come.
    private static double Chance(int seed, int index, int which)
    {
        var x = ((ulong)(uint)seed << 32 | (uint)index) * 0x9E3779B97F4A7C15 + (ulong)which * 0xC2B2AE3D27D4EB4F;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EB;
        return ((x ^ (x >> 31)) >> 11) * (1.0 / (1UL << 53));
    }

    private static void Check(Stroke stroke)
    {
        var (brush, points) = (stroke.Brush, stroke.Points);
        if (brush.Prefab.Length == 0)
        {
            throw new LevelEditException("unknown_prefab", "The brush has no prefab.", "Choose the one that is painted.");
        }

        if (points.IsDefaultOrEmpty || points.Length > Stroke.MostPoints)
        {
            throw new LevelEditException("out_of_range", $"The stroke has {(points.IsDefault ? 0 : points.Length)} points.", $"It needs 1 to {Stroke.MostPoints}.");
        }

        if (points.Any(point => !float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z)))
        {
            throw new LevelEditException("out_of_range", "A point of the stroke is no place.");
        }

        Range("spacing", brush.Spacing, 0.01f, 1000);
        Range("width", brush.Width, 0, 1000);
        Range("chance", brush.Chance, 0, 1);

        static void Range(string name, float value, float min, float max)
        {
            if (!(value >= min && value <= max))
            {
                throw new LevelEditException("out_of_range", string.Create(CultureInfo.InvariantCulture, $"{name} is {value}."), string.Create(CultureInfo.InvariantCulture, $"Use {min} to {max}."));
            }
        }
    }

    private sealed record Known(ISurface Surface, long Revision, string Prefab);

    /// <param name="Away">From the surface; up where there is none.</param>
    private readonly record struct Spot(Double3 At, Double3 Away, bool IsOnSomething);

    /// <summary>Places that are at least this far apart.</summary>
    private sealed class Crowd(double least)
    {
        private readonly Dictionary<(long, long, long), List<Double3>> _cells = [];

        public bool TryAdd(Double3 at)
        {
            var (x, y, z) = ((long)Math.Floor(at.X / least), (long)Math.Floor(at.Y / least), (long)Math.Floor(at.Z / least));
            for (var i = 0; i < 27; i++)
            {
                if (_cells.TryGetValue((x + i % 3 - 1, y + i / 3 % 3 - 1, z + i / 9 - 1), out var others) && others.Any(other => (other - at).LengthSquared < least * least))
                {
                    return false;
                }
            }

            if (!_cells.TryGetValue((x, y, z), out var here))
            {
                _cells[(x, y, z)] = here = [];
            }

            here.Add(at);
            return true;
        }
    }
}
