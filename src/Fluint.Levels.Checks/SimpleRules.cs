//
// SimpleRules.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Checks;

public sealed class OverlapRule(ILevelQueries queries) : ILevelRule
{
    public string Name => "overlap";

    public string Description =>
        "Solids that share space, by exact volume, largest first. Touching is fine. Not noticed: solids with an open surface, because they have no inside, and a solid that overlaps itself.";

    public IReadOnlyList<LevelRuleSetting> Settings => [new("volume", 0.0001, "Ignore less than this, in cubic metres (0.0001 is a cube of 5 cm).")];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        var least = context.Get("volume");
        var found = new List<(double Volume, LevelFinding Finding)>();
        foreach (var (a, b) in context.Neighbours(0))
        {
            if (!a.Bounds.Overlaps(b.Bounds) || DuplicateRule.AreSame(a, b, 0.001))
            {
                continue;
            }

            var relation = queries.Compare(context.Document, a.Entity, b.Entity);
            if (relation is { Relation: SolidRelation.Overlapping, OverlapVolume: { } volume, OverlapBounds: { } place } && volume >= least)
            {
                found.Add((volume, new LevelFinding(RuleHelpers.Text($"{a.Name} and {b.Name} share {volume:0.####} m³."), [a.Name, b.Name],
                    RuleHelpers.Rounded(place.Center))));
            }
        }

        return found.OrderByDescending(item => item.Volume).Select(item => item.Finding);
    }
}

public sealed class DuplicateRule : ILevelRule
{
    public string Name => "duplicate";

    public string Description =>
        "Two solids with the same box and volume, or two entities of the same class, in the same place. Not noticed: a copy that was moved, turned or changed a little; overlap reports those.";

    public IReadOnlyList<LevelRuleSetting> Settings => [new("distance", 0.001, "How far apart they may be and still count as the same place, in metres.")];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        var distance = context.Get("distance");
        foreach (var (a, b) in context.Neighbours((float)distance))
        {
            if (AreSame(a, b, distance))
            {
                yield return new LevelFinding($"{a.Name} and {b.Name} are the same solid in the same place.", [a.Name, b.Name], RuleHelpers.Rounded(a.Bounds.Center));
            }
        }

        var document = context.Document;
        var entities = document.Objects().Where(entity => document.KindOf(entity) == LevelObjectKind.Entity && !document.IsHidden(entity))
            .Select(entity => (Name: document.NameOf(entity), Class: document.Registry.TryGet<EntityClass>(entity, out var data) ? data.ClassName : "", document.PoseOf(entity).Position)).ToList();
        for (var i = 0; i < entities.Count; i++)
        {
            foreach (var other in entities.Skip(i + 1).Where(other => other.Class == entities[i].Class && (other.Position - entities[i].Position).Length() <= distance))
            {
                yield return new LevelFinding($"{entities[i].Name} and {other.Name} are both a {other.Class} in the same place.", [entities[i].Name, other.Name],
                    RuleHelpers.Rounded(other.Position));
            }
        }
    }

    public static bool AreSame(LevelRuleSolid a, LevelRuleSolid b, double distance)
    {
        if ((a.Bounds.Min - b.Bounds.Min).Length() > distance || (a.Bounds.Max - b.Bounds.Max).Length() > distance)
        {
            return false;
        }

        var (first, second) = (Math.Abs(a.Solid.SignedVolume()), Math.Abs(b.Solid.SignedVolume()));
        return Math.Abs(first - second) <= Math.Max(first, second) * 0.01;
    }
}

public sealed class FloatingRule(ILevelQueries queries) : ILevelRule
{
    public string Name => "floating";

    public string Description =>
        "Solids that nothing connects to the ground, together with what they touch. Any contact holds: a shelf on a wall does not float. " +
        "Not noticed: whether something would really stay up, and loose pieces inside one solid.";

    public IReadOnlyList<LevelRuleSetting> Settings =>
    [
        new("gap", 0.01, "Solids up to this far apart count as touching, in metres."),
        new("ground", null, "What reaches down to this height (y) stands on the ground. The lowest point of the level when not set.")
    ];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        if (context.Solids.Count == 0)
        {
            return [];
        }

        // Join everything that touches; each solid points to another one of its cluster, or to itself.
        var gap = context.Get("gap");
        var parent = context.Solids.ToDictionary(solid => solid.Entity, solid => solid.Entity);
        foreach (var (a, b) in context.Neighbours((float)gap))
        {
            var (first, second) = (Root(a.Entity), Root(b.Entity));
            if (first != second && queries.Compare(context.Document, a.Entity, b.Entity).Gap <= gap)
            {
                parent[second] = first;
            }
        }

        var ground = (context.Find("ground") ?? context.Solids.Min(solid => solid.Bounds.Min.Y)) + gap;
        return context.Solids.GroupBy(solid => Root(solid.Entity)).Where(cluster => cluster.All(solid => solid.Bounds.Min.Y > ground)).Select(cluster =>
        {
            var names = context.Document.Names(cluster.Select(solid => solid.Entity).ToList());
            var box = cluster.Select(solid => solid.Bounds).Aggregate((a, b) => a.Union(b));
            return new LevelFinding(RuleHelpers.Text($"{RuleHelpers.List(names)} {(names.Count > 1 ? "touch" : "touches")} nothing that stands on the ground; the lowest point is at {box.Min.Y:0.##} m."),
                names, RuleHelpers.Rounded(box.Center with { Y = box.Min.Y }));
        });

        Entity Root(Entity entity)
        {
            while (parent[entity] != entity)
            {
                entity = parent[entity] = parent[parent[entity]];
            }

            return entity;
        }
    }
}

public sealed class EntityRule : ILevelRule
{
    public string Name => "entity";

    public string Description =>
        "Entities whose point is inside a solid, where a lamp gives no light and a player is stuck. " +
        "Not noticed: whether there is enough room around the point. Solids with a class of their own, such as triggers, are allowed.";

    public IReadOnlyList<LevelRuleSetting> Settings => [new("depth", 0.01, "Report only from this far below the surface, in metres.")];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        var document = context.Document;
        var depth = context.Get("depth");
        Double3[] around = [new(depth, 0, 0), new(-depth, 0, 0), new(0, depth, 0), new(0, -depth, 0), new(0, 0, depth), new(0, 0, -depth)];
        foreach (var entity in document.Objects().Where(entity => document.KindOf(entity) == LevelObjectKind.Entity && !document.IsHidden(entity)))
        {
            Double3 point = document.PoseOf(entity).Position;
            foreach (var solid in context.Solids.Where(solid => !document.Registry.TryGet<EntityClass>(solid.Entity, out _)
                                                                && solid.Solid.Topology.IsClosed && around.All(offset => solid.Contains(point + offset))))
            {
                yield return new LevelFinding($"{document.NameOf(entity)} is inside {solid.Name}.", [document.NameOf(entity), solid.Name], RuleHelpers.Rounded(point.ToVector3()));
            }
        }
    }
}

public sealed class GeometryRule(ILevelQueries queries) : ILevelRule
{
    public string Name => "geometry";

    public string Description =>
        "Solids with a broken surface: holes in it, edges with more than two faces, faces that look inwards, are not flat, have no area or cross themselves. " +
        "Not noticed: faces of one solid that go through each other.";

    public IReadOnlyList<LevelRuleSetting> Settings => [];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        return context.Solids.SelectMany(solid => queries.Validate(solid.Solid).Problems.Select(problem =>
            new LevelFinding($"{solid.Name}: {problem.Message}", [solid.Name], RuleHelpers.Rounded(solid.Bounds.Center))));
    }
}
