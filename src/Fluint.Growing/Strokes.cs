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
using Fluint.Layer.Playing;

namespace Fluint.Growing;

/// <summary>Works out where the things of a stroke are and what they grow on.</summary>
/// <param name="surfaces">The outside of what is there.</param>
/// <param name="calculator">Knows what a script takes. Null when no loaded module does.</param>
public sealed class Strokes(ISurfaces surfaces, IGrowthCalculator? calculator = null) : IStrokes
{
    // What a person clicks on and what is worked out here differ a little, because the screen uses floats.
    private const double Touching = 0.02;

    // Steeper than halfway, a wall has an up that people see.
    private const double Steep = 0.7071;

    private static readonly Double3 Up = new(0, 1, 0);

    private readonly ConditionalWeakTable<LevelDocument, Ground> _grounds = [];

    public ISurface SurfaceFor(LevelDocument document, string script)
    {
        return GroundOf(document, script).Surface;
    }

    public bool CanPaintOn(LevelDocument document, StableId thing, string script)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.Registry.TryGetEntity(thing, out var entity) && !document.IsHidden(entity) && document.KindOf(entity) switch
        {
            LevelObjectKind.Solid or LevelObjectKind.Copy or LevelObjectKind.Repeat or LevelObjectKind.Surface => true,
            LevelObjectKind.Living => document.Registry.TryGet<Grown>(entity, out var grown) && grown.Script != script,
            LevelObjectKind.Piece => document.GroupOf(entity) is { } whole && document.Registry.TryGet<Grown>(whole, out var from) && from.Script != script,
            _ => false
        };
    }

    public ImmutableArray<Planted> Plan(LevelDocument document, Stroke stroke)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(stroke);
        var brush = stroke.Brush;
        Check(stroke);
        var ground = stroke.On == null ? GroundOf(document, brush.Script) : new Ground(surfaces.Of(document, stroke.On, Pose.Identity).Surface, stroke.On, 0, "");
        var spots = stroke.Points.Select(point => Touch(ground, point, stroke.On == null ? Touching : double.PositiveInfinity)).ToList();
        var seed = stroke.Seed ?? document.Growths.NextSeed(brush.Script);
        if (brush.Kind != StrokeKind.Point)
        {
            return [Whole(ground, stroke, spots, seed)];
        }

        var things = Along(ground, brush, spots, seed);
        return things.Count > 0
            ? [.. things.Select((spot, i) => new Planted(PoseAt(spot.At, spot.Away, brush.Upright), GrownFrom.Point, OnOf(ground, [spot.Thing]), unchecked(seed + i)))]
            : throw new LevelEditException("nothing_painted", "There is nothing under this stroke that something could stand on.", "Draw it somewhere else.");
    }

    // ---------------------------------------------------------------------------------------------------------
    // What is there
    // ---------------------------------------------------------------------------------------------------------

    private Ground GroundOf(LevelDocument document, string script)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_grounds.TryGetValue(document, out var known) && known.Revision == document.ContentRevision && known.Script == script)
        {
            return known;
        }

        // What was changed by hand belongs to the object it is in, which brings it along.
        var things = document.Objects().Where(entity => document.KindOf(entity) != LevelObjectKind.Piece).Select(document.IdOf)
            .Where(id => CanPaintOn(document, id, script)).ToList();
        var made = new Ground(surfaces.Of(document, things, Pose.Identity).Surface, things, document.ContentRevision, script);
        _grounds.AddOrUpdate(document, made);
        return made;
    }

    private static Spot Touch(Ground ground, Vector3 point, double reach)
    {
        return ground.Surface.Find(point) is { } found && ((Double3)found.Position - point).Length <= reach
            ? new Spot(found.Position, found.Direction, found.Thing)
            : new Spot(point, Up, Spot.Nothing);
    }

    private static GrownOn OnOf(Ground ground, IEnumerable<int> things)
    {
        return new GrownOn([.. things.Where(thing => thing != Spot.Nothing).Distinct().Order().Select(thing => ground.Things[thing])]);
    }

    private static Pose PoseAt(Double3 at, Double3 away, bool isUpright)
    {
        // In quarters of a millimetre, like Surfaces does. A place between two of those could fall on the other side when both are moved,
        // and then the thing would grow again for nothing.
        var pose = Pose.At(new Double3(Round(at.X), Round(at.Y), Round(at.Z)).ToVector3());
        if (isUpright)
        {
            return pose;
        }

        // On a wall, what was north points up. So the same thing looks the same all around a tower.
        return Math.Abs(away.Y) < Steep ? pose with { Rotation = Pose.RotationFromAxes(away, Double3.Cross(Up, away)) } : pose.Upright(away);

        static double Round(double value)
        {
            return Math.Round(value / Surfaces.PlaceStep) * Surfaces.PlaceStep + 0.0;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Many things along a stroke
    // ---------------------------------------------------------------------------------------------------------

    private static List<Spot> Along(Ground ground, Brush brush, List<Spot> spots, int seed)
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
            throw new LevelEditException("too_many", $"This stroke would make {rows * steps} things, and {Stroke.MostThings} is the most.", "Put them further apart, or draw several strokes.");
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
                    if (middle.Thing == Spot.Nothing)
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
    private static Spot? Between(Ground ground, Spot from, Spot to, double ratio, double reach)
    {
        var at = from.At + (to.At - from.At) * ratio;
        var (near, far) = ratio < 0.5 ? (from, to) : (to, from);
        return near.Thing == Spot.Nothing ? new Spot(at, Up, Spot.Nothing)
            : Onto(ground, at, near.Away, reach) ?? (far.Thing == Spot.Nothing ? null : Onto(ground, at, far.Away, reach));
    }

    private static Spot? Onto(Ground ground, Double3 at, Double3 away, double reach)
    {
        return ground.Surface.Find(at.ToVector3(), away.ToVector3()) is { } found && ((Double3)found.Position - at).Length <= reach
            ? new Spot(found.Position, found.Direction, found.Thing)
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

    // ---------------------------------------------------------------------------------------------------------
    // One thing for the whole stroke
    // ---------------------------------------------------------------------------------------------------------

    private static Planted Whole(Ground ground, Stroke stroke, List<Spot> spots, int seed)
    {
        var isLine = stroke.Brush.Kind == StrokeKind.Line;
        var touched = spots.Select(spot => spot.Thing).ToHashSet();
        var away = spots.Where(spot => spot.Thing != Spot.Nothing).Aggregate(Double3.Zero, (sum, spot) => sum + spot.Away).Normalized();
        away = away != Double3.Zero ? away : spots[0].Away;

        // Also what it only passes over between two points.
        for (var i = 0; i + (isLine ? 1 : 0) < spots.Count; i++)
        {
            var (from, to) = (spots[i], spots[(i + 1) % spots.Count]);
            var parts = Math.Clamp((int)((to.At - from.At).Length / 0.25), 1, 64);
            for (var k = 1; k < parts; k++)
            {
                touched.Add(Between(ground, from, to, (double)k / parts, Math.Max((to.At - from.At).Length, 1))?.Thing ?? Spot.Nothing);
            }
        }

        // An area on a wall has no inside when it is seen from above, so there it leans in any case.
        var isUpright = stroke.Brush.Upright && (isLine || Math.Abs(away.Y) > 0.2);
        var middle = isLine ? spots[0].At : spots.Aggregate(Double3.Zero, (sum, spot) => sum + spot.At) * (1.0 / spots.Count);
        var origin = isLine || touched.All(thing => thing == Spot.Nothing) ? middle : Onto(ground, middle, away, 1)?.At ?? middle;
        var pose = PoseAt(origin, away, isUpright);
        var points = spots.Select(spot => pose.ToLocal(spot.At)).ToList();
        if (isLine ? !points.Any(point => (point - points[0]).Length > 0.01) : AreaOf(points) < 1e-4)
        {
            throw new LevelEditException("too_small", isLine ? "The line has no length." : "The area has no inside.", "Draw it larger.");
        }

        return new Planted(pose, new GrownFrom([.. points.Select(point => point.ToVector3())], stroke.Brush.Kind == StrokeKind.Volume ? stroke.Height : 0, isLine), OnOf(ground, touched), seed);
    }

    // Seen along its own up, which is how scripts look at it.
    private static double AreaOf(List<Double3> points)
    {
        var sum = 0.0;
        for (var i = 0; i < points.Count; i++)
        {
            var (a, b) = (points[i], points[(i + 1) % points.Count]);
            sum += a.X * b.Z - b.X * a.Z;
        }

        return Math.Abs(sum) / 2;
    }

    private void Check(Stroke stroke)
    {
        var (brush, points) = (stroke.Brush, stroke.Points);
        if (brush.Script.Length == 0)
        {
            throw new LevelEditException("unknown_script", "The brush has no script.", "Choose the one that grows what is painted.");
        }

        if (calculator == null)
        {
            throw new LevelEditException("nothing_grows", "Nothing can grow, because the module that lets scripts grow is not loaded.");
        }

        var takes = calculator.TakesOf(brush.Script);
        if (!takes.Contains(brush.Kind))
        {
            throw new LevelEditException("script_takes", $"\"{brush.Script}\" does not take {Named(brush.Kind)}.", $"It takes {string.Join(" or ", takes.Select(Named))}.");
        }

        var most = brush.Kind == StrokeKind.Point ? Stroke.MostPoints : GrownFrom.MostPoints;
        var least = brush.Kind switch { StrokeKind.Point => 1, StrokeKind.Line => 2, _ => 3 };
        if (points.IsDefault || points.Length < least || points.Length > most)
        {
            throw new LevelEditException("out_of_range", $"The stroke has {(points.IsDefault ? 0 : points.Length)} points.", $"For {Named(brush.Kind)} it needs {least} to {most}.");
        }

        if (points.Any(point => !float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z)))
        {
            throw new LevelEditException("out_of_range", "A point of the stroke is no place.");
        }

        Range("spacing", brush.Spacing, 0.01f, 1000);
        Range("width", brush.Width, 0, 1000);
        Range("chance", brush.Chance, 0, 1);
        if (brush.Kind == StrokeKind.Volume)
        {
            Range("height", stroke.Height, 0.001f, LevelPrefabs.LargestFactor);
        }

        static void Range(string name, float value, float min, float max)
        {
            if (!(value >= min && value <= max))
            {
                throw new LevelEditException("out_of_range", string.Create(CultureInfo.InvariantCulture, $"{name} is {value}."), string.Create(CultureInfo.InvariantCulture, $"Use {min} to {max}."));
            }
        }
    }

    private static string Named(StrokeKind kind)
    {
        return kind switch
        {
            StrokeKind.Point => "a point",
            StrokeKind.Line => "a line",
            StrokeKind.Area => "an area",
            _ => "an area with a height"
        };
    }

    private sealed record Ground(ISurface Surface, IReadOnlyList<StableId> Things, long Revision, string Script);

    /// <param name="Away">From the surface; up where there is none.</param>
    /// <param name="Thing">Its place in the list of what is there.</param>
    private readonly record struct Spot(Double3 At, Double3 Away, int Thing)
    {
        public const int Nothing = -1;
    }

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
