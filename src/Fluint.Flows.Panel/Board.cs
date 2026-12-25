//
// Board.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Values;

namespace Fluint.Flows.Panel;

/// <summary>The flow that is shown, as the canvas and the controls beside it need it, and the only way of the panel to change it.</summary>
/// <remarks>
///     What has to survive a swap of this module is in <see cref="FlowDesk" />; everything here can be made anew at any moment. The
///     rules for a change are those of <see cref="IFlowEditor" />, the same as for commands.
/// </remarks>
internal sealed class Board(LevelWorkspace workspace, IFlowEditor editor)
{
    /// <summary>Who does something with the mouse, in the history of the flow.</summary>
    private const string Person = "You";

    // Every change goes into the file, and living things grow again. More often than this a hand cannot see it.
    private static readonly TimeSpan WriteEvery = TimeSpan.FromMilliseconds(80);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private object? _facesOf;
    private object? _nodes;

    // After a swap of this module the numbers begin again, and must not be taken for the drag before it.
    private readonly Guid _hand = Guid.NewGuid();
    private Wish? _wish;
    private TimeSpan _written;
    private int _strokes;

    public FlowView View => workspace.Flows.View;

    public IFlowEditor Editor => editor;

    /// <summary>Null while no flow is open.</summary>
    public FlowDrawing? Drawing
    {
        get;
        private set;
    }

    /// <summary>By the name of the box.</summary>
    public IReadOnlyDictionary<string, FlowBoxShape> Shapes
    {
        get;
        private set;
    } = new Dictionary<string, FlowBoxShape>();

    public IReadOnlyList<Strand> Strands
    {
        get;
        private set;
    } = [];

    /// <summary>What is wrong with a box, by its name. A box with other boxes has the mistakes of all of them.</summary>
    public IReadOnlyDictionary<string, ScriptProblem> Wrong
    {
        get;
        private set;
    } = new Dictionary<string, ScriptProblem>();

    /// <summary>Where boxes are while they are dragged. The file gets it at the end.</summary>
    public Dictionary<string, Vector2> Moved
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>The wire that is selected, as the two ends that <see cref="CutFlow" /> takes.</summary>
    public (string From, string To)? Wire
    {
        get;
        set;
    }

    /// <summary>What the person has to know, until they do something else.</summary>
    public (string Text, bool IsProblem)? Message
    {
        get;
        private set;
    }

    // Agents press controls inside of a command.
    public static string By => CommandContext.Current?.Caller.ToString() ?? Person;

    public static bool IsForAgent => CommandContext.Current != null;

    /// <summary>The one box that is selected, or null.</summary>
    public FlowBox? Chosen => View.Selected.Count == 1 ? Drawing?.Flow.Find(View.Selected.First()) : null;

    /// <summary>Looks at the file. Before anything is drawn.</summary>
    public void Update()
    {
        Flush(false);
        var wanted = View.Path;
        try
        {
            Drawing = wanted == null ? null : editor.Look(wanted);
        }
        catch (LevelEditException exception)
        {
            // Deleted before it was ever read, or a name that is wrong.
            Drawing = null;
            View.Trail.RemoveAt(View.Trail.Count - 1);
            Say(exception);
        }

        if (Drawing is not { } drawing)
        {
            (Shapes, Strands, _facesOf) = (new Dictionary<string, FlowBoxShape>(), [], null);
            return;
        }

        // The boxes too: a module that was swapped can give one other settings, and the flow is the same.
        var nodes = editor.Nodes;
        if (ReferenceEquals(drawing, _facesOf) && ReferenceEquals(nodes, _nodes))
        {
            return;
        }

        (_facesOf, _nodes) = (drawing, nodes);
        Shapes = FlowBoxShape.Of(drawing.Flow, nodes);
        Wrong = drawing.Problems.Where(problem => problem.Box.Length > 0).GroupBy(problem => problem.Box.Split('/')[0])
            .ToDictionary(problems => problems.Key, problems => problems.OrderByDescending(problem => problem.IsError).First(), StringComparer.Ordinal);
        Strands = Strand.Of(drawing.Flow, Shapes);
        Route();
        View.Selected.RemoveWhere(name => drawing.Flow.Find(name) == null);
        Wire = Wire is { } wire && Strands.Any(strand => strand.Ends == wire) ? wire : null;
    }

