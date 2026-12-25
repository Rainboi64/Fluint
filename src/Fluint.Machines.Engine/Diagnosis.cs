//
// Diagnosis.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Machines.Engine;

/// <summary>Finds out which joints are the reason when something cannot move.</summary>
internal static class Diagnosis
{
    // Speeds are never exactly 0 after a calculation.
    private const double Nearly = 1e-7;

    // Looking at every way in which a machine can move takes long when it has very many parts.
    private const int MostWays = 300;

    /// <summary>Why the motors cannot turn at these speeds, as a sentence, or null when they can.</summary>
    public static string? WhyLocked(Mechanism mechanism, IReadOnlyList<(MechanismJoint Joint, double Speed)> drives)
    {
        var speeds = new double[mechanism.Ways.Length];
        if (!IsLocked(mechanism.Rules, drives))
        {
            return null;
        }

        // Take away whatever it is locked without as well. The rest are the ones that hold each other.
        var rules = Fewest(mechanism.Rules, left => IsLocked(left, drives));
        var motors = Fewest(drives, left => IsLocked(rules, left));
        var names = NamesOf(rules).Concat(motors.Select(motor => motor.Joint.Name)).Distinct().ToList();
        var turning = MachinePlan.List(motors.Select(motor => motor.Joint.Name));
        return motors.Count > 1
            ? $"The motors on {turning} work against each other through {MachinePlan.List(names.Except(motors.Select(motor => motor.Joint.Name)))}."
            : $"{turning} cannot move: these {names.Count} joints hold each other: {MachinePlan.List(names)}.";

        bool IsLocked(IReadOnlyList<Rule> left, IReadOnlyList<(MechanismJoint Joint, double Speed)> with)
        {
            var fastest = with.Select(drive => Math.Abs(drive.Speed)).DefaultIfEmpty().Max();
            return fastest > 0 && mechanism.Speeds(with, speeds, left) > fastest * 1e-5;
        }
    }

    /// <summary>Whether anything in it can move at all. One with very many parts is believed to.</summary>
    public static bool IsFree(Mechanism mechanism)
    {
        return mechanism.Ways.Length > MostWays || (mechanism.Ways.Length > 0 && mechanism.Freedom().Length > 0);
    }

    /// <summary>The hinges and sliders that cannot move at all, in groups that hold each other, and in how many ways the rest can move.</summary>
    public static (int Freedom, List<(string Message, List<MechanismJoint> Joints)> Locked) Look(Mechanism mechanism)
    {
        var found = new List<(string, List<MechanismJoint>)>();
        if (mechanism.Ways.Length > MostWays)
        {
            return (-1, found);
        }

        var free = mechanism.Freedom();
        var waiting = mechanism.Joints.Where(joint => (joint.Way != null || joint.Loop != null) && joint.Kind != Layer.Machines.JointKind.Fixed && IsStill(joint, free)).ToList();
        while (waiting.Count > 0)
        {
            var first = waiting[0];
            var rules = Fewest(mechanism.Rules, left => IsStill(first, mechanism.Freedom(left)));
            var names = NamesOf(rules).Append(first.Name).Distinct().ToList();
            var held = waiting.Where(joint => names.Contains(joint.Name)).ToList();
            found.Add(($"{MachinePlan.List(held.Select(joint => joint.Name))} cannot move: these {names.Count} joints hold each other: {MachinePlan.List(names)}.",
                [.. mechanism.Joints.Where(joint => names.Contains(joint.Name))]));
            waiting.RemoveAll(held.Contains);
        }

        return (free.Length, found);

        bool IsStill(MechanismJoint joint, double[][] ways)
        {
            return ways.All(way => Math.Abs(mechanism.SpeedOf(joint, way)) < Nearly);
        }
    }

    // One after the other is left out. What cannot be left out stays.
    private static List<T> Fewest<T>(IReadOnlyList<T> all, Func<IReadOnlyList<T>, bool> isStillSo)
    {
        var left = all.ToList();
        for (var i = left.Count - 1; i >= 0; i--)
        {
            var one = left[i];
            left.RemoveAt(i);
            if (!isStillSo(left))
            {
                left.Insert(i, one);
            }
        }

        return left;
    }

    private static IEnumerable<string> NamesOf(IEnumerable<Rule> rules)
    {
        return rules.SelectMany(rule => rule.Ways.Select(way => way.Joint.Name).Append(rule.Joint.Name)).Distinct();
    }
}
