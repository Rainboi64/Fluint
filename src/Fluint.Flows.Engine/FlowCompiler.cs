//
// FlowCompiler.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Values;

namespace Fluint.Flows.Engine;

/// <summary>Turns a drawn flow into one that can run, or says everything that is wrong with it.</summary>
/// <param name="types">The boxes there are.</param>
/// <param name="load">Reads another flow by its path; throws <see cref="LevelEditException" />.</param>
/// <param name="limits">How large it may be.</param>
internal sealed class FlowCompiler(IReadOnlyDictionary<string, NodeType> types, Func<string, FlowDocument> load, FlowLimits limits)
{
    private readonly List<PlanNode> _nodes = [];
    private readonly Dictionary<string, PlanNode> _byName = new(StringComparer.Ordinal);
    private readonly List<(PlanNode From, int Output, PlanNode To, int Input)> _wires = [];
    private readonly List<FlowProblem> _problems = [];
    private FlowGridInfo? _grid;
    private int _boxes;

    /// <param name="path">Where the flow is, or null. Only to notice when it is inside of itself.</param>
    /// <param name="flow">The flow.</param>
    /// <param name="problems">What is wrong, errors first.</param>
    /// <returns>Null when there are errors.</returns>
    public FlowPlan? Compile(string? path, FlowDocument flow, out IReadOnlyList<FlowProblem> problems)
    {
        _grid = flow.Grid;
        CheckGrid(flow);
        Unfold(flow, "", flow.Settings, path == null ? [] : [path]);
        if (_boxes == 0)
        {
            Error("", "The flow has no boxes.");
        }

        var plan = HasErrors() ? null : Connect(flow);
        problems = [.. _problems.OrderByDescending(problem => problem.IsError)];
        return HasErrors() ? null : plan;
    }

    /// <summary>A flow as a box: its ports are the boxes that let something in or out.</summary>
    public static FlowNodeInfo Describe(string path, FlowDocument flow, IReadOnlyDictionary<string, NodeType> types)
    {
        var inputs = Ports(FlowFiles.InputNode).Select(box => new FlowPort(box.Name, Only(box.Wires.Select(wire => Type(wire.To)?.Inputs.FirstOrDefault(port => port.Name == wire.ToPort)?.Kind)), ""));
        var outputs = Ports(FlowFiles.OutputNode).Select(box => new FlowPort(box.Name, Only(flow.Boxes.SelectMany(from => from.Wires.Where(wire => wire.To == box.Name)
            .Select(wire => Type(from.Name)?.Outputs.FirstOrDefault(port => port.Name == wire.Port)?.Kind))), ""));
        var settings = flow.Settings.Select(setting => new ValueInfo(setting.Key, ValueInfo.InWords(setting.Key), "", KindOf(setting.Value), setting.Value));
        return new FlowNodeInfo(path, flow.About, [.. inputs], [.. outputs], [.. settings], false, false, true);

        IEnumerable<FlowBox> Ports(string node)
        {
            return flow.Boxes.Where(box => box.Node == node).OrderBy(box => box.Position.Y).ThenBy(box => box.Name, StringComparer.Ordinal);
        }

        NodeType? Type(string name)
        {
            return flow.Find(name) is { } box ? types.GetValueOrDefault(box.Node) : null;
        }

        static FlowKind Only(IEnumerable<FlowKind?> kinds)
        {
            return kinds.Distinct().ToList() is [{ } kind] ? kind : FlowKind.Any;
        }

        static ValueKind KindOf(string json)
        {
            return json is "true" or "false" ? ValueKind.Truth : json.StartsWith('"') ? ValueKind.Text : ValueKind.Number;
        }
    }

    private bool HasErrors()
    {
        return _problems.Any(problem => problem.IsError);
    }

    private void Error(string box, string message, string? hint = null)
    {
        _problems.Add(new FlowProblem(box, message, hint));
    }

