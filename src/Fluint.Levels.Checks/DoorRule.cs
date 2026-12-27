//
// DoorRule.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Checks;

/// <remarks>
///     A doorway has no object of its own: it may be a hole in one wall or the space between three. What all have in
///     common is something flat overhead with a side to the left and right. So the search starts at every small face that
///     looks down and measures from there with straight lines.
/// </remarks>
public sealed class DoorRule(ILevelQueries queries) : ILevelRule
{
    // Less than this is a niche, a shelf or the space under a table; more depth is a corridor; a higher sill makes it a window.
    private const double SmallestHeight = 1.2, SmallestWidth = 0.4, LargestWidth = 4, LargestHeight = 5, LargestDepth = 1, HighestSill = 0.35;

    private const int Strips = 12;

    public string Name => "door";

    public string Description =>
        "Doorways that are too narrow or too low, or where something in it or right in front of it leaves less than min_width free. Door leaves do not count: solids of a class or with a last name that contains \"door\" or \"leaf\". " +
        "A doorway is an opening with a flat top and upright sides, at least 0.4 m wide and 1.2 m high, at most 1 m deep, that starts at most 0.35 m above the floor. " +
        "Not noticed: arches, openings without anything overhead or without a floor next to them, openings that a solid closes completely, and obstacles lower than 0.4 m.";

