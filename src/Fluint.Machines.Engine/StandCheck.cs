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
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Engine;

/// <summary>Finds what stands on wheels that a motor turns but is not marked as loose, so that the wheels only spin and it goes nowhere.</summary>
/// <remarks>
///     Cranes, engines, winches and pendulums stand still on purpose and must not be found. So it looks for what turns about its own middle, reaches lower than what it is on and
///     touches the ground there: two of them at the same height with a motor or keys, or one that somebody has marked as loose.
/// </remarks>
internal static class StandCheck
{
    // In metres.
    private const float SameHeight = 0.02f;

    public static IEnumerable<MachineProblem> Look(LevelDocument document, MachinePlan plan, ILevelQueries? queries)
    {
        var moving = plan.Parts.SelectMany(part => part.Part.Objects).ToHashSet();
        var hinges = plan.Joints.Where(joint => joint is { Used.On.Index: < 0, Joint: { Kind: JointKind.Hinge, On.IsNone: false } } && Math.Abs(AxisOf(joint).Y) < 0.2);
        foreach (var group in hinges.GroupBy(joint => joint.Joint.On))
        {
            if (!group.Any(IsDriven) && !group.Any(IsMarked) || !document.Registry.TryGetEntity(group.Key, out var stands) || BoundsOf(document, document.AllMembersOf(stands).Prepend(stands).Where(entity => !moving.Contains(entity))) is not { } own)
            {
                continue;
            }

            var wheels = new List<(PlannedJoint Joint, LevelBounds Bounds)>();
            foreach (var joint in group)
            {
                var part = plan.Parts.First(part => part.Link == joint.Used!.Part);
                if (BoundsOf(document, part.Part.Objects) is { } bounds && bounds.Min.Y < own.Min.Y - SameHeight && TurnsAboutItsMiddle(joint, bounds))
                {
                    wheels.Add((joint, bounds));
                }
            }

            if (wheels.Count == 0)
            {
                continue;
            }

            var lowest = wheels.Min(wheel => wheel.Bounds.Min.Y);
            wheels.RemoveAll(wheel => wheel.Bounds.Min.Y > lowest + SameHeight);
            // The question about the ground goes through the whole level, so it comes last.
            var body = document.AllMembersOf(stands).Prepend(stands).ToHashSet();
            if (wheels.Any(wheel => (wheels.Count > 1 && IsDriven(wheel.Joint) || IsMarked(wheel.Joint)) && TouchesGround(wheel.Bounds)))
            {
                var name = document.NameOf(stands);
                yield return new MachineProblem("stands_still", $"{name} stands still, so its wheels only spin. Mark {name} as loose, and it falls and rolls with everything that is joined to it.", [.. wheels.Select(wheel => wheel.Joint.Id)])
                {
                    Part = group.Key, Short = Says.That("stands_still", "The wheels turn, but {0} cannot drive.", LocalText.Called(name)), Reason = Says.That("stands_still.why", "It is held where you drew it.")
                };
            }

            bool TouchesGround(LevelBounds wheel)
            {
                // From the middle, so that a wheel that is a little too deep is found as well.
                var (middle, radius) = (wheel.Center, (wheel.Max.Y - wheel.Min.Y) / 2);
                return queries?.Raycast(document, middle, new Vector3(0, -1, 0), radius + Math.Max(SameHeight, radius * 0.2f)).Any(hit =>
                    document.Registry.TryGetEntity(hit.Id, out var under) && !moving.Contains(under) && !body.Contains(under)) == true;
            }
        }

        bool IsMarked(PlannedJoint joint)
        {
            return document.Registry.TryGetEntity(joint.Joint.Part, out var part) && document.Registry.Has<Loose>(part);
        }

        // By its own motor, or through gears and cables by that of another one. Keys move a joint without a motor too.
        bool IsDriven(PlannedJoint wheel)
        {
            return plan.Joints.Exists(joint => joint.Mechanism != null && joint.Mechanism == wheel.Mechanism && (joint.Motor is { } speed && speed != 0 || document.Registry.Has<JointKeys>(joint.Entity)));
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