    public Vector2 PlaceOf(string box)
    {
        return Moved.TryGetValue(box, out var moved) ? moved : Drawing!.Places[box];
    }

    /// <summary>Lays the wires anew, after boxes have moved.</summary>
    public void Route()
    {
        Strand.Route(Strands, Shapes, PlaceOf);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Changing it
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Makes changes as one step. When they are refused, the panel says why.</summary>
    public bool Do(IReadOnlyList<FlowChange> changes, string? label = null, string? stroke = null)
    {
        Flush(true);
        return changes.Count == 0 || Try(() => editor.Change(Drawing!.Path, changes, By, label, stroke));
    }

    public bool Do(params FlowChange[] changes)
    {
        return Do(changes, null);
    }

    /// <summary>Sets a setting of a box, or of the flow when there is no box. While a number is dragged, only as often as it makes sense.</summary>
    /// <param name="box">The name of the box, or null.</param>
    /// <param name="setting">The setting.</param>
    /// <param name="json">The value, or null for the default.</param>
    /// <param name="isContinuing">Whether this goes on with the drag of the last call.</param>
    public void Set(string? box, string setting, string? json, bool isContinuing)
    {
        if (!isContinuing || _wish is not { } last || last.Box != box || last.Setting != setting)
        {
            Flush(true);
            _strokes++;
        }

        _wish = new Wish(box, setting, json);
        Flush(IsForAgent || !isContinuing);
    }

    /// <summary>The value of a setting of a box as the person sees it, also when it is not in the file yet. Null for the default.</summary>
    public string? ValueOf(string? box, string setting)
    {
        return _wish is { IsWritten: false } wish && wish.Box == box && wish.Setting == setting ? wish.Json
            : box == null ? Drawing!.Flow.Settings[setting] : Drawing!.Flow.Find(box)?.Settings[setting];
    }

    public void Undo()
    {
        Flush(true);
        if (Drawing is { Undo.Count: > 0 })
        {
            Try(() => editor.Undo(Drawing.Path, By));
        }
    }

    public void Redo()
    {
        Flush(true);
        if (Drawing is { Redo.Count: > 0 })
        {
            Try(() => editor.Redo(Drawing.Path, By));
        }
    }

    public bool Try(Action action)
    {
        try
        {
            action();
            Message = null;
            return true;
        }
        catch (LevelEditException exception)
        {
            Say(exception);
            return false;
        }
        finally
        {
            _facesOf = null;
            if (View.Path != null)
            {
                Refresh();
            }
        }
    }

    public void Say(string text, bool isProblem = false)
    {
        Message = (text, isProblem);
    }

    public void Say(LevelEditException exception)
    {
        Say($"{exception.Message} {exception.Hint}".TrimEnd(), true);
    }

    public void Forget()
    {
        Message = null;
    }

    // So that what follows in the same frame sees what was just done.
    private void Refresh()
    {
        var message = Message;
        Update();
        Message = message ?? Message;
    }

    private void Flush(bool now)
    {
        if (_wish is not { IsWritten: false } wish || (!now && _clock.Elapsed - _written < WriteEvery))
        {
            return;
        }

        _wish = wish with { IsWritten = true };
        _written = _clock.Elapsed;
        if (Drawing is not { } drawing)
        {
            return;
        }

        var set = wish.Json == null ? null : PropertyMap.Empty.With(wish.Setting, wish.Json);
        string[]? unset = wish.Json == null ? [wish.Setting] : null;
        FlowChange change = wish.Box == null ? new SetFlow(Settings: set, Unset: unset) : new SetFlowBox(wish.Box, set, unset);
        Try(() => editor.Change(drawing.Path, [change], By, null, $"{_hand} {_strokes}"));
    }

    // ---------------------------------------------------------------------------------------------------------
    // What several places do
    // ---------------------------------------------------------------------------------------------------------

    public void Select(IEnumerable<string> boxes)
    {
        View.Selected.Clear();
        View.Selected.UnionWith(boxes);
        Wire = null;
    }

    public void Remove()
    {
        if (Wire is { } wire)
        {
            Do(new CutFlow(wire.From, wire.To));
        }
        else if (View.Selected.Count > 0)
        {
            Do([.. View.Selected.Order(StringComparer.Ordinal).Select(name => new RemoveFlowBox(name))]);
        }
    }

    public void Copy()
    {
        if (View.Selected.Count > 0)
        {
            // An array, because it outlives this module, and [..] would be a type of it.
            View.Copied = Drawing!.Flow.Boxes.Where(box => View.Selected.Contains(box.Name)).Select(box => box with
            {
                Position = Drawing.Places[box.Name], Wires = [.. box.Wires.Where(wire => View.Selected.Contains(wire.To))]
            }).ToArray();
        }
    }

    /// <summary>Puts the copied boxes in, with new names, and selects them.</summary>
    /// <param name="middle">Where to, or null for a little beside where they came from.</param>
    public void Paste(Vector2? middle)
    {
        var copied = View.Copied;
        if (copied.Count == 0)
        {
            return;
        }

        var low = copied.Aggregate(copied[0].Position, (least, box) => Vector2.Min(least, box.Position));
        var high = copied.Aggregate(copied[0].Position, (most, box) => Vector2.Max(most, box.Position + new Vector2(FlowBoxShape.Width, 60)));
        var by = middle is { } at ? Rounded(at - (low + high) / 2) : new Vector2(30, 30);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var box in copied)
        {
            names[box.Name] = FreeName(box.Name, names.Values);
        }

        List<FlowChange> changes = [.. copied.Select(box => new AddFlowBox(box.Node, names[box.Name], box.Position + by, box.Settings))];
        changes.AddRange(copied.SelectMany(box => box.Wires.Select(wire => new ConnectFlow($"{names[box.Name]}.{wire.Port}", $"{names[wire.To]}.{wire.ToPort}"))));
        if (Do(changes))
        {
            Select(names.Values);
        }
    }