    public IReadOnlyList<LevelRuleSetting> Settings =>
    [
        new("min_width", 0.7, "Narrowest doorway, inside the frame, in metres."),
        new("min_height", 1.9, "Lowest doorway, in metres."),
        new("clearance", 0.5, "How much space there must be in front of and behind it, in metres.")
    ];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        var (minWidth, minHeight) = (context.Get("min_width"), context.Get("min_height"));
        var seen = new List<Doorway>();
        foreach (var solid in context.Solids.Where(solid => !solid.IsDoorLeaf()))
        {
            foreach (var face in solid.Solid.Faces)
            {
                if (solid.Pose.DirectionToWorld(solid.Solid.Normal(face)).Y > -0.999
                    || Measure(context, solid, solid.Solid.Corners(face).Select(solid.Pose.ToWorld).ToArray()) is not { } door
                    || seen.Exists(other => (other.Middle - door.Middle).Length < 0.3))
                {
                    continue;
                }

                seen.Add(door);
                var place = RuleHelpers.Rounded((door.Middle with { Y = door.Floor }).ToVector3());
                if (door.Width < minWidth - 5e-4)
                {
                    yield return new LevelFinding(RuleHelpers.Text($"The doorway in {solid.Name} is only {door.Width:0.##} m wide; {minWidth:0.##} m is the least."), [solid.Name], place);
                }

                if (door.Height < minHeight - 5e-4)
                {
                    yield return new LevelFinding(RuleHelpers.Text($"The doorway in {solid.Name} is only {door.Height:0.##} m high; {minHeight:0.##} m is the least."), [solid.Name], place);
                }

                var (free, blocking) = Blocking(context, door);
                if (blocking.Count > 0 && free < Math.Min(minWidth, door.Width) - door.Width / Strips)
                {
                    yield return new LevelFinding(RuleHelpers.Text($"The doorway in {solid.Name} is blocked by {RuleHelpers.List(blocking)}: about {free:0.#} m of its {door.Width:0.##} m is free."),
                        [solid.Name, .. blocking], place);
                }
            }
        }
    }

    private Doorway? Measure(LevelRuleContext context, LevelRuleSolid lintel, Double3[] corners)
    {
        // The two directions of the face, from its longest edge.
        var edges = corners.Select((corner, i) => corners[(i + 1) % corners.Length] - corner).ToList();
        var u = edges.MaxBy(edge => edge.LengthSquared).Normalized();
        var v = new Double3(-u.Z, 0, u.X);
        var (uMin, uMax) = (corners.Min(c => Double3.Dot(c, u)), corners.Max(c => Double3.Dot(c, u)));
        var (vMin, vMax) = (corners.Min(c => Double3.Dot(c, v)), corners.Max(c => Double3.Dot(c, v)));
        var middle = u * ((uMin + uMax) / 2) + v * ((vMin + vMax) / 2) + new Double3(0, corners[0].Y, 0);
        foreach (var (across, width, through, depth) in new[] { (u, uMax - uMin, v, vMax - vMin), (v, vMax - vMin, u, uMax - uMin) })
        {
            if (width is >= SmallestWidth and <= LargestWidth && depth <= LargestDepth
                                                             && Measure(context, lintel, middle, across, width, through, depth) is { } door)
            {
                return door;
            }
        }

        return null;
    }

    private Doorway? Measure(LevelRuleContext context, LevelRuleSolid lintel, Double3 top, Double3 across, double width, Double3 through, double depth)
    {
        var under = top - new Double3(0, 0.005, 0);
        if (context.SolidsIn(Around(under, under)).Any(solid => solid != lintel && !solid.IsDoorLeaf() && solid.Contains(under)))
        {
            return null; // Something is right below: a frame, whose own underside is looked at too, or the opening is filled.
        }

        // The floor beside the opening, on the lower side.
        var down = new Double3(0, -1, 0);
        var floors = new[] { -1, 1 }.SelectMany(side => Hits(context, under + through * (side * (depth / 2 + 0.15)), down, LargestHeight).Take(1))
            .Select(distance => under.Y - distance).ToList();
        if (floors.Count == 0)
        {
            return null;
        }

        var heights = Hits(context, under, down, LargestHeight).Select(distance => under.Y - distance)
            .Where(y => y > floors.Min() - 0.02 && y < floors.Min() + HighestSill).ToList();
        if (heights.Count == 0)
        {
            return null;
        }

        var floor = heights.Min();
        var height = top.Y - floor;
        if (height < SmallestHeight)
        {
            return null;
        }

        // A solid that fills the lower part from side to side is the wall below a window.
        var low = top with { Y = floor + HighestSill + 0.05 };
        if (context.SolidsIn(Around(low, low)).Any(solid => new[] { -0.45, 0, 0.45 }.All(part => solid.Contains(low + across * (width * part)))))
        {
            return null;
        }

        // Closed from side to side at the back: a bookcase against a wall is a niche, not a way through.
        var half = top with { Y = floor + height / 2 };
        if (new[] { -1, 1 }.Any(side => context.SolidsIn(Around(half + through * (side * (depth / 2 + 0.03)), half + through * (side * (depth / 2 + 0.03)))).Any(solid => new[] { -0.45, 0, 0.45 }.All(part =>
                solid.Contains(half + through * (side * (depth / 2 + 0.03)) + across * (width * part))))))
        {
            return null;
        }

        // Upright sides all the way up, no wider apart than the face above.
        var narrowest = double.PositiveInfinity;
        foreach (var part in new[] { 0.25, 0.5, 0.9 })
        {
            var from = top with { Y = floor + height * part };
            var (right, left) = (Hits(context, from, across, width).FirstOrDefault(-1), Hits(context, from, -across, width).FirstOrDefault(-1));
            if (right < 0 || left < 0 || right + left > width + 0.05)
            {
                return null;
            }

            narrowest = Math.Min(narrowest, right + left);
        }

        return narrowest < SmallestWidth ? null : new Doorway(top with { Y = floor + height / 2 }, across, through, narrowest, height, depth, floor);
    }

    /// <summary>What is in the way, and the width of the widest part that stays free.</summary>
    private (double Free, List<string> Names) Blocking(LevelRuleContext context, Doorway door)
    {
        // Looks through the opening from both sides, in upright strips next to each other, above what one can step over.
        var reach = door.Depth / 2 + context.Get("clearance");
        var names = new List<string>();
        var (free, widest) = (0, 0);
        for (var i = 0; i < Strips; i++)
        {
            var hit = false;
            for (var j = 0; j < 4; j++)
            {
                var point = door.Middle + door.Across * (door.Width * ((i + 0.5) / Strips - 0.5));
                point = point with { Y = door.Floor + 0.4 + (Math.Min(door.Height, 1.9) - 0.5) * j / 3 };
                foreach (var way in new[] { door.Through, -door.Through })
                {
                    foreach (var name in Along(context, point - way * reach, way, 2 * reach)
                                 .Where(found => !IsLeaf(context, found)).Select(found => found.Name))
                    {
                        hit = true;
                        if (!names.Contains(name))
                        {
                            names.Add(name);
                        }
                    }
                }
            }

            free = hit ? 0 : free + 1;
            widest = Math.Max(widest, free);
        }

        return (door.Width * widest / Strips, names);
    }

    private IEnumerable<double> Hits(LevelRuleContext context, Double3 from, Double3 direction, double distance)
    {
        return Along(context, from, direction, distance)
            .Where(hit => !IsLeaf(context, hit)).Select(hit => hit.Distance);
    }

    // Only what is near can be met. In a large level that is next to nothing of it.
    private IReadOnlyList<LevelRayHit> Along(LevelRuleContext context, Double3 from, Double3 direction, double distance)
    {
        return queries.Raycast(context.Document, context.ObjectsIn(Around(from, from + direction * distance)), from.ToVector3(), direction.ToVector3(), (float)distance);
    }

    private static LevelBounds Around(Double3 a, Double3 b)
    {
        const float margin = 0.01f; // More than rounding, and than what the ray allows.
        var box = LevelBounds.FromCorners(a.ToVector3(), b.ToVector3());
        return new LevelBounds(box.Min - new Vector3(margin, margin, margin), box.Max + new Vector3(margin, margin, margin));
    }

    private static bool IsLeaf(LevelRuleContext context, LevelRayHit hit)
    {
        return context.SolidOf(hit)?.IsDoorLeaf() == true;
    }

    private sealed record Doorway(Double3 Middle, Double3 Across, Double3 Through, double Width, double Height, double Depth, double Floor);
}
