//
// SimpleRules.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Playing;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;

namespace Fluint.Levels.Checks;

public sealed class OverlapRule(ILevelQueries queries) : ILevelRule
{
    public string Name => "overlap";

    public string Description =>
        "Solids that share space, by exact volume, largest first. Touching is fine. Something living is reported once, with how many of its pieces overlap, and never for pieces of its own. Not noticed: solids with an open surface, because they have no inside, and a solid that overlaps itself.";

    public IReadOnlyList<LevelRuleSetting> Settings => [new("volume", 0.0001, "Ignore less than this, in cubic metres (0.0001 is a cube of 5 cm).")];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        var least = context.Get("volume");
        var found = new List<(double Volume, LevelFinding Finding)>();
        var living = new Dictionary<Entity, Tangle>();
        foreach (var (a, b) in context.Neighbours(0))
        {
            if (!a.Bounds.Overlaps(b.Bounds) || DuplicateRule.AreSame(a, b, 0.001))
            {
                continue;
            }

            var relation = queries.Compare(a.Solid, a.Pose, b.Solid, b.Pose);
            if (relation is { Relation: SolidRelation.Overlapping, OverlapVolume: { } volume, OverlapBounds: { } place } && volume >= least)
            {
                // Of two living things the older one is reported.
                var (mine, other) = !IsAlive(a) || (IsAlive(b) && context.Document.IdOf(b.Whole).CompareTo(context.Document.IdOf(a.Whole)) < 0) ? (b, a) : (a, b);
                if (IsAlive(mine))
                {
                    if (!living.TryGetValue(mine.Whole, out var tangle))
                    {
                        living.Add(mine.Whole, tangle = new Tangle());
                    }

                    tangle.Add(mine, other, volume, place.Center);
                    continue;
                }

                found.Add((volume, new LevelFinding(RuleHelpers.Text($"{a.Name} and {b.Name} share {volume:0.####} m³."), [a.Name, b.Name],
                    RuleHelpers.Rounded(place.Center))));
            }
        }

        foreach (var (thing, tangle) in living)
        {
            var name = context.Document.NameOf(thing);
            var others = context.Document.Names(tangle.Others);
            found.Add((tangle.Most, new LevelFinding(RuleHelpers.Text(
                    $"{name} grows into {RuleHelpers.List(others)}: {tangle.Pieces.Count} of its pieces {(tangle.Pieces.Count == 1 ? "shares" : "share")} space with {(others.Count == 1 ? "it" : "them")}, at most {tangle.Most:0.####} m³ at one place."),
                [name, .. others], RuleHelpers.Rounded(tangle.Place))));
        }

        return found.OrderByDescending(item => item.Volume).Select(item => item.Finding);

