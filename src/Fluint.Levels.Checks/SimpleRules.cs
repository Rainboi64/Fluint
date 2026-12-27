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
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;

namespace Fluint.Levels.Checks;

public sealed class OverlapRule(ILevelQueries queries) : ILevelRule
{
    // Triangles that are kept at one time. Each is some 250 bytes.
    private const int MostKept = 100_000;

    public string Name => "overlap";

    public string Description =>
        "Solids that share space, by exact volume, largest first. Touching is fine. Not noticed: solids with an open surface, because they have no inside, and a solid that overlaps itself.";

    public bool IsForNotes => true;

    public IReadOnlyList<LevelRuleSetting> Settings => [new("volume", 0.0001, "Ignore less than this, in cubic metres (0.0001 is a cube of 5 cm).")];

    public IEnumerable<LevelFinding?> Check(LevelRuleContext context)
    {
        var least = context.Get("volume");
        var found = new List<(double Volume, LevelFinding Finding)>();
        // A wall is compared with everything in it, so it is prepared once and not for each.
        var (placed, kept) = (new Dictionary<LevelRuleSolid, PlacedSolid>(ReferenceEqualityComparer.Instance), 0);
        foreach (var pair in context.Neighbours(0))
        {
            if (pair is not var (a, b))
            {
                yield return null;
                continue;
            }

            if (!a.Bounds.Overlaps(b.Bounds) || DuplicateRule.AreSame(a, b, 0.001))
            {
                continue;
            }

            if (kept > MostKept)
            {
                placed.Clear();
                kept = 0;
            }

            foreach (var solid in (LevelRuleSolid[])[a, b])
            {
                if (!placed.ContainsKey(solid))
                {
                    placed[solid] = queries.Place(solid.Solid, solid.Pose);
                    kept += placed[solid].Weight;
                    yield return null;
                }
            }

            if (queries.SharedVolume(placed[a], placed[b]) is { } volume && volume >= least && a.Bounds.Intersection(b.Bounds) is { } place)
            {
                found.Add((volume, new LevelFinding(RuleHelpers.Text($"{a.Name} and {b.Name} share {volume:0.####} m³."), [a.Name, b.Name],
                    RuleHelpers.Rounded(place.Center))
                {
                    Code = "overlap", IsOftenMeant = true, About = RuleHelpers.About(a.Id, b.Id),
                    // A zone that means something to the game is meant to have things in it.
                    Short = a.Role != null || b.Role != null ? null
                        : a.Id == b.Id ? new LocalText("problem.overlaps_itself", "The parts of {0} overlap.", Called(context, a.Entity))
                        : new LocalText("problem.overlap", "{0} and {1} overlap.", Called(context, a.Entity), Called(context, b.Entity))
                }));
            }

            yield return null;
        }

        foreach (var (_, finding) in found.OrderByDescending(item => item.Volume))
        {
            yield return finding;
        }
    }

    private static string Called(LevelRuleContext context, Entity entity)
    {
        return LocalText.Called(context.Document.NameOf(entity));
    }
}

public sealed class DuplicateRule : ILevelRule
{
    public string Name => "duplicate";

    public string Description =>
        "Two solids with the same box and volume, or two entities of the same class, in the same place. Not noticed: a copy that was moved, turned or changed a little; overlap reports those.";

    public bool IsForNotes => true;

    public IReadOnlyList<LevelRuleSetting> Settings => [new("distance", 0.001, "How far apart they may be and still count as the same place, in metres.")];

