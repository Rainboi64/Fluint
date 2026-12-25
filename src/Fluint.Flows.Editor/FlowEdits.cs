//
// FlowEdits.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Flows.Editor;

/// <summary>What each <see cref="FlowChange" /> does to a flow.</summary>
/// <remarks>
///     A flow that is not whole yet is fine: a box without its layer, a setting that nobody uses. Refused is only what is a
///     mistake in itself, such as a wire that does not fit. What fits is not decided here: the same check as before a run looks
///     at the flow without and with the change, and what it says anew is the reason.
/// </remarks>
internal sealed class FlowEdits(string path, IReadOnlyDictionary<string, FlowNodeInfo> nodes, IFlowRunner runner, IFlowFormat format)
{
    public static string LabelOf(IReadOnlyList<FlowChange> changes)
    {
        return changes switch
        {
            [AddFlowBox add] => $"Add \"{add.Name ?? FlowFiles.NameOf(add.Box)}\"",
            [RemoveFlowBox remove] => $"Remove \"{remove.Name}\"",
            [MoveFlowBox move] => $"Move \"{move.Name}\"",
            [RenameFlowBox rename] => $"Rename \"{rename.Name}\" to \"{rename.To}\"",
            [SetFlowBox set] => $"Set {Names(set.Settings, set.Unset)} of \"{set.Name}\"",
            [ConnectFlow connect] => $"Connect {connect.From} to {connect.To}",
            [CutFlow cut] => $"Cut {cut.From} from {cut.To}",
            [SetFlow set] => $"Set {string.Join(", ", new[] { set.About == null ? "" : "the text", set.Beat == null ? "" : "the beat", set.Grid == null ? "" : "the grid", Names(set.Settings, set.Unset) }.Where(name => name.Length > 0))} of the flow",
            [TidyFlow] => "Tidy up",
            _ when changes.All(change => change is MoveFlowBox) => $"Move {changes.Count} boxes",
            _ when changes.All(change => change is RemoveFlowBox) => $"Remove {changes.Count} boxes",
            _ when changes.All(change => change is AddFlowBox or ConnectFlow) && changes.Count(change => change is AddFlowBox) is > 0 and var added => $"Add {added} box{(added == 1 ? "" : "es")}",
            _ => $"{changes.Count} changes"
        };

        static string Names(PropertyMap? set, IReadOnlyList<string>? unset)
        {
            return string.Join(", ", (set ?? PropertyMap.Empty).Select(setting => setting.Key).Concat(unset ?? []));
        }
    }

    /// <summary>The box and the port of the end of a wire. The last dot counts, as in the file.</summary>
    public static (string Box, string Port) EndOf(string end, string usual)
    {
        var dot = end.LastIndexOf('.');
        return dot < 0 ? (end, usual) : (end[..dot], end[(dot + 1)..]);
    }

    /// <summary>A name that no box has yet: <c>count</c>, <c>count 2</c>, <c>count 3</c>.</summary>
    public static string FreeName(string wanted, Func<string, bool> isTaken)
    {
        var name = wanted;
        for (var number = 2; isTaken(name); number++)
        {
            name = $"{wanted} {number}";
        }

        return name;
    }

    public FlowDocument Apply(FlowDocument flow, FlowChange change)
    {
        return change switch
        {
            AddFlowBox add => Add(flow, add),
            RemoveFlowBox remove => Remove(flow, Need(flow, remove.Name)),
            MoveFlowBox move => Replace(flow, Need(flow, move.Name) with { Position = Finite(move.At) }),
            RenameFlowBox rename => Rename(flow, Need(flow, rename.Name), rename.To),
            SetFlowBox set => Set(flow, Need(flow, set.Name), set),
            ConnectFlow connect => Connect(flow, connect),
            CutFlow cut => Cut(flow, cut),
            SetFlow set => Set(flow, set),
            TidyFlow => Tidy(flow),
            _ => throw new LevelEditException("invalid_change", $"{change?.GetType().Name ?? "Nothing"} is no change of a flow.")
        };
    }

