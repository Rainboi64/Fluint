//
// FlowLayout.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Values;

namespace Fluint.Layer.Playing;

/// <summary>What a box looks like when it is drawn: how large it is, and where its ports and settings are, from its upper left corner.</summary>
/// <remarks>In the units of <see cref="FlowBox.Position" />. Whoever draws flows and whoever puts them in order have to agree on it.</remarks>
/// <param name="Box">The box.</param>
/// <param name="Info">What it holds, or null when there is no such box.</param>
/// <param name="Inputs">Its inputs, and behind them those that a wire leads to but that do not exist.</param>
/// <param name="Outputs">The same for the outputs.</param>
/// <param name="Settings">The settings on the box: first of all those that differ from what it has by itself.</param>
/// <param name="Hidden">How many settings it has that are not among them.</param>
public sealed record FlowBoxShape(FlowBox Box, FlowNodeInfo? Info, IReadOnlyList<FlowPort> Inputs, IReadOnlyList<FlowPort> Outputs, IReadOnlyList<ValueInfo> Settings, int Hidden)
{
    /// <summary>What a setting has as <see cref="ValueAttribute.ChoicesFrom" /> when it is the name of a layer of the grid.</summary>
    public const string LayerChoices = "layer";

    public const float Width = 150;
    public const float TitleHeight = 20;
    public const float RowHeight = 15;
    public const int MostSettings = 4;

    /// <summary>How high the picture is that a box has, unless it has many ports: they are at its sides.</summary>
    public const float PictureHeight = 44;

    private const float Margin = 4;

    /// <summary>The layer of the grid that the box works with, or null. While the flow runs, the box shows a small picture of it.</summary>
    public string? Layer
    {
        get;
        init;
    }

    /// <summary>Whether spaces go in or come out, of which the box shows a small picture when something has grown.</summary>
    public bool HasSpaces => Info != null && Info.Inputs.Concat(Info.Outputs).Any(port => port.Kind == FlowKind.Space);

    /// <summary>Whether it has a picture between its name and its settings.</summary>
    public bool HasPicture => Layer != null || HasSpaces;

    public int PortRows => Math.Max(Inputs.Count, Outputs.Count);

    /// <summary>How high the part with the ports is, which is also the one with the picture.</summary>
    public float PortsHeight => Math.Max(PortRows * RowHeight + 2 * Margin, HasPicture ? PictureHeight : 0);

    public Vector2 Size => new(Width, SettingAt(Settings.Count + (Hidden > 0 ? 1 : 0)) + (Settings.Count > 0 ? Margin : 0));

    /// <summary>The middle of an input, on the left edge.</summary>
    public Vector2 InputAt(int index)
    {
        return new Vector2(0, PortAt(index));
    }

    /// <summary>The middle of an output, on the right edge.</summary>
    public Vector2 OutputAt(int index)
    {
        return new Vector2(Width, PortAt(index));
    }

    /// <summary>The upper edge of the row of a setting. The one behind the last is where the hidden ones are counted.</summary>
    public float SettingAt(int index)
    {
        return TitleHeight + PortsHeight + index * RowHeight;
    }

    // In the middle of the picture, or from the top when there is none.
    private float PortAt(int index)
    {
        return TitleHeight + (HasPicture ? (PortsHeight - PortRows * RowHeight) / 2 : Margin) + (index + 0.5f) * RowHeight;
    }

    /// <summary>The shapes of all boxes, by name.</summary>
    public static Dictionary<string, FlowBoxShape> Of(FlowDocument flow, IReadOnlyDictionary<string, FlowNodeInfo> nodes)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(nodes);
        var entering = flow.Boxes.SelectMany(box => box.Wires).ToLookup(wire => wire.To, wire => wire.ToPort);
        return flow.Boxes.ToDictionary(box => box.Name, box =>
        {
            var info = nodes.GetValueOrDefault(box.Node);
            var all = info?.Settings ?? [];
            var shown = all.Where(setting => box.Settings[setting.Name] != null).Concat(all.Where(setting => box.Settings[setting.Name] == null))
                .Take(all.Count == MostSettings + 1 ? MostSettings + 1 : MostSettings).Select(setting => setting.Name).ToHashSet(); // A row that says "1 more" is no shorter.
            return new FlowBoxShape(box, info, Ports(info?.Inputs, entering[box.Name]), Ports(info?.Outputs, box.Wires.Select(wire => wire.Port)),
                [.. all.Where(setting => shown.Contains(setting.Name))], all.Count - shown.Count) { Layer = flow.Grid == null ? null : LayerOf(flow, box, all) };
        }, StringComparer.Ordinal);

