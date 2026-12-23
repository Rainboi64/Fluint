//
// StairsRule.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Checks;

public sealed class StairsRule(ILevelQueries queries) : ILevelRule
{
    // Levels as found by looking: a flight has three steps or more that go up equally, and each starts where the last ends.
    private const double SmallestRise = 0.05, LargestRise = 0.6, SameRise = 0.01, LargestGap = 0.1, SmallestRun = 0.02;

    public string Name => "stairs";

    public string Description =>
        "Flights of three or more equal steps, made as one solid or as solids of one group or prefab: steps that are too high or too short, and too little space above them. " +
        "Measured in the middle of each step. Not noticed: ramps, ladders, steps of unequal height, the step from the floor to the first one, and whether the stairs lead anywhere.";

    public IReadOnlyList<LevelRuleSetting> Settings =>
    [
        new("max_rise", 0.22, "Highest step, in metres."),
        new("min_run", 0.2, "Shortest step from front to front, in metres."),
        new("min_headroom", 2, "Least space above a step, in metres.")
    ];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        // The steps of a flight belong together: they are one solid, or members of one group.
        var units = context.Solids.Select(solid => (Solid: solid, Treads: Treads(solid))).GroupBy(item => item.Treads.Count >= 3
            ? (object)(item.Solid.Entity, item.Solid.Name)
            : context.Document.GroupOf(item.Solid.Entity) is { } group ? (group, "group")
            : item.Solid.Prefab != null ? (item.Solid.Entity, "copy") : "none");
        foreach (var unit in units.Where(unit => unit.Key is not string))
        {
            foreach (var flight in Flights(unit.SelectMany(item => item.Treads).ToList()))
            {
                var names = context.Document.Names(flight.Select(tread => tread.Solid.Entity).Distinct().ToList());
                foreach (var finding in Check(context, flight, names))
                {
                    yield return finding;
                }
            }
        }
    }

    private IEnumerable<LevelFinding> Check(LevelRuleContext context, List<Tread> flight, List<string> names)
    {
        var (maxRise, minRun, minHeadroom) = (context.Get("max_rise"), context.Get("min_run"), context.Get("min_headroom"));
        var rise = (flight[^1].Middle.Y - flight[0].Middle.Y) / (flight.Count - 1);
        var run = flight.Zip(flight.Skip(1), (a, b) => ((b.Middle - a.Middle) with { Y = 0 }).Length).Min();
        var place = RuleHelpers.Rounded(flight[0].Middle.ToVector3());
        var name = RuleHelpers.List(names);
        if (rise > maxRise + 5e-4)
        {
            yield return new LevelFinding(RuleHelpers.Text($"{name}: each of the {flight.Count} steps is {rise:0.###} m high; {maxRise:0.###} m is the most."), names, place);
        }

        if (run < minRun - 5e-4)
        {
            yield return new LevelFinding(RuleHelpers.Text($"{name}: the steps are only {run:0.###} m long; {minRun:0.###} m is the least."), names, place);
        }

        (double Space, Tread Tread, string Over)? tightest = null;
        foreach (var tread in flight)
        {
            var above = queries.Raycast(context.Document, (tread.Middle + new Double3(0, 0.02, 0)).ToVector3(), new(0, 1, 0), (float)minHeadroom);
            if (above.Count > 0 && above[0].Distance + 0.02 is var space && space < minHeadroom - 5e-4 && !(tightest?.Space <= space))
            {
                tightest = (space, tread, above[0].Name);
            }
        }

        if (tightest is { } low)
        {
            yield return new LevelFinding(RuleHelpers.Text($"{name}: only {low.Space:0.##} m between a step and {low.Over} above it; {minHeadroom:0.##} m is the least."),
                [.. names, .. names.Contains(low.Over) ? [] : new[] { low.Over }], RuleHelpers.Rounded(low.Tread.Middle.ToVector3()));
        }
    }

    private static IEnumerable<List<Tread>> Flights(List<Tread> treads)
    {
        var left = treads.OrderBy(tread => tread.Middle.Y).ToList();
        while (left.Count >= 3)
        {
            var flight = new List<Tread> { left[0] };
            left.RemoveAt(0);
            var rise = 0.0;
            while (left.Where(next => Follows(flight[^1], next, rise)).MinBy(next => next.Middle.Y - flight[^1].Middle.Y) is { } next)
            {
                rise = rise == 0 ? next.Middle.Y - flight[0].Middle.Y : rise;
                flight.Add(next);
                left.Remove(next);
            }

            if (flight.Count >= 3)
            {
                yield return flight;
            }
        }
    }

    private static bool Follows(Tread tread, Tread next, double rise)
    {
        var step = next.Middle.Y - tread.Middle.Y;
        return step is > SmallestRise and < LargestRise && (rise == 0 || Math.Abs(step - rise) < SameRise)
                                                        && ((next.Middle - tread.Middle) with { Y = 0 }).Length > SmallestRun
                                                        && next.Min.X < tread.Max.X + LargestGap && tread.Min.X < next.Max.X + LargestGap
                                                        && next.Min.Z < tread.Max.Z + LargestGap && tread.Min.Z < next.Max.Z + LargestGap;
    }

    private static List<Tread> Treads(LevelRuleSolid solid)
    {
        var treads = new List<Tread>();
        foreach (var face in solid.Solid.Faces)
        {
            if (solid.Pose.DirectionToWorld(solid.Solid.Normal(face)).Y < 0.999)
            {
                continue;
            }

            var corners = solid.Solid.Corners(face).Select(solid.Pose.ToWorld).ToArray();
            treads.Add(new Tread(solid, Centroid(corners),
                new Double3(corners.Min(c => c.X), corners.Min(c => c.Y), corners.Min(c => c.Z)),
                new Double3(corners.Max(c => c.X), corners.Max(c => c.Y), corners.Max(c => c.Z))));
        }

        return treads;
    }

    // The centre of the area. The average of the corners would lie too far out on a round step, which has more of them there.
    private static Double3 Centroid(Double3[] corners)
    {
        var (sum, area) = (Double3.Zero, 0.0);
        for (var i = 1; i + 1 < corners.Length; i++)
        {
            var part = Double3.Cross(corners[i] - corners[0], corners[i + 1] - corners[0]).Y;
            sum += (corners[0] + corners[i] + corners[i + 1]) * (part / 3);
            area += part;
        }

        return Math.Abs(area) < 1e-9 ? PolygonMath.Center(corners) : sum / area;
    }

    private sealed record Tread(LevelRuleSolid Solid, Double3 Middle, Double3 Min, Double3 Max);
}