    /// <summary>Adds a box and, when it came from a wire that was pulled there, connects it.</summary>
    public void Add(string node, Vector2? at, End? pulled)
    {
        var info = editor.Nodes.GetValueOrDefault(node);
        var name = FreeName(FlowFiles.IsFlow(node) ? FlowFiles.NameOf(node) : node, []);
        var place = at ?? FreePlace();
        List<FlowChange> changes = [];
        if (pulled is { } end && info != null && PortFor(info, end) is { } port)
        {
            var index = (end.IsOutput ? info.Inputs : info.Outputs).ToList().IndexOf(port);
            // So that the port lies where the wire was let go.
            place -= new Vector2(end.IsOutput ? 0 : FlowBoxShape.Width, new FlowBoxShape(null!, info, info.Inputs, info.Outputs, [], 0).InputAt(index).Y);
            changes.Add(end.IsOutput ? new ConnectFlow($"{end.Box}.{end.Port}", $"{name}.{port.Name}") : new ConnectFlow($"{name}.{port.Name}", $"{end.Box}.{end.Port}"));
        }

        changes.Insert(0, new AddFlowBox(node, name, Rounded(place)));
        if (Do(changes, $"Add \"{name}\""))
        {
            Select([name]);
        }
    }

    /// <summary>Puts the selected boxes into a new flow, and one box with it in their place.</summary>
    /// <param name="name">The name of the new flow, or null for any.</param>
    public void Gather(string? name)
    {
        var known = editor.Nodes;
        var into = FlowFiles.PathFor(name ?? "part");
        for (var number = 2; name == null && known.ContainsKey(into); number++)
        {
            into = FlowFiles.PathFor($"part {number}");
        }

        Flush(true);
        var before = Drawing!.Flow;
        if (Try(() => editor.Gather(Drawing.Path, [.. View.Selected.Order(StringComparer.Ordinal)], into, By)))
        {
            Select(Drawing.Flow.Boxes.Where(box => box.Node == into && before.Find(box.Name)?.Node != into).Select(box => box.Name));
        }
    }

