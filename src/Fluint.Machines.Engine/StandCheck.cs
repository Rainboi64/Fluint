//
// StandCheck.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>Finds what stands on its wheels but is not marked as loose, so that the wheels only spin and it goes nowhere.</summary>
/// <remarks>
///     A frame with a winch in it must not be found, and neither must a pendulum that is marked so that it feels its weight. So it looks for what turns about its own middle and
///     reaches lower than what it is on: two of them at the same height, or one that somebody has marked.
/// </remarks>
internal static class StandCheck
{
    // In metres.
    private const float SameHeight = 0.02f;

    public static IEnumerable<MachineProblem> Look(LevelDocument document, MachinePlan plan)
    {
        var moving = plan.Parts.SelectMany(part => part.Part.Objects).ToHashSet();
        var hinges = plan.Joints.Where(joint => joint is { Used.On.Index: < 0, Joint: { Kind: JointKind.Hinge, On.IsNone: false } } && Math.Abs(AxisOf(joint).Y) < 0.2);
        foreach (var group in hinges.GroupBy(joint => joint.Joint.On))
        {
            if (!document.Registry.TryGetEntity(group.Key, out var stands) || BoundsOf(document, document.AllMembersOf(stands).Prepend(stands).Where(entity => !moving.Contains(entity))) is not { } own)
            {
                continue;
            }

            var wheels = new List<(PlannedJoint Joint, float Bottom)>();
            foreach (var joint in group)
            {
                var part = plan.Parts.First(part => part.Link == joint.Used!.Part);
                if (BoundsOf(document, part.Part.Objects) is { } bounds && bounds.Min.Y < own.Min.Y - SameHeight && TurnsAboutItsMiddle(joint, bounds))
                {
                    wheels.Add((joint, bounds.Min.Y));
                }
            }

            if (wheels.Count == 0)
            {
                continue;
            }

            var lowest = wheels.Min(wheel => wheel.Bottom);
            wheels.RemoveAll(wheel => wheel.Bottom > lowest + SameHeight);
            if (wheels.Count > 1 || document.Registry.TryGetEntity(wheels[0].Joint.Joint.Part, out var only) && document.Registry.Has<Loose>(only))
            {
                var name = document.NameOf(stands);
                yield return new MachineProblem("stands_still", $"{name} stands still, so its wheels only spin. Mark {name} as loose, and it falls and rolls with everything that is joined to it.", [.. wheels.Select(wheel => wheel.Joint.Id)]);
            }
        }
    }

    private static bool TurnsAboutItsMiddle(PlannedJoint joint, in LevelBounds bounds)
    {
        return Double3.Cross(AxisOf(joint), (Double3)bounds.Center - joint.Pose.Position).Length < 0.05 * (bounds.Max - bounds.Min).Length();
    }

    private static Double3 AxisOf(PlannedJoint joint)
    {
        return joint.Pose.DirectionToWorld(new Double3(0, 1, 0)).Normalized();
    }

    private static LevelBounds? BoundsOf(LevelDocument document, IEnumerable<Entity> objects)
    {
        return objects.SelectMany(entity => document.PiecesOf(entity)).Where(piece => !piece.IsPoint && !piece.IsHidden).Aggregate((LevelBounds?)null, (box, piece) => LevelBounds.Union(box, piece.Bounds()));
    }
}
