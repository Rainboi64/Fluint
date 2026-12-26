//
// Moving.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Operations.Repairs;

/// <summary>What the repairs that move something share.</summary>
internal static class Moving
{
    public static LocalText Together { get; } = new("repair.move_together", "Move together");

    /// <summary>
    ///     What has to be moved when a part gets another place: with its axle, and with all that sits on the two, up to what stands still. Whoever moves only the gear leaves its shaft behind.
    /// </summary>
    public static IReadOnlyList<StableId> WithAll(LevelDocument document, StableId part)
    {
        var joints = new List<Joint>();
        foreach (var row in document.Registry.View<Joint>())
        {
            if (row.Item1.Carries)
            {
                joints.Add(row.Item1);
            }
        }

        var moving = joints.Select(joint => joint.Part).ToHashSet();
        var all = new List<StableId> { MoverOf(part) ?? part };
        for (var i = 0; i < all.Count; i++)
        {
            foreach (var joint in joints)
            {
                var on = MoverOf(joint.On);
                if (joint.Part == all[i] && on is { } under && !all.Contains(under))
                {
                    all.Add(under);
                }
                else if (on == all[i] && !all.Contains(joint.Part))
                {
                    all.Add(joint.Part);
                }
            }
        }

        return all;

        // The object itself or the group around it that a joint moves.
        StableId? MoverOf(StableId id)
        {
            return document.Registry.TryGetEntity(id, out var entity)
                ? PartChoice.Around(document, entity).Select(document.IdOf).Where(moving.Contains).Select(found => (StableId?)found).FirstOrDefault() : null;
        }
    }

    public static string By(IEnumerable<StableId> objects, Double3 way)
    {
        return LevelJson.Serialize(new { op = "translate", objects = objects.Select(id => id.ToString()).ToArray(), by = way.ToVector3() });
    }

    /// <summary>The joint of a kind that a finding is about.</summary>
    public static (Entity Entity, Joint Joint)? JointOf(LevelDocument document, LevelFinding finding, JointKind kind)
    {
        foreach (var id in finding.About)
        {
            if (document.Registry.TryGetEntity(id, out var entity) && document.Registry.TryGet<Joint>(entity, out var joint) && joint.Kind == kind)
            {
                return (entity, joint);
            }
        }

        return null;
    }
}