    private void CheckGrid(FlowDocument flow)
    {
        if (flow.Grid is not { } grid)
        {
            return;
        }

        var cells = grid.CellCount;
        if (grid.East < 1 || grid.Up < 1 || grid.South < 1 || !(grid.CellSize > 0))
        {
            Error("", "The grid needs at least one cell in every direction, and cells with a size.");
        }
        else if (grid.Layers.IsDefaultOrEmpty)
        {
            Error("", "The grid has no layers.", "Give it one, for example \"layers\":{\"heat\":\"number\"}.");
        }
        else if (cells > limits.Cells || cells * grid.Layers.Length > limits.Cells || cells > Array.MaxLength)
        {
            Error("", $"The grid has {cells} cells in {grid.Layers.Length} layers. Together at most {limits.Cells} are allowed.",
                "Make it smaller, or raise the limit in the settings of flows.");
        }
    }

    private void Unfold(FlowDocument flow, string prefix, PropertyMap given, IReadOnlyList<string> around)
    {
        if ((_boxes += flow.Boxes.Length) > limits.Boxes)
        {
            Error(prefix.TrimEnd('/'), $"There are more than {limits.Boxes} boxes, with those inside of others.");
            return;
        }

        var inside = new Dictionary<string, FlowDocument>(StringComparer.Ordinal);
        foreach (var box in flow.Boxes)
        {
            var name = prefix + box.Name;
            var settings = Fill(name, box.Settings, given);
            if (box.IsFlow)
            {
                if (Open(name, box.Node, around) is { } inner)
                {
                    inside.Add(box.Name, inner);
                    foreach (var (setting, _) in settings.Where(setting => inner.Settings[setting.Key] == null))
                    {
                        Error(name, $"\"{box.Node}\" has no setting \"{setting}\".", inner.Settings.Count == 0 ? null : $"It has {string.Join(", ", inner.Settings.Select(known => known.Key))}.");
                    }

                    var filled = settings.Aggregate(inner.Settings, (map, setting) => map.With(setting.Key, setting.Value));
                    Unfold(inner, name + "/", filled, [.. around, box.Node]);
                }
            }
            else if (types.TryGetValue(box.Node, out var type))
            {
                Add(name, type, settings);
            }
            else
            {
                Error(name, $"There is no box \"{box.Node}\".", Similar(box.Node));
            }
        }

        foreach (var box in flow.Boxes)
        {
            foreach (var wire in box.Wires.OrderBy(wire => wire.Port, StringComparer.Ordinal).ThenBy(wire => wire.To, StringComparer.Ordinal)
                         .ThenBy(wire => wire.ToPort, StringComparer.Ordinal).Distinct())
            {
                AddWire(flow, prefix, box, wire, inside);
            }
        }
    }

    /// <summary>Puts the settings of the flow around a box where the box asks for them with <c>"$name"</c>.</summary>
    private PropertyMap Fill(string box, PropertyMap settings, PropertyMap given)
    {
        foreach (var (name, json) in settings)
        {
            if (!json.StartsWith("\"$", StringComparison.Ordinal))
            {
                continue;
            }

            var wanted = JsonSerializer.Deserialize<string>(json)![1..];
            if (given[wanted] is { } value)
            {
                settings = settings.With(name, value);
            }
            else
            {
                Error(box, $"\"{name}\" asks for the setting \"{wanted}\" of the flow, which has none.", $"Add it to the first line: \"settings\":{{\"{wanted}\":1}}.");
            }
        }

        return settings;
    }

    private FlowDocument? Open(string name, string path, IReadOnlyList<string> around)
    {
        if (around.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            Error(name, $"\"{path}\" is inside of itself: {string.Join(" → ", around.Append(path))}.");
            return null;
        }

        if (around.Count >= limits.Depth)
        {
            Error(name, $"The boxes are more than {limits.Depth} deep in each other.");
            return null;
        }

        try
        {
            return load(path);
        }
        catch (LevelEditException exception)
        {
            Error(name, exception.Message, exception.Hint);
            return null;
        }
    }