    public static ScriptProblem? WhyNot(FlowDocument flow, IReadOnlyDictionary<string, FlowNodeInfo> nodes, (string Box, string Port) from, (string Box, string Port) to)
    {
        if (flow.Find(from.Box) is not { } source || flow.Find(to.Box) is not { } target)
        {
            var missing = flow.Find(from.Box) == null ? from.Box : to.Box;
            return new ScriptProblem("", $"There is no box \"{missing}\".", flow.Boxes.Length == 0 ? "The flow has none yet." : $"There are {Listed(flow.Boxes.Select(box => box.Name))}.");
        }

        if (nodes.GetValueOrDefault(source.Node) is not { } sends || nodes.GetValueOrDefault(target.Node) is not { } gets)
        {
            var unknown = nodes.ContainsKey(source.Node) ? target : source;
            return new ScriptProblem(unknown.Name, $"Nobody knows the ports of \"{unknown.Name}\", because there is no box \"{unknown.Node}\".", "Its module may be missing.");
        }

        if (sends.Outputs.FirstOrDefault(port => port.Name == from.Port) is not { } output)
        {
            return NoPort(from, "output", sends.Outputs);
        }

        if (gets.Inputs.FirstOrDefault(port => port.Name == to.Port) is not { } input)
        {
            return NoPort(to, "input", gets.Inputs);
        }

        if (input.Everything)
        {
            return new ScriptProblem(to.Box, $"No wire can lead to {to.Box}.{to.Port}, because that gets everything there is.");
        }

        return input.When || output.Kind == FlowKind.Any || FlowKinds.Fits(output.Kind, input.Kind) ? null
            : new ScriptProblem(to.Box, $"Its input \"{input.Name}\" needs {input.Kind}, but {from.Box}.{from.Port} sends {output.Kind}.", FlowKinds.HintFor(output.Kind, input.Kind));

        static ScriptProblem NoPort((string Box, string Port) end, string what, IReadOnlyList<FlowPort> ports)
        {
            return new ScriptProblem(end.Box, $"\"{end.Box}\" has no {what} \"{end.Port}\".", ports.Count == 0 ? $"It has no {what}s." : $"It has {Listed(ports.Select(port => port.Name))}.");
        }
    }

    private FlowDocument Add(FlowDocument flow, AddFlowBox add)
    {
        if (string.IsNullOrWhiteSpace(add.Box) || !nodes.TryGetValue(add.Box, out var info))
        {
            var similar = nodes.Keys.Where(name => add.Box?.Split('-', ' ', '_').Any(part => part.Length > 2 && name.Contains(part, StringComparison.OrdinalIgnoreCase)) == true).ToList();
            throw new LevelEditException("unknown_box", $"There is no box \"{add.Box}\".", similar.Count > 0 ? $"Did you mean {Listed(similar)}?" : "flow-boxes lists what there is. A flow is written with its path, such as \"flows/spread.flow\".");
        }

        var name = add.Name?.Trim() ?? FreeName(info.IsFlow ? FlowFiles.NameOf(add.Box) : add.Box, taken => flow.Find(taken) != null);
        CheckName(flow, name);
        if (info.IsFlow)
        {
            RefuseWhatIsNew(flow with { Boxes = [] }, flow with { Boxes = [Bare(name)] }, problem => problem.Message.Contains("inside of itself", StringComparison.Ordinal));
        }

        var at = add.At ?? (flow.Boxes.Length == 0 ? Vector2.Zero
            : new Vector2(flow.Boxes.Min(box => box.Position.X), FlowBoxShape.Of(flow, nodes).Values.Max(shape => shape.Box.Position.Y + shape.Size.Y) + FlowBoxShape.RowHeight * 2));
        var next = flow with { Boxes = flow.Boxes.Add(Bare(name) with { Position = Finite(at) }) };
        return add.Settings is { Count: > 0 } settings ? Set(next, next.Find(name)!, new SetFlowBox(name, settings)) : next;

        FlowBox Bare(string called)
        {
            return new FlowBox(called, add.Box, PropertyMap.Empty, Vector2.Zero, []);
        }
    }