        static string? LayerOf(FlowDocument flow, FlowBox box, IReadOnlyList<ValueInfo> settings)
        {
            if (settings.FirstOrDefault(setting => setting.ChoicesFrom == LayerChoices) is not { } setting || (box.Settings[setting.Name] ?? setting.Default)?.Trim('"') is not { } name)
            {
                return null;
            }

            name = name.StartsWith('$') ? flow.Settings[name[1..]]?.Trim('"') ?? "" : name;
            return flow.Grid!.Layers.Any(layer => layer.Name == name) ? name : null;
        }

        static IReadOnlyList<FlowPort> Ports(IReadOnlyList<FlowPort>? known, IEnumerable<string> used)
        {
            var missing = used.Distinct().Where(name => known?.Any(port => port.Name == name) != true).Order(StringComparer.Ordinal)
                .Select(name => new FlowPort(name, FlowKind.Any, "")).ToList();
            return missing.Count == 0 ? known ?? [] : [.. known ?? [], .. missing];
        }
    }
}

/// <summary>Puts the boxes of a flow where they can be read: from left to right in the direction of the wires.</summary>
public static class FlowLayout
{
    private const float Column = 200;
    private const float Gap = 22;
    private const int Sweeps = 12;

    /// <summary>Whether the file says where the boxes are. One that was written by hand may have left it out, and then all are at 0, 0.</summary>
    public static bool HasPlaces(FlowDocument flow)
    {
        return flow.Boxes.Count(box => box.Position.X == 0 && box.Position.Y == 0) < 2;
    }

    /// <summary>Where to draw the boxes: as the file says, or in order when it says nothing.</summary>
    public static IReadOnlyDictionary<string, Vector2> Places(FlowDocument flow, IReadOnlyDictionary<string, FlowNodeInfo> nodes)
    {
        return HasPlaces(flow) ? flow.Boxes.ToDictionary(box => box.Name, box => box.Position, StringComparer.Ordinal) : Tidy(flow, nodes);
    }

    /// <summary>The same flow always gives the same places.</summary>
    public static IReadOnlyDictionary<string, Vector2> Tidy(FlowDocument flow, IReadOnlyDictionary<string, FlowNodeInfo> nodes)
    {
        var shapes = FlowBoxShape.Of(flow, nodes);
        var (next, before) = Forward(flow, nodes);
        var places = new Dictionary<string, Vector2>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var top = 0f;
        foreach (var box in flow.Boxes)
        {
            if (seen.Contains(box.Name))
            {
                continue;
            }

            var together = Together(box.Name, next, before, seen);
            var part = Arrange(together, next, before, shapes);
            var (highest, lowest) = (part.Min(place => place.Value.Y), part.Max(place => place.Value.Y + shapes[place.Key].Size.Y));
            foreach (var (name, place) in part)
            {
                places[name] = new Vector2(place.X, MathF.Round((place.Y - highest + top) / 2) * 2);
            }

            top += lowest - highest + 2 * Gap;
        }

        return places;
    }