        bool IsAlive(LevelRuleSolid solid)
        {
            return context.Document.Registry.Has<Grown>(solid.Whole);
        }
    }

    // All that one living thing overlaps.
    private sealed class Tangle
    {
        public HashSet<string> Pieces { get; } = [];

        public List<Entity> Others { get; } = [];

        public double Most { get; private set; }

        public Vector3 Place { get; private set; }

        public void Add(LevelRuleSolid piece, LevelRuleSolid other, double volume, Vector3 place)
        {
            Pieces.Add(piece.Name);
            if (!Others.Contains(other.Whole))
            {
                Others.Add(other.Whole);
            }

            if (volume > Most)
            {
                (Most, Place) = (volume, place);
            }
        }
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
        var document = context.Document;
        var sameCopies = new HashSet<(Entity, Entity)>();
        foreach (var (a, b) in context.Neighbours((float)distance))
        {
            if (AreSame(a, b, distance))
            {
                if (a.Prefab != null && a.Prefab == b.Prefab && document.PoseOf(a.Entity) == document.PoseOf(b.Entity))
                {
                    // Once for the two copies, not for everything in them.
                    if (sameCopies.Add((a.Entity, b.Entity)) && sameCopies.Add((b.Entity, a.Entity)))
                    {
                        var (first, second) = (document.NameOf(a.Entity), document.NameOf(b.Entity));
                        yield return new LevelFinding($"{first} and {second} are copies of \"{a.Prefab}\" in the same place.", [first, second], RuleHelpers.Rounded(document.PoseOf(a.Entity).Position));
                    }

                    continue;
                }

                yield return new LevelFinding($"{a.Name} and {b.Name} are the same solid in the same place.", [a.Name, b.Name], RuleHelpers.Rounded(a.Bounds.Center));
            }
        }

        var entities = context.Points;
        for (var i = 0; i < entities.Count; i++)
        {
            foreach (var other in entities.Skip(i + 1).Where(other => other.Class == entities[i].Class && !sameCopies.Contains((entities[i].Entity, other.Entity)) && (other.Position - entities[i].Position).Length() <= distance))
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
        "Solids that nothing connects to the ground, together with what they touch. Any contact holds: a shelf on a wall does not float. A surface is ground too. " +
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
        // Everything in a copy of a prefab or in something living holds together: that lamp hangs from its cord.
        var parent = context.Solids.Select(solid => solid.Whole).Distinct().ToDictionary(entity => entity);
        foreach (var (a, b) in context.Neighbours((float)gap))
        {
            var (first, second) = (Root(a.Whole), Root(b.Whole));
            if (first != second && queries.Compare(a.Solid, a.Pose, b.Solid, b.Pose).Gap <= gap)
            {
                parent[second] = first;
            }
        }

        var ground = (context.Find("ground") ?? context.Solids.Min(solid => solid.Bounds.Min.Y)) + gap;
        var document = context.Document;
        var surfaces = document.Objects().Where(entity => document.KindOf(entity) == LevelObjectKind.Surface && !document.IsHidden(entity)).Select(document.Values.SurfaceOf).OfType<HeightField>().ToList();
        return context.Solids.GroupBy(solid => Root(solid.Whole)).Where(cluster => cluster.All(solid => solid.Bounds.Min.Y > ground && !surfaces.Exists(surface => surface.RangeIn(solid.Bounds)?.Most >= solid.Bounds.Min.Y - gap))).Select(cluster =>
        {
            var names = context.Document.Names(cluster.Select(solid => solid.Whole).Distinct().ToList());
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
        var depth = context.Get("depth");
        Double3[] around = [new(depth, 0, 0), new(-depth, 0, 0), new(0, depth, 0), new(0, -depth, 0), new(0, 0, depth), new(0, 0, -depth)];
        foreach (var item in context.Points)
        {
            Double3 point = item.Position;
            foreach (var solid in context.Solids.Where(solid => solid.Role == null && solid.Solid.Topology.IsClosed && around.All(offset => solid.Contains(point + offset))))
            {
                yield return new LevelFinding($"{item.Name} is inside {solid.Name}.", [item.Name, solid.Name], RuleHelpers.Rounded(item.Position));
            }
        }
    }
}

public sealed class GeometryRule(ILevelQueries queries) : ILevelRule
{
    public string Name => "geometry";

    public string Description =>
        "Solids with a broken surface: holes in it, edges with more than two faces, faces that look inwards, have no area or cross themselves. " +
        "Not noticed: faces of one solid that go through each other.";

    public IReadOnlyList<LevelRuleSetting> Settings => [];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        // All copies of a prefab share one shape, so what is wrong with it is said once.
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        // What a script grows is made of simple blocks, which are never wrong.
        return context.Solids.Where(solid => solid.Prefab == null || (!ScriptFiles.IsScript(solid.Prefab) && seen.Add(solid.Solid))).SelectMany(solid => queries.Validate(solid.Solid).Problems.Select(problem =>
            new LevelFinding($"{solid.Name}: {problem.Message}{(solid.Prefab == null ? "" : $" This is in \"{solid.Prefab}\", so other copies have it too.")}",
                [solid.Name], RuleHelpers.Rounded(solid.Bounds.Center))));
    }
}

public sealed class PrefabRule : ILevelRule
{
    public string Name => "prefab";

