//
// GearRepairs.cs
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

/// <summary>Moves one of two gears so that their teeth meet.</summary>
public sealed class MoveGears : ILevelRepair
{
    public IReadOnlyCollection<string> Codes => ["gears_apart"];

    public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
    {
        // Teeth of different sizes have the same code, and moving does not help them.
        if (Moving.JointOf(document, finding, JointKind.Gears) is not var (entity, joint) || !document.Registry.TryGet<GearPair>(entity, out var pair)
            || !finding.Measured.TryGetValue("distance", out var distance) || !finding.Measured.TryGetValue("needed", out var needed))
        {
            yield break;
        }

        var pose = document.PoseOf(entity);
        var (axis, line) = (pose.DirectionToWorld(new Double3(0, 1, 0)).Normalized(), pose.DirectionToWorld(pair.Other));
        var way = (line - axis * Double3.Dot(line, axis)).Normalized() * (distance - needed);
        var (own, other) = (Moving.WithAll(document, joint.Part), Moving.WithAll(document, joint.On));
        if (own.Intersect(other).Any())
        {
            yield break; // A planet on its carrier: one cannot be moved without the other.
        }

        // The one that less hangs on, and then the smaller one. Another gear may already run on it, so both are tried.
        foreach (var (objects, by, _, _) in new[] { (own, way, own.Count, pair.Teeth), (other, way * -1, other.Count, pair.OnTeeth) }.OrderBy(one => one.Item3).ThenBy(one => one.Item4))
        {
            yield return new LevelRepair("move_together", Moving.Together, Moving.By(objects, by));
        }
    }
}

/// <summary>Lets a pair of gears count with the teeth that there are.</summary>
public sealed class CountTeeth : ILevelRepair
{
    public IReadOnlyCollection<string> Codes => ["gear_teeth"];

    public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
    {
        if (Moving.JointOf(document, finding, JointKind.Gears) is not var (entity, joint) || !finding.Measured.TryGetValue("teeth", out var teeth))
        {
            yield break;
        }

        var id = document.IdOf(entity).ToString();
        yield return new LevelRepair("count_teeth", new LocalText("repair.count_teeth", "Count with {0}", $"{teeth:0}"),
            LevelJson.Serialize(finding.About[0] == joint.On ? new { op = "set_joint", joint = id, on_teeth = (int)teeth } : (object)new { op = "set_joint", joint = id, teeth = (int)teeth }));
    }
}
