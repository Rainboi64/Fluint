//
// MachineMembers.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Machines;

/// <summary>What belongs to the machine of an object, as the level says it, whether or not it runs.</summary>
/// <param name="Parts">What moves, and the object itself.</param>
/// <param name="Joints">All that join them, the oldest first.</param>
public sealed record MachineMembers(IReadOnlyList<Entity> Parts, IReadOnlyList<Entity> Joints)
{
    /// <summary>All that belongs to it: the joints, the parts, what is in them, and the groups around them. Whoever takes the machine over has the scripts on all of these.</summary>
    public IEnumerable<Entity> All(LevelDocument document)
    {
        return Parts.SelectMany(part => PartChoice.Around(document, part).Concat(document.AllMembersOf(part))).Concat(Joints).Distinct();
    }

    /// <summary>Everything that is joined with an object. Two doors in one wall are two machines: what stands still joins nothing, unless it is that object.</summary>
    /// <param name="document">The level.</param>
    /// <param name="entity">A block, a group, or a joint.</param>
    public static MachineMembers Of(LevelDocument document, Entity entity)
    {
        var joints = new List<(StableId Id, Entity Entity, Joint Joint)>();
        foreach (var row in document.Registry.View<Joint>())
        {
            joints.Add((document.IdOf(row.Entity), row.Entity, row.Item1));
        }

        if (joints.Count == 0)
        {
            return new MachineMembers([entity], []);
        }

        joints.Sort((one, other) => one.Id.CompareTo(other.Id));
        var moving = joints.Where(joint => joint.Joint.Carries).Select(joint => joint.Joint.Part).ToHashSet();
        var start = document.Registry.TryGet<Joint>(entity, out var own) && document.Registry.TryGetEntity(own.Part, out var moved) ? moved : entity;
        start = NodeOf(start) ?? WholeOf(start);
        var ends = joints.Select(joint => (One: EndOf(joint.Joint.Part), Other: EndOf(joint.Joint.On))).ToList();
        var parts = new List<Entity> { start };
        var found = new bool[joints.Count];
        for (var i = 0; i < parts.Count; i++)
        {
            for (var j = 0; j < joints.Count; j++)
            {
                if (found[j] || (ends[j].One != parts[i] && ends[j].Other != parts[i]))
                {
                    continue;
                }

                found[j] = true;
                foreach (var end in (Entity?[])[ends[j].One, ends[j].Other])
                {
                    if (end is { } next && !parts.Contains(next))
                    {
                        parts.Add(next);
                    }
                }
            }
        }

        return new MachineMembers(parts, [.. joints.Where((_, index) => found[index]).Select(joint => joint.Entity)]);

        // What something moves with, or null when it stands still.
        Entity? NodeOf(Entity item)
        {
            foreach (var around in PartChoice.Around(document, item))
            {
                if (moving.Contains(document.IdOf(around)) || document.Registry.Has<Loose>(around))
                {
                    return around;
                }
            }

            return null;
        }

        Entity? EndOf(StableId id)
        {
            return !document.Registry.TryGetEntity(id, out var item) ? null : NodeOf(item) ?? (PartChoice.Around(document, item).Contains(start) ? start : null);
        }

        // Somebody who names the group around a machine means the machine in it.
        Entity WholeOf(Entity item)
        {
            foreach (var joint in joints)
            {
                foreach (var end in (StableId[])[joint.Joint.On, joint.Joint.Part])
                {
                    if (document.Registry.TryGetEntity(end, out var part) && part != item && PartChoice.Around(document, part).Contains(item) && NodeOf(part) is { } node)
                    {
                        return node;
                    }
                }
            }

            return item;
        }
    }
}