    private void Add(string name, NodeType type, PropertyMap settings)
    {
        var node = new PlanNode(name, type, type.Read(settings, (message, hint) => Error(name, message, hint)));
        foreach (var setting in type.Settings.Where(setting => setting.ChoicesFrom == NodeType.Layer))
        {
            var layer = type.TextOf(node.Settings, setting.Name);
            if (_grid == null)
            {
                Error(name, $"\"{type.Info.Name}\" works on a grid, and the flow has none.",
                    "Add one to the first line: \"grid\":{\"size\":[64,1,64],\"layers\":{\"heat\":\"number\"}}.");
            }
            else if (_grid.Layers.All(known => known.Name != layer))
            {
                Error(name, string.IsNullOrEmpty(layer) ? $"It has to be said which layer: \"{setting.Name}\"." : $"The grid has no layer \"{layer}\".",
                    $"It has {string.Join(", ", _grid.Layers.Select(known => known.Name))}.");
            }
        }

        if (_grid == null && type.Inputs.Any(input => input is { Everything: true, Kind: FlowKind.Cell }))
        {
            Error(name, $"\"{type.Info.Name}\" works on a grid, and the flow has none.");
        }

        _nodes.Add(node);
        _byName.Add(name, node);
    }

    private void AddWire(FlowDocument flow, string prefix, FlowBox box, FlowWire wire, Dictionary<string, FlowDocument> inside)
    {
        var name = prefix + box.Name;
        if (flow.Find(wire.To) is not { } target)
        {
            Error(name, $"A wire leads to the box \"{wire.To}\", which does not exist.");
            return;
        }

        // The end of a wire at a flow is the box inside of it that has the name of the port.
        var from = End(box, name, wire.Port, FlowFiles.OutputNode, "out");
        var to = End(target, prefix + target.Name, wire.ToPort, FlowFiles.InputNode, "in");
        if (from is not var (source, output) || to is not var (sink, input))
        {
            return;
        }

        if (sink.Type.Inputs[input].Everything)
        {
            Error(name, $"No wire can lead to {sink.Name}.{wire.ToPort}, because that gets everything there is.");
            return;
        }

        sink.HasWhenWire |= sink.Type.Inputs[input].When;
        _wires.Add((source, output, sink, input));

        (PlanNode, int)? End(FlowBox at, string full, string port, string node, string inner)
        {
            if (at.IsFlow)
            {
                if (!inside.TryGetValue(at.Name, out var document))
                {
                    return null; // Already reported.
                }

                if (document.Find(port) is not { } found || found.Node != node)
                {
                    var known = document.Boxes.Where(candidate => candidate.Node == node).Select(candidate => candidate.Name).ToList();
                    Error(name, $"{full} has no {node} \"{port}\".", known.Count == 0 ? $"A port of a flow is a box \"{node}\" in it." : $"It has {string.Join(", ", known)}.");
                    return null;
                }

                (full, port) = ($"{full}/{port}", inner);
            }

            if (!_byName.TryGetValue(full, out var plan))
            {
                return null; // The box itself is wrong, and that was already said.
            }

            var ports = node == FlowFiles.InputNode ? plan.Type.Inputs : plan.Type.Outputs;
            var index = Array.FindIndex(ports, candidate => candidate.Name == port);
            if (index < 0)
            {
                Error(name, $"{full} has no {node} \"{port}\".", ports.Length == 0 ? $"It has no {node}s." : $"It has {string.Join(", ", ports.Select(known => known.Name))}.");
                return null;
            }

            return (plan, index);
        }
    }

