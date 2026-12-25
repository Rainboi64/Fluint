//
// Schedule.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Machines.Engine;

/// <summary>Rules that have to be solved together for these ways.</summary>
internal sealed class Block
{
    private readonly int[] _columnOf;

    /// <param name="rules">The rules.</param>
    /// <param name="ways">The unknown numbers.</param>
    /// <param name="mechanism">Whose they are.</param>
    public Block(Rule[] rules, int[] ways, Mechanism mechanism)
    {
        (Rules, Ways, Rows) = (rules, ways, rules.Sum(rule => rule.Count));
        _columnOf = new int[mechanism.Ways.Length];
        Array.Fill(_columnOf, -1);
        for (var i = 0; i < ways.Length; i++)
        {
            _columnOf[ways[i]] = i;
        }

        var bent = rules.Where(rule => rule.Factors == null).SelectMany(rule => rule.Ways).Where(way => !way.Slides).Select(way => way.Index).ToHashSet();
        Bends = [.. ways.Select(bent.Contains)];
        Links = [.. mechanism.Links.Where(link => Array.Exists(link.Path, way => ways.Contains(way.Index)))];
    }

    public Rule[] Rules { get; }

    public int[] Ways { get; }

    public int Rows { get; }

    /// <summary>What moves when one of the numbers changes.</summary>
    public Link[] Links { get; }

    /// <summary>For each way whether it is an angle for which there could be a second solution.</summary>
    public bool[] Bends { get; }

    public int ColumnOf(int way)
    {
        return _columnOf[way];
    }
}

/// <summary>A number that is always the same sum of others.</summary>
internal sealed record Sum(int Way, (int Way, double Factor)[] Parts);

/// <summary>The order in which the numbers are found when some joints are driven: one by one where that is possible, and the rest in small groups.</summary>
internal sealed class Schedule
{
    public Schedule(Mechanism mechanism, MechanismJoint[] drives)
    {
        (Drives, Targets) = (drives, new double[drives.Length]);
        Loops = [.. drives.Select(drive => drive.Way == null && drive.Loop is { } loop ? new Drive(loop) : null)];
        var all = mechanism.Ways.Length;
        var isKnown = new bool[all];
        foreach (var way in drives.Select(drive => drive.Way).OfType<Way>())
        {
            isKnown[way.Index] = true;
        }

        List<Rule> waiting = [.. mechanism.Rules, .. Loops.OfType<Drive>()];
        List<Sum> sums = [];
        List<Rule> checks = [];
        for (var found = true; found;)
        {
            found = false;
            for (var i = 0; i < waiting.Count; i++)
            {
                var rule = waiting[i];
                var missing = rule.Ways.Where(way => !isKnown[way.Index]).Select(way => way.Index).Take(2).ToList();
                if (missing.Count == 0)
                {
                    checks.Add(rule);
                }
                else if (missing.Count == 1 && rule.Factors is { } factors && Math.Abs(factors[Array.FindIndex(rule.Ways, way => way.Index == missing[0])]) > 1e-9)
                {
                    sums.AddRange(SumsOf([rule], missing, isKnown)!);
                    isKnown[missing[0]] = true;
                }
                else
                {
                    continue;
                }

                waiting.RemoveAt(i--);
                found = true;
            }

            // Several plain sums that share their numbers, such as those of a planetary gear, can be solved once and for all as well.
            foreach (var (together, columns) in found ? [] : Together([.. waiting.Where(rule => rule.Factors != null)], ColumnOf(), all))
            {
                if (SumsOf(together, columns, isKnown) is { } solved)
                {
                    sums.AddRange(solved);
                    columns.ForEach(way => isKnown[way] = true);
                    found = true;
                }
            }
        }

        (Sums, Checks) = ([.. sums], [.. checks]);
        Blocks = [.. Together(waiting, ColumnOf(), all).Select(group => new Block([.. group.Rules], [.. group.Columns], mechanism))];
        IsLinear = mechanism.Rules.All(rule => rule.Factors != null) && Loops.All(loop => loop == null);

        int[] ColumnOf()
        {
            return [.. Enumerable.Range(0, all).Select(i => isKnown[i] ? -1 : i)];
        }
    }