    public IEnumerable<LevelFinding?> Check(LevelRuleContext context)
    {
        var distance = context.Get("distance");
        var document = context.Document;
        var sameCopies = new HashSet<(Entity, Entity)>();
        foreach (var pair in context.Neighbours((float)distance))
        {
            if (pair is not var (a, b))
            {
                yield return null;
                continue;
            }

            if (AreSame(a, b, distance))
            {
                if (a.Prefab != null && a.Prefab == b.Prefab && document.PoseOf(a.Entity) == document.PoseOf(b.Entity))
                {
                    // Once for the two copies, not for everything in them.
                    if (sameCopies.Add((a.Entity, b.Entity)) && sameCopies.Add((b.Entity, a.Entity)))
                    {
                        var (first, second) = (document.NameOf(a.Entity), document.NameOf(b.Entity));
                        yield return new LevelFinding($"{first} and {second} are copies of \"{a.Prefab}\" in the same place.", [first, second], RuleHelpers.Rounded(document.PoseOf(a.Entity).Position)) { Code = "duplicate", About = [a.Id, b.Id], Short = Twice(a.Entity, b.Entity) };
                    }

                    continue;
                }

                yield return new LevelFinding($"{a.Name} and {b.Name} are the same solid in the same place.", [a.Name, b.Name], RuleHelpers.Rounded(a.Bounds.Center)) { Code = "duplicate", About = RuleHelpers.About(a.Id, b.Id), Short = Twice(a.Entity, b.Entity) };
            }
        }

        // Sorted, one needs to look only at those that are not further along than the distance.
        foreach (var kind in context.Points.GroupBy(point => point.Class).Where(kind => kind.Any(point => context.IsToCheck(point.Id))))
        {
            var points = kind.OrderBy(point => point.Position.X).ToArray();
            for (var i = 0; i < points.Length; i++)
            {
                for (var j = i + 1; j < points.Length && points[j].Position.X - points[i].Position.X <= distance; j++)
                {
                    var (first, second) = points[i].Id.CompareTo(points[j].Id) <= 0 ? (points[i], points[j]) : (points[j], points[i]);
                    if ((context.IsToCheck(first.Id) || context.IsToCheck(second.Id)) && (second.Position - first.Position).Length() <= distance && !sameCopies.Contains((first.Entity, second.Entity)))
                    {
                        yield return new LevelFinding($"{first.Name} and {second.Name} are both a {kind.Key} in the same place.", [first.Name, second.Name], RuleHelpers.Rounded(second.Position))
                        {
                            Code = "duplicate", About = RuleHelpers.About(first.Id, second.Id), Short = Twice(first.Entity, second.Entity)
                        };
                    }
                }
            }
        }

        LocalText Twice(Entity first, Entity second)
        {
            return first == second ? new LocalText("problem.same_parts", "Parts of {0} are in the same place.", LocalText.Called(document.NameOf(first)))
                : new LocalText("problem.duplicate", "{0} and {1} are the same, in the same place.", LocalText.Called(document.NameOf(first)), LocalText.Called(document.NameOf(second)));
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
        "Solids that nothing connects to the ground, together with what they touch. Any contact holds: a shelf on a wall does not float. What stands on ground does not float. " +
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
        // Everything in a copy of a prefab holds together: that lamp hangs from its cord.
        var parent = context.Solids.Select(solid => solid.Entity).Distinct().ToDictionary(entity => entity);
        foreach (var (a, b) in context.Neighbours((float)gap).OfType<(LevelRuleSolid, LevelRuleSolid)>())
        {
            var (first, second) = (Root(a.Entity), Root(b.Entity));
            if (first != second && queries.Compare(a.Solid, a.Pose, b.Solid, b.Pose).Gap <= gap)
            {
                parent[second] = first;
            }
        }

        var ground = (context.Find("ground") ?? context.Solids.Min(solid => solid.Bounds.Min.Y)) + gap;
        var document = context.Document;
        var grounds = document.Objects().Where(entity => !document.IsHidden(entity)).Select(document.GroundOf).OfType<HeightField>().ToList();
        return context.Solids.GroupBy(solid => Root(solid.Entity)).Where(cluster => cluster.All(solid => solid.Bounds.Min.Y > ground && !grounds.Exists(field => field.RangeIn(solid.Bounds)?.Most >= solid.Bounds.Min.Y - gap))).Select(cluster =>
        {
            var names = context.Document.Names(cluster.Select(solid => solid.Entity).Distinct().ToList());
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

    public bool IsForNotes => true;

    public IEnumerable<LevelFinding?> Check(LevelRuleContext context)
    {
        // All copies of a prefab share one shape, so what is wrong with it is said once.
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        // Each post of a fence is the same solid.
        var reports = new Dictionary<Solid, SolidReport>(ReferenceEqualityComparer.Instance);
        foreach (var solid in context.ToCheck.Where(solid => solid.Prefab == null || seen.Add(solid.Solid)))
        {
            if (!reports.TryGetValue(solid.Solid, out var report))
            {
                reports[solid.Solid] = report = queries.Validate(solid.Solid);
            }

            foreach (var problem in report.Problems)
            {
                yield return new LevelFinding($"{solid.Name}: {problem.Message}{(solid.Prefab == null ? "" : $" This is in \"{solid.Prefab}\", so other copies have it too.")}",
                    [solid.Name], RuleHelpers.Rounded(solid.Bounds.Center)) { Code = CodeOf(problem.Kind), About = [solid.Id], Short = ShortOf(context.Document, solid, problem.Kind) };
            }

            yield return null;
        }
    }

    private static string CodeOf(SolidProblemKind kind)
    {
        return kind switch
        {
            SolidProblemKind.Open => "open",
            SolidProblemKind.InsideOut or SolidProblemKind.InconsistentWinding => "inside_out",
            SolidProblemKind.NonManifold => "crowded_edge",
            SolidProblemKind.Degenerate => "no_area",
            SolidProblemKind.SelfCrossing => "crosses_itself",
            _ => ""
        };
    }

    // It is said where it can be repaired: in the prefab, or at the first of a repeat.
    private static LocalText? ShortOf(LevelDocument document, LevelRuleSolid solid, SolidProblemKind kind)
    {
        if (document.KindOf(solid.Entity) != LevelObjectKind.Solid)
        {
            return null;
        }

        var name = LocalText.Called(solid.Name);
        return kind switch
        {
            // A flag or a leaf is one thin side, and nothing is missing.
            SolidProblemKind.Open => IsSheet(solid.Solid) ? null : new LocalText("problem.open", "{0} is open: a side is missing.", name),
            SolidProblemKind.InsideOut => new LocalText("problem.inside_out", "{0} is inside out.", name),
            SolidProblemKind.InconsistentWinding => new LocalText("problem.partly_inside_out", "Some sides of {0} are inside out.", name),
            SolidProblemKind.NonManifold => new LocalText("problem.crowded_edge", "More than two sides of {0} meet at one edge.", name),
            SolidProblemKind.Degenerate => new LocalText("problem.no_area", "A side of {0} has no area.", name),
            SolidProblemKind.SelfCrossing => new LocalText("problem.crosses_itself", "A side of {0} crosses itself.", name),
            _ => null
        };
    }

    private static bool IsSheet(Solid solid)
    {
        var largest = solid.Faces.Select(solid.Corners).MaxBy(corners => PolygonMath.AreaVector(corners).LengthSquared)!;
        var plane = SolidPlane.FromPointNormal(largest[0], PolygonMath.AreaVector(largest).Normalized());
        return solid.Vertices.All(vertex => Math.Abs(plane.DistanceTo(vertex.Position)) < Solid.Tolerance * 10);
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
        return document.PrefabProblems().GroupBy(item => item.Problem, item => item.Copy).Select(group =>
        {
            var names = group.Select(document.NameOf).ToList();
            return new LevelFinding($"{RuleHelpers.List(names)}: {group.Key}", names, RuleHelpers.Rounded(document.PoseOf(group.First()).Position));
        });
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