    private FlowPlan? Connect(FlowDocument flow)
    {
        if (Sort() is not { } sorted)
        {
            return null;
        }

        var kinds = WorkOutKinds(sorted);
        if (HasErrors())
        {
            return null;
        }

        var ports = 0;
        for (var i = 0; i < sorted.Count; i++)
        {
            var node = sorted[i];
            node.Index = i;
            node.Outputs = [.. node.Type.Outputs.Select((port, index) => new PlanPort(node, port, kinds[(node, index)]) { Index = ports++ })];
        }

        var wires = _wires.Select(wire => new PlanWire(wire.From.Outputs[wire.Output], wire.To, wire.Input))
            .OrderBy(wire => wire.From.Index).ThenBy(wire => wire.To.Index).ThenBy(wire => wire.Input).ToArray();
        var entering = wires.Where(wire => !wire.From.IsLater).ToLookup(wire => wire.To);
        foreach (var node in sorted)
        {
            foreach (var wire in entering[node])
            {
                // A box that waits for a signal needs to know that all of them are there, like one that looks at everything.
                var waits = !node.IsParallel || !wire.From.Node.IsParallel || node.Type.Inputs[wire.Input].When;
                node.Level = Math.Max(node.Level, wire.From.Node.Level + (waits ? 1 : 0));
            }
        }

        for (var i = 0; i < wires.Length; i++)
        {
            var wire = wires[i];
            wire.Index = i;
            wire.IsDirect = !wire.From.IsLater && wire.From.Node.IsParallel && wire.To.IsParallel && wire.From.Node.Level == wire.To.Level;
        }

        foreach (var port in sorted.SelectMany(node => node.Outputs))
        {
            port.Wires = [.. wires.Where(wire => wire.From == port)];
            port.IsCollected = port.Wires.Any(wire => !wire.IsDirect);
        }

        Warn(sorted, wires);
        return new FlowPlan(flow, [.. sorted], wires);
    }

    /// <summary>Puts every box behind those it gets something from. Boxes that do not depend on each other stay sorted by name.</summary>
    private List<PlanNode>? Sort()
    {
        var needs = _nodes.ToDictionary(node => node, _ => new HashSet<PlanNode>());
        foreach (var wire in _wires.Where(wire => !wire.From.Type.Outputs[wire.Output].Later))
        {
            needs[wire.To].Add(wire.From);
        }

        var next = needs.SelectMany(pair => pair.Value.Select(from => (From: from, To: pair.Key))).ToLookup(pair => pair.From, pair => pair.To);
        var ready = new SortedSet<PlanNode>(needs.Where(pair => pair.Value.Count == 0).Select(pair => pair.Key), Comparer<PlanNode>.Create((a, b) => string.CompareOrdinal(a.Name, b.Name)));
        var sorted = new List<PlanNode>();
        while (ready.Min is { } node)
        {
            ready.Remove(node);
            sorted.Add(node);
            foreach (var after in next[node])
            {
                if (needs[after].Remove(node) && needs[after].Count == 0)
                {
                    ready.Add(after);
                }
            }
        }

        if (sorted.Count == _nodes.Count)
        {
            return sorted;
        }

        // Every box that is left waits for another one that is left. Going from one to the next must come back to itself.
        var circle = new List<PlanNode>();
        for (var node = needs.First(pair => pair.Value.Count > 0).Key; !circle.Contains(node); node = needs[node].OrderBy(from => from.Name, StringComparer.Ordinal).First(from => needs[from].Count > 0))
        {
            circle.Add(node);
        }

        var last = needs[circle[^1]].OrderBy(from => from.Name, StringComparer.Ordinal).First(from => needs[from].Count > 0);
        circle = [.. circle.Skip(circle.IndexOf(last)).Reverse()];
        Error(circle[0].Name, $"These wires lead in a circle within one moment: {string.Join(" → ", circle.Append(circle[0]))}.",
            "Put a box that sends later into it, such as \"wait\".");
        return null;
    }