    public MechanismJoint[] Drives { get; }

    /// <summary>Where each of <see cref="Drives" /> should be.</summary>
    public double[] Targets { get; }

    /// <summary>For each of <see cref="Drives" /> that closes a loop.</summary>
    public Drive?[] Loops { get; }

    /// <summary>Numbers that are always the same sum of others, each after those it is made of.</summary>
    public Sum[] Sums { get; }

    public Block[] Blocks { get; }

    /// <summary>Rules that nothing can be done about: either they are kept by themselves, or the machine is locked.</summary>
    public Rule[] Checks { get; }

    /// <summary>Everything is a plain sum, so any distance can be gone in one go.</summary>
    public bool IsLinear { get; }

    public bool IsFor(IReadOnlyList<(MechanismJoint Joint, double Value)> drives)
    {
        if (drives.Count != Drives.Length)
        {
            return false;
        }

        for (var i = 0; i < Drives.Length; i++)
        {
            if (drives[i].Joint != Drives[i])
            {
                return false;
            }
        }

        return true;
    }

    // Each unknown as a sum of what is known, or null when the rules leave something open. Rules that say the same twice do no harm: whether they
    // really do is seen when everything is in its place.
    private static List<Sum>? SumsOf(IReadOnlyList<Rule> rules, List<int> unknown, bool[] isKnown)
    {
        var (rows, columns) = (rules.Count, unknown.Count);
        var a = new double[rows * columns];
        var known = new SortedSet<int>();
        for (var row = 0; row < rows; row++)
        {
            for (var i = 0; i < rules[row].Ways.Length; i++)
            {
                var way = rules[row].Ways[i].Index;
                if (isKnown[way])
                {
                    known.Add(way);
                }
                else
                {
                    a[unknown.IndexOf(way) * rows + row] = rules[row].Factors![i];
                }
            }
        }

        var parts = unknown.Select(_ => new List<(int, double)>()).ToArray();
        if (LeastSquares.Freedom(a, rows, columns).Length > 0)
        {
            return null;
        }

        foreach (var from in known)
        {
            var (b, x) = (new double[rows], new double[columns]);
            for (var row = 0; row < rows; row++)
            {
                var place = Array.FindIndex(rules[row].Ways, way => way.Index == from);
                b[row] = place < 0 ? 0 : -rules[row].Factors![place];
            }

            LeastSquares.Solve((double[])a.Clone(), rows, columns, b, x);
            for (var i = 0; i < columns; i++)
            {
                parts[i].Add((from, x[i]));
            }
        }

        return [.. unknown.Select((way, i) => new Sum(way, [.. parts[i]]))];
    }

    /// <summary>Puts rules together that share an unknown number.</summary>
    /// <param name="rules">The rules.</param>
    /// <param name="columnOf">For each way its column, or -1 when it is known.</param>
    /// <param name="columns">How many columns there are.</param>
    public static List<(List<Rule> Rules, List<int> Columns)> Together(IReadOnlyList<Rule> rules, int[] columnOf, int columns)
    {
        var leader = Enumerable.Range(0, columns).ToArray();
        foreach (var rule in rules)
        {
            var first = -1;
            foreach (var way in rule.Ways)
            {
                if (columnOf[way.Index] is var column and >= 0)
                {
                    first = first < 0 ? Find(column) : first;
                    leader[Find(column)] = first;
                }
            }
        }

        var groups = new SortedDictionary<int, (List<Rule> Rules, SortedSet<int> Columns)>();
        foreach (var rule in rules)
        {
            foreach (var way in rule.Ways)
            {
                if (columnOf[way.Index] is not (var column and >= 0))
                {
                    continue;
                }

                var key = Find(column);
                if (!groups.TryGetValue(key, out var group))
                {
                    groups.Add(key, group = ([], []));
                }

                if (group.Rules.Count == 0 || group.Rules[^1] != rule)
                {
                    group.Rules.Add(rule);
                }

                group.Columns.Add(column);
            }
        }

        return [.. groups.Values.Select(group => (group.Rules, group.Columns.ToList()))];

        int Find(int column)
        {
            while (leader[column] != column)
            {
                column = leader[column] = leader[leader[column]];
            }

            return column;
        }
    }
}
