//
// GearCheck.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>
///     Whether the gears look like what their joint says. The machine turns in the exact ratio in any case, but the teeth would run through each
///     other.
/// </summary>
internal static class GearCheck
{
    public static IEnumerable<MachineProblem> Look(LevelDocument document, MachinePlan plan, IRoundEdges edges)
    {
        if (!plan.Joints.Exists(joint => joint.Rule is Gears))
        {
            yield break;
        }

        // Once for all gears, because asking the level for the members of a group looks at every object.
        var members = document.Objects().Select(entity => (Entity: entity, Group: document.GroupOf(entity))).Where(one => one.Group != null).ToLookup(one => one.Group!.Value, one => one.Entity);
        foreach (var joint in plan.Joints)
        {
            if (joint.Rule is not Gears || !document.Registry.TryGet<GearPair>(joint.Entity, out var pair))
            {
                continue;
            }

            Double3 center = joint.Pose.Position;
            var (axis, line) = (joint.Pose.DirectionToWorld(new Double3(0, 1, 0)).Normalized(), joint.Pose.DirectionToWorld(pair.Other));
            var (own, other) = (TeethOf(document, members, edges, joint.Joint.Part, center, axis, pair.Teeth), TeethOf(document, members, edges, joint.Joint.On, center + line, axis, pair.OnTeeth));
            foreach (var (teeth, wanted, name) in new[] { (own, pair.Teeth, joint.PartName), (other, pair.OnTeeth, joint.OnName) })
            {
                if (teeth is { } found && found.Count != wanted)
                {
                    yield return new MachineProblem("gear_teeth", $"{name} has {found.Count} teeth, but {joint.Name} counts with {wanted}.", [joint.Id]);
                }
            }

            if (own is not { } first || other is not { } second || first.Count != pair.Teeth || second.Count != pair.OnTeeth)
            {
                continue;
            }

            // Teeth meet about halfway up. The others in the ring are around it, not beside it.
            var (small, large) = ((first.Least + first.Most) / 2, (second.Least + second.Most) / 2);
            var (needed, distance) = (pair.Inside ? large - small : large + small, Double3.Cross(line, axis).Length);
            var height = Math.Max(first.Most - first.Least, second.Most - second.Least);
            if (Math.Abs(needed - distance) > height * 0.3)
            {
                yield return new MachineProblem("gears_apart", string.Create(CultureInfo.InvariantCulture,
                    $"The middles of {joint.PartName} and {joint.OnName} are {distance:0.###} m apart, but gears of this size with {pair.Teeth} and {pair.OnTeeth} teeth need about {needed:0.###} m."), [joint.Id]);
            }
            else if (Math.Abs(small / pair.Teeth - large / pair.OnTeeth) > height * 0.3 / Math.Max(pair.Teeth, pair.OnTeeth))
            {
                yield return new MachineProblem("gears_apart", string.Create(CultureInfo.InvariantCulture,
                    $"The teeth of {joint.PartName} and {joint.OnName} are not the same size, so {pair.Teeth} and {pair.OnTeeth} teeth cannot run on each other."), [joint.Id]);
            }
        }
    }

    // In a group with several things, the one that has as many teeth as the joint says.
    private static ToothedEdge? TeethOf(LevelDocument document, ILookup<Entity, Entity> members, IRoundEdges edges, StableId id, Double3 center, Double3 axis, int wanted)
    {
        if (!document.Registry.TryGetEntity(id, out var entity))
        {
            return null;
        }

        var inside = new List<Entity> { entity };
        for (var i = 0; i < inside.Count; i++)
        {
            inside.AddRange(members[inside[i]].Except(inside));
        }

        var found = inside.SelectMany(one => document.PiecesOf(one)).Where(piece => !piece.IsPoint && piece.Box == null)
            .Select(piece => edges.TeethOf(piece.Solid!, piece.Pose, center, axis)).OfType<ToothedEdge>().ToList();
        return found.Exists(teeth => teeth.Count == wanted) ? found.Find(teeth => teeth.Count == wanted) : found.Count == 1 ? found[0] : null;
    }
}
