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
using Fluint.Layer.Localization;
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
            foreach (var (teeth, wanted, name, gear) in new[] { (own, pair.Teeth, joint.PartName, joint.Joint.Part), (other, pair.OnTeeth, joint.OnName, joint.Joint.On) })
            {
                if (teeth is { } found && found.Count != wanted)
                {
                    yield return new MachineProblem("gear_teeth", $"{name} has {found.Count} teeth, but {joint.Name} counts with {wanted}.", [joint.Id])
                    {
                        Part = gear, Measured = new Dictionary<string, double> { ["teeth"] = found.Count },
                        Short = Says.That("gear_teeth", "{0} turns at the wrong speed.", LocalText.Called(name)),
                        Reason = Says.That("gear_teeth.why", "It has {0} teeth, but {1} counts with {2}.", $"{found.Count}", LocalText.Called(joint.Name), $"{wanted}")
                    };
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
                    $"The middles of {joint.PartName} and {joint.OnName} are {distance:0.###} m apart, but gears of this size with {pair.Teeth} and {pair.OnTeeth} teeth need about {needed:0.###} m."), [joint.Id])
                {
                    Part = joint.Joint.Part, Measured = new Dictionary<string, double> { ["distance"] = distance, ["needed"] = needed },
                    // In a ring it is the other way round: there the small one has to go away from the middle to reach it.
                    Short = distance > needed == !pair.Inside ? Says.That("gears_apart", "{0} and {1} do not reach each other.", LocalText.Called(joint.PartName), LocalText.Called(joint.OnName))
                        : Says.That("gears_inside", "{0} and {1} are inside each other.", LocalText.Called(joint.PartName), LocalText.Called(joint.OnName)),
                    Reason = distance > needed == !pair.Inside ? Says.That("gears_apart.why", "They are {0} too far apart.", Says.Length(Math.Abs(needed - distance)))
                        : Says.That("gears_inside.why", "They are {0} too close.", Says.Length(Math.Abs(needed - distance)))
                };
            }
            else if (Math.Abs(small / pair.Teeth - large / pair.OnTeeth) > height * 0.3 / Math.Max(pair.Teeth, pair.OnTeeth))
            {
                yield return new MachineProblem("gears_apart", string.Create(CultureInfo.InvariantCulture,
                    $"The teeth of {joint.PartName} and {joint.OnName} are not the same size, so {pair.Teeth} and {pair.OnTeeth} teeth cannot run on each other."), [joint.Id])
                {
                    Part = joint.Joint.Part, Short = Says.That("gears_size", "{0} and {1} do not fit each other.", LocalText.Called(joint.PartName), LocalText.Called(joint.OnName)), Reason = Says.That("gears_size.why", "Their teeth are not the same size.")
                };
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