    /// <summary>Finds out what goes through ports that take everything: what comes out is of the kind that went in.</summary>
    private Dictionary<(PlanNode, int), FlowKind> WorkOutKinds(List<PlanNode> sorted)
    {
        var kinds = sorted.SelectMany(node => node.Type.Outputs.Select((port, index) => (Key: (node, index), port.Kind))).ToDictionary(pair => pair.Key, pair => pair.Kind);
        var entering = _wires.ToLookup(wire => wire.To);
        bool hasChanged;
        do
        {
            // More than once, because wires from ports that send later can lead back.
            hasChanged = false;
            foreach (var node in sorted)
            {
                foreach (var wire in entering[node])
                {
                    if (node.InputKinds[wire.Input] == FlowKind.Any && kinds[(wire.From, wire.Output)] is var kind and not FlowKind.Any)
                    {
                        node.InputKinds[wire.Input] = kind;
                        hasChanged = true;
                    }
                }

                var inferred = node.InputKinds.Where((_, index) => node.Type.Inputs[index] is { Kind: FlowKind.Any, When: false }).FirstOrDefault(kind => kind != FlowKind.Any);
                for (var i = 0; i < node.Type.Outputs.Length; i++)
                {
                    if (kinds[(node, i)] == FlowKind.Any && inferred != FlowKind.Any)
                    {
                        kinds[(node, i)] = inferred;
                        hasChanged = true;
                    }
                }
            }
        } while (hasChanged);

        foreach (var wire in _wires)
        {
            var kind = kinds[(wire.From, wire.Output)];
            var wanted = wire.To.InputKinds[wire.Input];
            var input = wire.To.Type.Inputs[wire.Input];
            var label = $"{wire.From.Name}.{wire.From.Type.Outputs[wire.Output].Name}";
            if (input.When || kind == FlowKind.Any)
            {
                continue;
            }

            if (input.Kind == FlowKind.Any && kind != wanted)
            {
                Error(wire.To.Name, $"Its input \"{input.Name}\" gets {kind} from {label} and {wanted} from another box.",
                    "A box that takes every kind can only take one at a time. Use two boxes.");
            }
            else if (!Fits(kind, wanted))
            {
                Error(wire.To.Name, $"Its input \"{input.Name}\" needs {wanted}, but {label} sends {kind}.",
                    kind == FlowKind.Cell && wanted == FlowKind.Block ? "\"cells-to-blocks\" makes blocks of cells."
                    : kind == FlowKind.Space ? "A space is a part of a living object and not a place in a level." : null);
            }
        }

        foreach (var key in kinds.Keys.Where(key => kinds[key] == FlowKind.Any).ToList())
        {
            kinds[key] = FlowKind.Number; // Nothing gets there, so it does not matter.
        }

        return kinds;
    }

    private static bool Fits(FlowKind kind, FlowKind wanted)
    {
        return kind == wanted || wanted is FlowKind.Any or FlowKind.Number || (wanted == FlowKind.Place && kind is FlowKind.Block or FlowKind.Cell);
    }

    private void Warn(List<PlanNode> nodes, PlanWire[] wires)
    {
        var reached = wires.Select(wire => wire.To).ToHashSet();
        foreach (var node in nodes.Where(node => !node.IsSource && !reached.Contains(node) && !(node.Type.Info.Name == FlowFiles.InputNode && !node.Name.Contains('/'))))
        {
            _problems.Add(new FlowProblem(node.Name, "Nothing leads to it, so it never does anything.", null, false));
        }
    }

    private string Similar(string name)
    {
        var parts = name.Split('-', ' ', '_');
        var similar = types.Keys.Where(known => parts.Any(part => part.Length > 2 && known.Contains(part, StringComparison.OrdinalIgnoreCase))).Order(StringComparer.Ordinal).ToList();
        return similar.Count > 0 ? $"Did you mean {string.Join(", ", similar)}?" : "flow-boxes lists what there is. A flow is written with its path, such as \"flows/spread.flow\".";
    }
}
