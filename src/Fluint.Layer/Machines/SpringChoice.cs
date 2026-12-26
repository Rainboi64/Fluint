//
// SpringChoice.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Machines;

/// <summary>Which spring suits a part, when nobody has said how stiff it should be. It only reads the level.</summary>
public static class SpringChoice
{
    // A new spring gives way this much under the weight of the part: metres, or degrees for a bar that is held at one end.
    private const double Sag = 0.05, Bend = 10;

    /// <summary>A spring that suits the weight of the part, as a round number: N for each metre, or N·m for each degree.</summary>
    /// <param name="document">The level.</param>
    /// <param name="matter">Knows how heavy things are. Without it, a usual spring comes back.</param>
    /// <param name="part">What the spring holds.</param>
    /// <param name="kind">A hinge or a slider.</param>
    /// <param name="at">On the axis.</param>
    /// <param name="axis">With length 1.</param>
    public static float StiffnessFor(LevelDocument document, IMatter? matter, Entity part, JointKind kind, Double3 at, Double3 axis)
    {
        double kilograms = 0, reach = 0;
        foreach (var piece in matter == null ? [] : document.AllMembersOf(part).Prepend(part).SelectMany(one => matter.PiecesOf(document, one)))
        {
            var mass = matter!.MassOf(piece);
            kilograms += mass.Kilograms;
            reach = Math.Max(reach, Double3.Cross(mass.Middle - at, axis).Length);
        }

        var weight = kilograms * Mass.Gravity;
        var wanted = kind == JointKind.Slider ? weight / Sag : weight * Math.Max(reach, 0.05) / Bend;
        return Round(wanted > 0 ? wanted : kind == JointKind.Slider ? 1000 : 1);
    }

    /// <summary>
    ///     The operation that gives a spring to what rides on a cam, so that it is always pressed against the outline: <c>set_joint</c> for the hinge or slider of the part.
    ///     Null when that cannot be done.
    /// </summary>
    /// <param name="document">The level.</param>
    /// <param name="cam">The joint of the cam.</param>
    /// <param name="matter">Knows how heavy things are.</param>
    /// <param name="outlines">Finds the direction in which the outline pushes.</param>
    public static string? PressOn(LevelDocument document, Entity cam, IMatter? matter, IOutlines? outlines)
    {
        var registry = document.Registry;
        if (!registry.TryGet<Joint>(cam, out var ride) || PartChoice.MovedBy(document, ride.Part) is not { } way || !registry.TryGet<Joint>(way, out var joint)
            || !registry.TryGetEntity(joint.Part, out var part) || !registry.TryGetEntity(ride.Part, out var rider) || !registry.TryGetEntity(ride.On, out var on))
        {
            return null;
        }

        var (place, plane) = (document.PoseOf(way), document.PoseOf(cam));
        var (at, axis) = ((Double3)place.Position, place.DirectionToWorld(new Double3(0, 1, 0)).Normalized());
        var push = outlines?.Between(document, rider, on, plane.Position, plane.DirectionToWorld(new Double3(0, 1, 0)).Normalized())?.Push ?? new Double3(0, 1, 0);
        var away = joint.Kind == JointKind.Slider ? Double3.Dot(push, axis) : Double3.Dot(Double3.Cross((Double3)plane.Position - at, push), axis);
        // It is relaxed a little farther in than the part can go, so that it always presses.
        var relaxed = (away < 0 ? 1 : -1) * (joint.Kind == JointKind.Slider ? 0.1f : 20f);
        return LevelJson.Serialize(new { op = "set_joint", joint = document.IdOf(way).ToString(), stiffness = StiffnessFor(document, matter, part, joint.Kind, at, axis), relaxed });
    }

    /// <summary>The nearest of 1, 2, 5, 10, 20 and so on.</summary>
    public static float Round(double value)
    {
        return StepOf((int)Math.Round(StepsTo(value)));
    }

    /// <summary>The next one up or down in the row of 1, 2, 5, 10, 20 and so on.</summary>
    public static float Next(double value, int steps)
    {
        var at = StepsTo(value);
        return StepOf(steps > 0 ? (int)Math.Floor(at + 0.01) + steps : (int)Math.Ceiling(at - 0.01) + steps);
    }

    private static double StepsTo(double value)
    {
        return Math.Log10(Math.Max(value, 1e-3)) * 3;
    }

    private static float StepOf(int step)
    {
        var tens = Math.DivRem(step + 300, 3, out var part) - 100;
        return (float)(Math.Pow(10, tens) * (part == 0 ? 1 : part == 1 ? 2 : 5));
    }
}
