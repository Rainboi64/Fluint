//
// CamRepairs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Operations.Repairs;

/// <summary>Moves what rides on an outline so that the two just touch.</summary>
public sealed class MoveToOutline(IOutlines? outlines = null) : ILevelRepair
{
    public IReadOnlyCollection<string> Codes => ["cam_apart", "cam_inside"];

    public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
    {
        if (outlines == null || Moving.JointOf(document, finding, JointKind.Cam) is not var (entity, joint)
            || !document.Registry.TryGetEntity(joint.Part, out var part) || !document.Registry.TryGetEntity(joint.On, out var on))
        {
            yield break;
        }

        var pose = document.PoseOf(entity);
        if (outlines.Between(document, part, on, pose.Position, pose.DirectionToWorld(new Double3(0, 1, 0)).Normalized()) is { } touch)
        {
            var title = finding.Code == "cam_inside" ? new LocalText("repair.move_out", "Move it out") : Moving.Together;
            yield return new LevelRepair(finding.Code == "cam_inside" ? "move_out" : "move_together", title, Moving.By(Moving.WithAll(document, joint.Part), touch.Push * -touch.Gap));
        }
    }
}

/// <summary>Presses what rides on an outline against it with a spring.</summary>
public sealed class PressOnOutline(IOutlines? outlines = null, IMatter? matter = null) : ILevelRepair
{
    public IReadOnlyCollection<string> Codes => ["cam_returns"];

    public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
    {
        if (Moving.JointOf(document, finding, JointKind.Cam) is var (cam, _) && SpringChoice.PressOn(document, cam, matter, outlines) is { } request)
        {
            yield return new LevelRepair("add_spring", new LocalText("repair.add_spring", "Add a spring"), request);
        }
    }
}
