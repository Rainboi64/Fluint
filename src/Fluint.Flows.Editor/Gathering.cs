//
// Gathering.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Flows.Editor;

/// <summary>Makes a box of boxes.</summary>
internal static class Gathering
{
    /// <summary>Takes boxes out of a flow.</summary>
    /// <returns>The flow with one box instead of them, and the new flow with them.</returns>
    public static (FlowDocument Outer, FlowDocument Inner) Split(FlowDocument flow, IReadOnlyList<string> names, string into)
    {
        var gathered = names.Distinct().Select(name => flow.Find(name) ?? throw new LevelEditException("unknown_box", $"There is no box \"{name}\" in the flow.")).ToList();
        if (gathered.Count == 0)
        {
            throw new LevelEditException("nothing_selected", "Nothing was chosen to make a box of.");
        }

        if (gathered.FirstOrDefault(box => box.Node is FlowFiles.InputNode or FlowFiles.OutputNode) is { } port)
        {
            throw new LevelEditException("is_a_port", $"\"{port.Name}\" is a port of this flow, so it cannot go into another one.");
        }

        var isInside = gathered.Select(box => box.Name).ToHashSet(StringComparer.Ordinal);
        var taken = new HashSet<string>(isInside, StringComparer.Ordinal);
        var (left, right) = (gathered.Min(box => box.Position.X), gathered.Max(box => box.Position.X));
        var top = gathered.Min(box => box.Position.Y);
        var self = FlowEdits.FreeName(FlowFiles.NameOf(into), name => flow.Find(name) != null && !isInside.Contains(name));
        if (!FlowFiles.IsBoxName(self))
        {
            self = FlowEdits.FreeName("box", name => flow.Find(name) != null && !isInside.Contains(name));
        }

        // What comes from one port outside goes in through one port, however many boxes inside get it.
        var inner = gathered.ToDictionary(box => box.Name, box => box with { Wires = [.. box.Wires.Where(wire => isInside.Contains(wire.To))] }, StringComparer.Ordinal);
        var outside = flow.Boxes.Where(box => !isInside.Contains(box.Name)).ToDictionary(box => box.Name, StringComparer.Ordinal);
        var row = 0;
        foreach (var entering in flow.Boxes.Where(box => !isInside.Contains(box.Name)).SelectMany(box => box.Wires.Where(wire => isInside.Contains(wire.To)).Select(wire => (Box: box.Name, Wire: wire)))
                     .GroupBy(item => (item.Box, item.Wire.Port)).OrderBy(group => outside[group.Key.Box].Position.Y).ThenBy(group => group.Key.Box, StringComparer.Ordinal).ToList())
        {
            var name = PortName(entering.First().Wire.ToPort, "in");
            inner.Add(name, new FlowBox(name, FlowFiles.InputNode, PropertyMap.Empty, new Vector2(left - 200, top + 60 * row++), [.. entering.Select(item => item.Wire with { Port = "out" })]));
            var source = outside[entering.Key.Box];
            outside[source.Name] = source with
            {
                Wires = [.. source.Wires.Where(wire => wire.Port != entering.Key.Port || !isInside.Contains(wire.To)), new FlowWire(entering.Key.Port, self, name)]
            };
        }

        row = 0;
        var leaving = new List<FlowWire>();
        foreach (var group in gathered.SelectMany(box => box.Wires.Where(wire => !isInside.Contains(wire.To)).Select(wire => (Box: box.Name, Wire: wire)))
                     .GroupBy(item => (item.Box, item.Wire.Port)).OrderBy(group => inner[group.Key.Box].Position.Y).ThenBy(group => group.Key.Box, StringComparer.Ordinal).ToList())
        {
            var name = PortName(group.Key.Port, "out");
            inner.Add(name, new FlowBox(name, FlowFiles.OutputNode, PropertyMap.Empty, new Vector2(right + 200, top + 60 * row++), []));
            var source = inner[group.Key.Box];
            inner[source.Name] = source with { Wires = source.Wires.Add(new FlowWire(group.Key.Port, name, "in")) };
            leaving.AddRange(group.Select(item => item.Wire with { Port = name }));
        }

        var settings = gathered.SelectMany(box => box.Settings).Where(setting => setting.Value.StartsWith("\"$", StringComparison.Ordinal))
            .Select(setting => JsonSerializer.Deserialize<string>(setting.Value)![1..]).Where(name => flow.Settings[name] != null).Distinct().ToList();
        var box = new FlowBox(self, into, settings.Aggregate(PropertyMap.Empty, (map, name) => map.WithText(name, $"${name}")),
            new Vector2(gathered.Average(item => item.Position.X), gathered.Average(item => item.Position.Y)), [.. leaving]);
        return (flow with { Boxes = [.. outside.Values, box] }, new FlowDocument
        {
            // The grid and the beat of the flow around it count. With its own it can also be looked at and tried alone.
            Beat = flow.Beat, Grid = flow.Grid, Settings = settings.Aggregate(PropertyMap.Empty, (map, name) => map.With(name, flow.Settings[name]!)),
            Boxes = [.. inner.Values]
        });

        // A port has the name of the one it leads to, unless a box inside has it.
        string PortName(string wanted, string usual)
        {
            var name = FlowEdits.FreeName(FlowFiles.IsBoxName(wanted) ? wanted : usual, taken.Contains);
            taken.Add(name);
            return name;
        }
    }
}