    private static FlowDocument Remove(FlowDocument flow, FlowBox box)
    {
        return flow with
        {
            Boxes = [.. flow.Boxes.Where(other => other.Name != box.Name).Select(other => other with { Wires = [.. other.Wires.Where(wire => wire.To != box.Name)] })]
        };
    }

    private static FlowDocument Rename(FlowDocument flow, FlowBox box, string to)
    {
        to = to?.Trim() ?? "";
        if (to == box.Name)
        {
            return flow;
        }

        CheckName(flow, to);
        return flow with
        {
            Boxes =
            [
                .. flow.Boxes.Select(other => other with
                {
                    Name = other.Name == box.Name ? to : other.Name, Wires = [.. other.Wires.Select(wire => wire.To == box.Name ? wire with { To = to } : wire)]
                })
            ]
        };
    }

    private FlowDocument Set(FlowDocument flow, FlowBox box, SetFlowBox set)
    {
        box = box with { Settings = (set.Unset ?? []).Aggregate(box.Settings, (map, name) => map.Without(name)) };
        var settings = (set.Settings ?? PropertyMap.Empty).Aggregate(box.Settings, (map, setting) => map.With(setting.Key, setting.Value));
        if (nodes.ContainsKey(box.Node) && !settings.Equals(box.Settings))
        {
            // The box alone, so that nothing else that is not finished yet gets in the way.
            var alone = box with { Wires = [] };
            RefuseWhatIsNew(flow with { Boxes = [alone] }, flow with { Boxes = [alone with { Settings = settings }] });
        }

        return Replace(flow, box with { Settings = settings });
    }

    private FlowDocument Connect(FlowDocument flow, ConnectFlow connect)
    {
        var (from, to) = (EndOf(connect.From ?? "", "out"), EndOf(connect.To ?? "", "in"));
        if (WhyNot(flow, nodes, from, to) is { } problem)
        {
            throw Refused(problem);
        }

        var wire = new FlowWire(from.Port, to.Box, to.Port);
        if (flow.Find(from.Box)!.Wires.Contains(wire))
        {
            return flow;
        }

        // Boxes that are wrong for another reason would hide what the check says about the wire.
        var wrong = runner.Check(flow, path, false).Where(known => known.IsError).Select(known => known.Box.Split('/')[0]).ToHashSet();
        var whole = wrong.Where(name => flow.Find(name) != null).Aggregate(flow, (left, name) => Remove(left, left.Find(name)!));
        if (whole.Find(from.Box) != null && whole.Find(to.Box) != null)
        {
            RefuseWhatIsNew(whole, With(whole));
        }

        return With(flow);

        FlowDocument With(FlowDocument target)
        {
            var box = target.Find(from.Box)!;
            return Replace(target, box with { Wires = box.Wires.Add(wire) });
        }
    }

    private static FlowDocument Cut(FlowDocument flow, CutFlow cut)
    {
        var (from, to) = (EndOf(cut.From ?? "", "out"), EndOf(cut.To ?? "", "in"));
        var box = Need(flow, from.Box);
        var wires = box.Wires.RemoveAll(wire => wire.Port == from.Port && wire.To == to.Box && wire.ToPort == to.Port);
        return wires.Length == box.Wires.Length
            ? throw new LevelEditException("unknown_wire", $"No wire leads from {from.Box}.{from.Port} to {to.Box}.{to.Port}.",
                box.Wires.Length == 0 ? $"None leaves \"{box.Name}\"." : $"From \"{box.Name}\" there are {Listed(box.Wires.Select(wire => $"{wire.Port} → {wire.To}.{wire.ToPort}"))}.")
            : Replace(flow, box with { Wires = wires });
    }