    /// <summary>The wires without those that lead back: first of all the ones from ports that send later are left out of a circle.</summary>
    private static (Dictionary<string, List<string>> Next, Dictionary<string, List<string>> Before) Forward(FlowDocument flow, IReadOnlyDictionary<string, FlowNodeInfo> nodes)
    {
        var next = flow.Boxes.ToDictionary(box => box.Name, _ => new List<string>(), StringComparer.Ordinal);
        var before = flow.Boxes.ToDictionary(box => box.Name, _ => new List<string>(), StringComparer.Ordinal);
        var wires = flow.Boxes.SelectMany(box => box.Wires.Select(wire => (From: box.Name, wire.To,
                Later: nodes.GetValueOrDefault(box.Node)?.Outputs.FirstOrDefault(port => port.Name == wire.Port)?.Later == true)))
            .Where(wire => next.ContainsKey(wire.To) && wire.From != wire.To).Distinct().OrderBy(wire => wire.Later);
        foreach (var (from, to, _) in wires)
        {
            if (!next[from].Contains(to) && !Leads(to, from))
            {
                next[from].Add(to);
                before[to].Add(from);
            }
        }

        return (next, before);

        bool Leads(string from, string to)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { from };
            var open = new Stack<string>([from]);
            while (open.TryPop(out var box))
            {
                if (box == to)
                {
                    return true;
                }

                foreach (var after in next[box].Where(seen.Add))
                {
                    open.Push(after);
                }
            }

            return false;
        }
    }

    private static List<string> Together(string first, Dictionary<string, List<string>> next, Dictionary<string, List<string>> before, HashSet<string> seen)
    {
        var found = new List<string>();
        var open = new Queue<string>([first]);
        seen.Add(first);
        while (open.TryDequeue(out var box))
        {
            found.Add(box);
            foreach (var other in next[box].Concat(before[box]).Where(seen.Add))
            {
                open.Enqueue(other);
            }
        }

        found.Sort(StringComparer.Ordinal);
        return found;
    }

    private static Dictionary<string, Vector2> Arrange(List<string> boxes, Dictionary<string, List<string>> next, Dictionary<string, List<string>> before,
        Dictionary<string, FlowBoxShape> shapes)
    {
        // Every box as far left as the wires allow, and then one that only gives something as close as possible to who gets it.
        var column = new Dictionary<string, int>(StringComparer.Ordinal);
        var missing = boxes.ToDictionary(box => box, box => before[box].Count, StringComparer.Ordinal);
        var ready = new Queue<string>(boxes.Where(box => missing[box] == 0));
        while (ready.TryDequeue(out var box))
        {
            column[box] = before[box].Count == 0 ? 0 : before[box].Max(from => column[from]) + 1;
            foreach (var to in next[box].Where(to => --missing[to] == 0))
            {
                ready.Enqueue(to);
            }
        }

        foreach (var box in boxes.Where(box => before[box].Count == 0 && next[box].Count > 0))
        {
            column[box] = next[box].Min(to => column[to]) - 1;
        }

        var columns = boxes.GroupBy(box => column[box]).OrderBy(group => group.Key).Select(group => group.ToList()).ToList();
        var middle = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var boxesInColumn in columns)
        {
            Stack(boxesInColumn, _ => null);
        }

        for (var sweep = 0; sweep < Sweeps; sweep++)
        {
            // To the right by what comes in, back to the left by what goes out, and at the end by both.
            var isLast = sweep >= Sweeps - 2;
            foreach (var boxesInColumn in sweep % 2 == 0 ? columns : Enumerable.Reverse(columns))
            {
                var neighbours = (string box) => isLast ? before[box].Concat(next[box]) : sweep % 2 == 0 ? before[box] : next[box];
                Stack(boxesInColumn, box => neighbours(box).Select(other => (float?)middle[other]).Average());
            }
        }

        return boxes.ToDictionary(box => box, box => new Vector2(column[box] * Column, middle[box] - shapes[box].Size.Y / 2), StringComparer.Ordinal);

        // Puts the boxes of a column where they want to be, as far as there is room.
        void Stack(List<string> inColumn, Func<string, float?> wanted)
        {
            var wishes = inColumn.ToDictionary(box => box, box => wanted(box) ?? middle.GetValueOrDefault(box), StringComparer.Ordinal);
            inColumn.Sort((a, b) => wishes[a].CompareTo(wishes[b]) is var order && order != 0 ? order : string.CompareOrdinal(a, b));
            var (end, moved) = (float.NegativeInfinity, 0f);
            foreach (var box in inColumn)
            {
                var half = shapes[box].Size.Y / 2;
                middle[box] = Math.Max(wishes[box], end + half);
                end = middle[box] + half + Gap;
                moved += middle[box] - wishes[box];
            }

            // Making room pushes only downwards, so the whole column goes back up by as much as it was pushed on average.
            foreach (var box in inColumn)
            {
                middle[box] -= moved / inColumn.Count;
            }
        }
    }
}