    /// <summary>Makes a setting of a box one of the whole flow, with the value it has now.</summary>
    public void Lift(string box, ValueInfo setting)
    {
        var (known, name) = (Drawing!.Flow.Settings, setting.Name);
        for (var number = 2; known[name] != null; number++)
        {
            name = $"{setting.Name}_{number}";
        }

        var value = ValueOf(box, setting.Name) ?? setting.Default ?? "\"\"";
        Do([new SetFlow(Settings: PropertyMap.Empty.With(name, value)), new SetFlowBox(box, PropertyMap.Empty.WithText(setting.Name, $"${name}"))], $"Make \"{name}\" a setting of the flow");
    }

    /// <summary>The first port of a box that a wire from this end can lead to, or null.</summary>
    public FlowPort? PortFor(FlowNodeInfo info, End end)
    {
        if (Shapes.GetValueOrDefault(end.Box) is not { } shape)
        {
            return null;
        }

        if (end.IsOutput)
        {
            var kind = shape.Outputs.FirstOrDefault(port => port.Name == end.Port)?.Kind ?? FlowKind.Any;
            var fitting = info.Inputs.Where(input => !input.Everything && (input.When || kind == FlowKind.Any || FlowKinds.Fits(kind, input.Kind))).ToList();
            return fitting.Find(input => !input.When) ?? fitting.FirstOrDefault();
        }

        return shape.Inputs.FirstOrDefault(port => port.Name == end.Port) is not { Everything: false } wanted ? null
            : info.Outputs.FirstOrDefault(output => wanted.When || output.Kind == FlowKind.Any || FlowKinds.Fits(output.Kind, wanted.Kind));
    }

    public string FreeName(string wanted, IEnumerable<string> taken)
    {
        var used = Drawing!.Flow.Boxes.Select(box => box.Name).Concat(taken).ToHashSet(StringComparer.Ordinal);
        var name = wanted;
        for (var number = 2; used.Contains(name); number++)
        {
            // "count 2" becomes "count 3" and not "count 2 2".
            var end = wanted.LastIndexOf(' ');
            name = $"{(end > 0 && int.TryParse(wanted.AsSpan(end + 1), out _) ? wanted[..end] : wanted)} {number}";
        }

        return name;
    }

    // Below everything, at the left, for somebody who has not pointed anywhere.
    private Vector2 FreePlace()
    {
        return Drawing!.Flow.Boxes.Length == 0 ? Vector2.Zero
            : new Vector2(Drawing.Places.Values.Min(place => place.X), Shapes.Max(shape => Drawing.Places[shape.Key].Y + shape.Value.Size.Y) + 30);
    }

    public static Vector2 Rounded(Vector2 place)
    {
        return new Vector2(MathF.Round(place.X / 10) * 10, MathF.Round(place.Y / 10) * 10);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Going in and out
    // ---------------------------------------------------------------------------------------------------------

    public void GoInto(FlowBox box)
    {
        Flush(true);
        View.Trail.Add(new FlowPlace(box.Node, box.Name));
        Select([]);
        Message = null;
        Update();
    }

    /// <summary>Goes back to a place on the way, by its number, and selects the box that was left.</summary>
    public void GoTo(int place)
    {
        Flush(true);
        if (place + 1 >= View.Trail.Count)
        {
            return;
        }

        var left = View.Trail[place + 1].Box;
        View.Trail.RemoveRange(place + 1, View.Trail.Count - place - 1);
        Select(left == null ? [] : [left]);
        Message = null;
        Update();
    }

    /// <summary>In front of the names of the boxes of this flow, when the outermost one runs: <c>branches/inner/</c>.</summary>
    public string Prefix => string.Concat(View.Trail.Skip(1).Select(place => $"{place.Box}/"));

    private sealed record Wish(string? Box, string Setting, string? Json, bool IsWritten = false);
}

/// <summary>One end of a wire that is being pulled.</summary>
internal readonly record struct End(string Box, string Port, bool IsOutput);