    private FlowDocument Set(FlowDocument flow, SetFlow set)
    {
        var next = flow with
        {
            About = set.About ?? flow.About, Beat = set.Beat ?? flow.Beat,
            Settings = (set.Unset ?? []).Aggregate(flow.Settings, (map, name) => map.Without(name)),
            Grid = set.Grid switch
            {
                null => flow.Grid,
                { ValueKind: JsonValueKind.False or JsonValueKind.Null } => null,
                { } grid => ReadGrid(grid)
            }
        };
        if (set.Beat is { } beat && beat is not (>= 0.000001 and <= 1e6))
        {
            throw new LevelEditException("invalid_beat", "The beat cannot be this long.", "It is the time between two beats in seconds, more than 0.");
        }

        if (set.Settings is { Count: > 0 } settings)
        {
            foreach (var (name, _) in settings.Where(setting => string.IsNullOrWhiteSpace(setting.Key) || setting.Key.Length > 100))
            {
                throw new LevelEditException("invalid_name", $"\"{name}\" cannot be the name of a setting.");
            }

            var before = next;
            next = next with { Settings = settings.Aggregate(next.Settings, (map, setting) => map.With(setting.Key, setting.Value)) };
            RefuseWhatIsNew(before, next);
        }

        return next;
    }

    private FlowDocument Tidy(FlowDocument flow)
    {
        var places = FlowLayout.Tidy(flow, nodes);
        return flow with { Boxes = [.. flow.Boxes.Select(box => box with { Position = places[box.Name] })] };
    }

    /// <summary>A grid as it is written in the file. Only the format knows how, so it reads a file with nothing else in it.</summary>
    private CellGridInfo ReadGrid(JsonElement grid)
    {
        try
        {
            return format.Read(path, Encoding.UTF8.GetBytes($"{{\"fluint_flow\":1,\"grid\":{JsonSerializer.Serialize(grid)}}}")).Grid!;
        }
        catch (LevelEditException exception)
        {
            const string where = "Line 1: ";
            var start = exception.Message.IndexOf(where, StringComparison.Ordinal);
            throw new LevelEditException("invalid_grid", $"This cannot be the grid: {(start < 0 ? exception.Message : exception.Message[(start + where.Length)..])}",
                "It looks like {\"size\":[64,1,64],\"cell\":1,\"edge\":\"wrap\",\"layers\":{\"heat\":\"number\"}}.");
        }
    }

    private void RefuseWhatIsNew(FlowDocument before, FlowDocument after, Func<ScriptProblem, bool>? counts = null)
    {
        var known = runner.Check(before, path, false).ToHashSet();
        if (runner.Check(after, path, false).FirstOrDefault(problem => problem.IsError && !known.Contains(problem) && counts?.Invoke(problem) != false) is { } wrong)
        {
            throw Refused(wrong);
        }
    }

    private static LevelEditException Refused(ScriptProblem problem)
    {
        return new LevelEditException("does_not_fit", problem.Box.Length > 0 ? $"{problem.Box}: {problem.Message}" : problem.Message, problem.Hint);
    }

    private static void CheckName(FlowDocument flow, string name)
    {
        if (!FlowFiles.IsBoxName(name))
        {
            throw new LevelEditException("invalid_name", $"\"{name}\" is no name for a box.", "It has up to 100 letters, digits, spaces, - and _.");
        }

        if (flow.Find(name) != null)
        {
            throw new LevelEditException("name_taken", $"There is a box \"{name}\" already.", "Every box of a flow has a name of its own.");
        }
    }

    private static FlowBox Need(FlowDocument flow, string name)
    {
        return flow.Find(name) ?? throw new LevelEditException("unknown_box", $"There is no box \"{name}\" in the flow.",
            flow.Boxes.Length == 0 ? "It has none yet." : $"There are {Listed(flow.Boxes.Select(box => box.Name))}.");
    }

    private static FlowDocument Replace(FlowDocument flow, FlowBox box)
    {
        return flow with { Boxes = [.. flow.Boxes.Select(other => other.Name == box.Name ? box : other)] };
    }

    private static Vector2 Finite(Vector2 at)
    {
        return float.IsFinite(at.X) && float.IsFinite(at.Y) ? at : throw new LevelEditException("invalid_place", "A place is two numbers.");
    }

    private static string Listed(IEnumerable<string> names)
    {
        var all = names.ToList();
        return string.Join(", ", all.Take(20)) + (all.Count > 20 ? ", …" : "");
    }
}
