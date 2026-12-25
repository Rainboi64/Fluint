//
// Diagnosis.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;

namespace Fluint.Machines.Engine;

/// <summary>Finds out which joints are the reason when something cannot move.</summary>
internal static class Diagnosis
{
    // Speeds are never exactly 0 after a calculation.
    private const double Nearly = 1e-7;

    // Looking at every way in which a machine can move takes long when it has very many parts.
    private const int MostWays = 300;

    // How far everything is moved to see whether a joint only stands at its turning point: radians or metres, and less where that does not go.
    private const double FirstTry = 0.02, LastTry = 1e-4;

    /// <summary>Why the motors cannot turn at these speeds, or null when they can.</summary>
    public static LevelEditException? WhyLocked(Mechanism mechanism, IReadOnlyList<(MechanismJoint Joint, double Speed)> drives)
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
        if (motors.Count == 1 && Still(mechanism, [motors[0].Joint], mechanism.Rules).Count == 0)
        {
            return new LevelEditException("stuck", $"{turning} is at its turning point, where its motor cannot move the machine.",
                "Build the machine a little away from this point, or put the motor on another joint.");
        }

        return new LevelEditException("locked", motors.Count > 1
            ? $"The motors on {turning} work against each other through {MachinePlan.List(names.Except(motors.Select(motor => motor.Joint.Name)))}."
            : $"{turning} cannot move: these {names.Count} joints hold each other: {MachinePlan.List(names)}.",
            "Delete one of these joints, or change a motor so that they fit together.");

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

        var freedom = mechanism.Freedom().Length;
        var waiting = Still(mechanism, mechanism.Joints.Where(joint => (joint.Way != null || joint.Loop != null) && joint.Kind != Layer.Machines.JointKind.Fixed), mechanism.Rules);
        while (waiting.Count > 0)
        {
            var first = waiting[0];

            // Which rules are enough is asked many times, so the quick question comes first. Without the others the joint may only be at a turning point.
            var rules = Fewest(mechanism.Rules, left => IsStill(mechanism, first, mechanism.Freedom(left)));
            if (Still(mechanism, [first], rules).Count == 0)
            {
                rules = Fewest(mechanism.Rules, left => Still(mechanism, [first], left).Count > 0);
            }

            var names = NamesOf(rules).Append(first.Name).Distinct().ToList();
            var held = waiting.Where(joint => names.Contains(joint.Name)).ToList();
            found.Add(($"{MachinePlan.List(held.Select(joint => joint.Name))} cannot move: these {names.Count} joints hold each other: {MachinePlan.List(names)}.",
                [.. mechanism.Joints.Where(joint => names.Contains(joint.Name))]));
            waiting.RemoveAll(held.Contains);
        }

        return (freedom, found);
    }

    /// <summary>Those of some joints that cannot move while some rules are kept.</summary>
    /// <remarks>
    ///     A piston at the end of its way has no speed either, however fast its crank turns. So the machine is moved a little, and what has a speed there is
    ///     free. Afterwards everything is where it was.
    /// </remarks>
    private static List<MechanismJoint> Still(Mechanism mechanism, IEnumerable<MechanismJoint> joints, IReadOnlyList<Rule> rules)
    {
        var free = mechanism.Freedom(rules);
        var still = joints.Where(joint => IsStill(mechanism, joint, free)).ToList();
        if (still.Count == 0 || free.Length == 0)
        {
            return still;
        }

        var before = (double[])mechanism.Values.Clone();
        for (var step = FirstTry; step >= LastTry; step /= 4)
        {
            if (MoveAside(mechanism, rules, free, before, step))
            {
                var there = mechanism.Freedom(rules);
                still.RemoveAll(joint => !IsStill(mechanism, joint, there, step * 1e-4));
                break;
            }
        }

        before.CopyTo(mechanism.Values, 0);
        mechanism.Place();
        foreach (var rule in mechanism.Rules)
        {
            // A rule remembers the angle that it has seen last.
            rule.Residual(mechanism, new double[rule.Count]);
        }

        return still;
    }

    private static bool IsStill(Mechanism mechanism, MechanismJoint joint, double[][] ways, double nearly = Nearly)
    {
        return ways.All(way => Math.Abs(mechanism.SpeedOf(joint, way)) < nearly);
    }

    // A step in all free directions at once, and then back to where the rules are kept. Limits do not matter: a joint at its limit is not locked.
    private static bool MoveAside(Mechanism mechanism, IReadOnlyList<Rule> rules, double[][] free, double[] before, double step)
    {
        const int mostTries = 12;
        const double exact = 1e-10;
        var values = mechanism.Values;
        var aside = new double[values.Length];
        for (var i = 0; i < free.Length; i++)
        {
            // Not all as far, so that no two of them cancel each other out.
            var share = 1 / (1 + i * 0.37);
            for (var k = 0; k < aside.Length; k++)
            {
                aside[k] += free[i][k] * share;
            }
        }

        var size = step / aside.Max(Math.Abs);
        for (var k = 0; k < aside.Length; k++)
        {
            values[k] = before[k] + aside[k] * size;
        }

        var rows = rules.Sum(rule => rule.Count);
        var (wrong, change) = (new double[rows], new double[values.Length]);
        for (var tries = 0; tries < mostTries; tries++)
        {
            mechanism.Place();
            var (row, largest) = (0, 0.0);
            foreach (var rule in rules)
            {
                rule.Residual(mechanism, wrong.AsSpan(row, rule.Count));
                row += rule.Count;
            }

            foreach (var number in wrong)
            {
                largest = Math.Max(largest, Math.Abs(number));
            }

            // Places in a level are not exact, so the rest may stay. But who has come back to the start has found no way.
            if (!double.IsFinite(largest) || largest <= exact || tries == mostTries - 1)
            {
                return largest <= exact + step * 1e-4 && values.Zip(before, (now, old) => Math.Abs(now - old)).Max() > step / 2;
            }

            LeastSquares.Solve(mechanism.Slopes(rules), rows, values.Length, wrong, change);
            for (var k = 0; k < values.Length; k++)
            {
                values[k] -= change[k];
            }
        }

        return false;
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
