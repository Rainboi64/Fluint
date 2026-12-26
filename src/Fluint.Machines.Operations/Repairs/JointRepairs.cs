//
// JointRepairs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Operations.Repairs;

/// <summary>Takes a joint away that joins nothing, or that keeps the others from moving.</summary>
public sealed class RemoveJoint : ILevelRepair
{
    public IReadOnlyCollection<string> Codes => ["missing_part", "same_part", "locked"];

    public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
    {
        var joints = new List<(StableId Id, Entity Entity, Joint Joint)>();
        foreach (var id in finding.About)
        {
            if (document.Registry.TryGetEntity(id, out var entity) && document.Registry.TryGet<Joint>(entity, out var joint))
            {
                joints.Add((id, entity, joint));
            }
        }

        // Gears between two things that stand still need something to turn on. To take the gears away would be the wrong way.
        if (finding.Code == "same_part" && joints.TrueForAll(one => PartChoice.MovedBy(document, one.Joint.Part) == null))
        {
            yield break;
        }

        // First what a part can do without, because another joint moves it. Of those the newest: before it was made, everything moved.
        foreach (var (id, entity, _) in joints.OrderBy(one => one.Joint.Carries && !IsMovedTwice(one.Joint.Part) ? 1 : 0).ThenByDescending(one => one.Id))
        {
            yield return new LevelRepair("remove_joint", new LocalText("repair.remove_joint", "Remove {0}", LocalText.Called(document.NameOf(entity))), LevelJson.Serialize(new { op = "delete", objects = new[] { id.ToString() } }));
        }

        bool IsMovedTwice(StableId part)
        {
            return joints.Count(one => one.Joint.Carries && one.Joint.Part == part) > 1;
        }
    }
}