    public string Description =>
        "Copies of prefabs that cannot be shown, or not all of it, because a file is missing, damaged, contains itself or is too large. Nothing is lost: they come back when the file does. " +
        "Not noticed: whether a prefab that can be shown is the one that was meant.";

    public IReadOnlyList<LevelRuleSetting> Settings => [];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        // Three hundred copies of a missing door are one problem, not three hundred.
        var document = context.Document;
        return document.PrefabProblems().Where(item => !document.Registry.Has<Grown>(item.Copy)).GroupBy(item => item.Problem, item => item.Copy).Select(group =>
        {
            var names = group.Select(document.NameOf).ToList();
            return new LevelFinding($"{RuleHelpers.List(names)}: {group.Key}", names, RuleHelpers.Rounded(document.PoseOf(group.First()).Position));
        });
    }
}

public sealed class LivingRule : ILevelRule
{
    public string Name => "living";

    public string Description =>
        "Living objects that could not grow, because their script is missing, damaged, never ends or grows too much, and changes made by hand to pieces that do not grow any more, and what grew on something that was deleted. " +
        "Nothing is lost: both come back when the script or the setting does. Not noticed: whether it has grown into what was meant.";

    public IReadOnlyList<LevelRuleSetting> Settings => [];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        var document = context.Document;
        foreach (var group in document.PrefabProblems().Where(item => document.Registry.Has<Grown>(item.Copy)).GroupBy(item => item.Problem, item => item.Copy))
        {
            var names = group.Select(document.NameOf).ToList();
            yield return new LevelFinding($"{RuleHelpers.List(names)}: {group.Key}", names, RuleHelpers.Rounded(document.PoseOf(group.First()).Position));
        }

        foreach (var entity in document.Objects().Where(document.Registry.Has<Grown>))
        {
            foreach (var text in new[] { document.Growths.LostText(entity), document.Growths.GoneText(entity) }.OfType<string>())
            {
                yield return new LevelFinding(text, [document.NameOf(entity)], RuleHelpers.Rounded(document.PoseOf(entity).Position));
            }
        }
    }
}

/// <param name="materials">Null when no loaded module reads them: then there is nothing to find.</param>
/// <param name="images">The same for their images.</param>
/// <param name="scripts">The same for their scripts.</param>
public sealed class MaterialRule(IMaterials? materials = null, IMaterialImages? images = null, IMaterialScripts? scripts = null) : ILevelRule
{
    public string Name => "material";

    public string Description =>
        "Materials whose file is damaged, has a value that is not allowed, whose image is not there or cannot be read, or whose script has a mistake. Until it is corrected they show their colour. " +
        "Not noticed: a material that has no file at all, because it does not need one.";

    public IReadOnlyList<LevelRuleSetting> Settings => [];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        foreach (var material in materials?.All ?? [])
        {
            if (material is { Problems.Count: 0, Script: null, Surface: { Image: null, Normal: null } })
            {
                continue;
            }

            var users = context.Solids.Where(solid => solid.Solid.Faces.Any(face => face.Material == material.Name)).ToList();
            var problems = users.Count == 0 ? [] : material.Problems.ToList();
            foreach (var kind in users.Count > 0 ? Enum.GetValues<MaterialImageKind>() : [])
            {
                if (images?.Load(material.Name, kind) is { Pixels: null, Problem: { } problem } image && !problems.Any(other => other.Contains(image.Name)))
                {
                    problems.Add(problem);
                }
            }

            problems.AddRange((users.Count > 0 && material.Script != null ? scripts?.ProblemsOf(material.Name) ?? [] : []).Where(problem => problem.IsError)
                .Select(problem => $"\"{material.Script}\"{(problem.Box.Length > 0 ? $", box \"{problem.Box}\"" : "")}: {problem.Message}"));
            if (problems.Count > 0)
            {
                yield return new LevelFinding(string.Join(" ", problems), [.. users.Select(solid => solid.Name).Distinct()], RuleHelpers.Rounded(users[0].Bounds.Center));
            }
        }
    }
}
