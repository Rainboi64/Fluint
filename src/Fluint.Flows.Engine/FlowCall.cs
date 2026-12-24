//
// FlowCall.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Flows.Engine;

/// <summary>What one part of the work of a tick leads to. Kept apart until all parts are done, then put together in their order.</summary>
internal sealed class PartResult
{
    /// <summary>What goes to a later stage, by <see cref="PlanPort.Index" />.</summary>
    public Dictionary<int, FlowOutput> Ports
    {
        get;
    } = [];

    /// <summary>What is written into the grid, by layer.</summary>
    public Dictionary<int, FlowOutput> Layers
    {
        get;
    } = [];

    public List<Request> Requests
    {
        get;
    } = [];

    public List<LaterThing> Later
    {
        get;
    } = [];

    public List<GrownPiece> Pieces
    {
        get;
    } = [];

    public List<(PlanNode Node, long After)> Wakes
    {
        get;
    } = [];

    public void Clear()
    {
        foreach (var output in Ports.Values)
        {
            output.Clear();
        }

        foreach (var output in Layers.Values)
        {
            output.Clear();
        }

        Requests.Clear();
        Pieces.Clear();
        Later.Clear();
        Wakes.Clear();
    }
}

internal readonly record struct LaterThing(int Port, long After, FlowKind Kind, int Id, double Value, FlowPose Pose, SpaceForm? Form);

internal readonly record struct GrownPiece(PlanNode Node, SpaceForm Form, string Prefab, string Material);

/// <summary>A box in use: its view of the run, and its outputs. Each core has its own for every box.</summary>
internal sealed class FlowCall : IFlow, IFlowChanges, IFlowGrid
{
    private readonly FlowBatch[] _inputs;
    private readonly PlanNode _node;
    private readonly Simulation _run;
    private List<int>? _found;
    private PartResult _result = null!;
    private ulong _seed;

    public FlowCall(Simulation run, PlanNode node)
    {
        _run = run;
        _node = node;
        _inputs = new FlowBatch[node.InputKinds.Length];
        Outputs = [.. node.Outputs.Select(port => new FlowOutput(port.Label, port.Kind, run.Limits.ThingsPerWire))];
    }

    public FlowOutput[] Outputs
    {
        get;
    }

    public long Ticks
    {
        get;
        set;
    }

    public object Settings => _node.Settings;

    public double Time => FlowTime.ToSeconds(_run.Now);

    public CancellationToken Stopping => _run.Stopping;

    public GrownFrom? GrownFrom => _run.GrownFrom;

    public SurfacePoint On(Vector3 point)
    {
        return Ask(point, Vector3.Zero) ?? new SurfacePoint(point, new Vector3(0, 1, 0));
    }

    public SurfacePoint? On(Vector3 point, Vector3 along)
    {
        return IsFinite(along) && along.LengthSquared() > 1e-12 ? Ask(point, along)
            : throw Mistake("It looks for a place on what the object grows on, but not in any direction.", "This is a mistake in the box.");
    }

    private SurfacePoint? Ask(Vector3 point, Vector3 along)
    {
        if (!IsFinite(point))
        {
            throw Mistake("It looks for a place on what the object grows on, and needs finite numbers for that.", null);
        }

        if (_run.On == null)
        {
            return new SurfacePoint(point, along == Vector3.Zero ? new Vector3(0, 1, 0) : Vector3.Normalize(along));
        }

        // The same question twice is not only quicker this way: it is also remembered once.
        var key = (point.X, point.Y, point.Z, along.X, along.Y, along.Z);
        if (_run.Asked.TryGetValue(key, out var known))
        {
            return known.Answer;
        }

        Stopping.ThrowIfCancellationRequested();
        var answer = _run.On.Find(point, along);
        _run.Asked.TryAdd(key, new SurfaceQuestion(point, along, answer));
        return answer;
    }

    public IFlowGrid Grid => _run.Grid == null ? throw Mistake("The flow has no grid.", "Add one to its first line.") : this;

    public IFlowChanges Change => _node.Type.ChangesLevel || _node.Type.Grows
        ? this
        : throw Mistake("It wants to change the level but does not say so.", "Its class needs [ChangesLevel].");

    public FlowGridInfo Info => _run.Grid!.Info;

    /// <summary>Sets everything back for a new call.</summary>
    /// <param name="result">Where changes go.</param>
    /// <param name="inputs">What arrived, by input.</param>
    public void Begin(PartResult result, ReadOnlySpan<FlowBatch> inputs)
    {
        inputs.CopyTo(_inputs);
        _result = result;
        _seed = Dice.Mix(Dice.Mix(_run.Seed, (ulong)_run.Now), _node.Seed);
    }

    /// <summary>The same with only one input.</summary>
    public void Begin(PartResult result, int input, in FlowBatch batch)
    {
        Array.Clear(_inputs);
        if (input >= 0)
        {
            _inputs[input] = batch;
        }

        Begin(result, _inputs);
    }

    public FlowBatch Input(string port)
    {
        return _inputs[Find(_node.Type.Inputs, port)];
    }

    public FlowOutput Output(string port)
    {
        var index = Find(_node.Type.Outputs, port);
        return !_node.Type.Outputs[index].Later
            ? Outputs[index]
            : throw Mistake($"What goes out through \"{port}\" has to be sent with flow.After.", "This is a mistake in the box.");
    }

    public void SendLater(string port, double seconds, FlowKind kind, int id, double value, in FlowPose pose, SpaceForm? form = null)
    {
        var index = Find(_node.Type.Outputs, port);
        if (!_node.Type.Outputs[index].Later)
        {
            throw Mistake($"The output \"{port}\" does not say that it sends later.", "It needs Later = true.");
        }

        var target = _node.Outputs[index];
        if ((kind != target.Kind && target.Kind is not (FlowKind.Number or FlowKind.Place)) || (target.Kind == FlowKind.Space && form == null))
        {
            throw Mistake($"{target.Label} sends {target.Kind} and not {kind}.", "This is a mistake in the box.");
        }

        CheckCount(_result.Later.Count);
        _result.Later.Add(new LaterThing(target.Index, After(seconds), target.Kind, id, value, target.Kind is FlowKind.Block or FlowKind.Place ? pose : default,
            target.Kind == FlowKind.Space ? form : null));
    }

    public void WakeAfter(double seconds)
    {
        CheckCount(_result.Wakes.Count);
        _result.Wakes.Add((_node, After(seconds)));
    }

    public double Random(int id, int draw = 0)
    {
        return Dice.ToFraction(Dice.Mix(Dice.Mix(_seed, (ulong)id), (ulong)draw));
    }

    public FlowObject ObjectOf(int id)
    {
        return _run.World.Find(id) ?? throw Mistake($"There is no object with the number {id}.", null);
    }

    public Block[] BlocksIn(LevelBounds bounds, int except, double distance)
    {
        CheckReach(distance);
        var found = _found ??= [];
        found.Clear();
        if (!_run.World.FindIn(bounds, except, found))
        {
            return [];
        }

        var blocks = new Block[found.Count];
        for (var i = 0; i < blocks.Length; i++)
        {
            blocks[i] = new Block(this, found[i], 0, ObjectOf(found[i]).Pose);
        }

        return blocks;
    }

    int IFlowGrid.LayerOf(string name)
    {
        return _run.Grid!.LayerOf(name);
    }

    double IFlowGrid.Read(int layer, int cell)
    {
        return _run.Grid!.Read(layer, cell);
    }

    void IFlowGrid.Read(int layer, in FlowBatch cells, Span<double> values)
    {
        _run.Grid!.Read(layer, cells, values);
    }

    void IFlowGrid.Around(int layer, in FlowBatch cells, FlowAround what, FlowNeighbours which, int reach, Span<double> values)
    {
        CheckReach(reach);
        _run.Grid!.Around(layer, cells, what, which, reach, values);
    }

    FlowOutput IFlowChanges.Cells(string layer)
    {
        var index = Grid.LayerOf(layer);
        if (!_result.Layers.TryGetValue(index, out var output))
        {
            _result.Layers.Add(index, output = new FlowOutput($"{_node.Name} into {layer}", FlowKind.Cell, _run.Limits.ThingsPerWire));
        }

        return output;
    }

    void IFlowChanges.Move(int block, FlowPose pose, bool needsRoom)
    {
        CheckPose(pose);
        Ask(new Request(RequestKind.Move, _node, Existing(block), pose, needsRoom));
    }

    void IFlowChanges.Remove(int block)
    {
        Ask(new Request(RequestKind.Remove, _node, Existing(block)));
    }

    void IFlowChanges.SetMaterial(int block, string material)
    {
        Ask(new Request(RequestKind.Material, _node, Existing(block), Text: material));
    }

    void IFlowChanges.SetClass(int block, string className)
    {
        Ask(new Request(RequestKind.Class, _node, Existing(block), Text: className));
    }

    void IFlowChanges.SetProperty(int block, string property, double value)
    {
        if (string.IsNullOrWhiteSpace(property) || !double.IsFinite(value))
        {
            throw Mistake($"The property \"{property}\" cannot be {value.ToString(CultureInfo.InvariantCulture)}.", "It needs a name and a finite number.");
        }

        Ask(new Request(RequestKind.Property, _node, Existing(block), Text: property, Number: value));
    }

    void IFlowChanges.Place(FlowShape shape)
    {
        CheckShape(shape);
        Ask(new Request(RequestKind.Place, _node, Shape: shape));
    }

    void IFlowChanges.Show(IReadOnlyList<FlowShape> shapes)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if (_node.IsParallel || _result.Requests.Exists(request => request.Kind == RequestKind.Show))
        {
            throw Mistake("Show says everything a box shows, so it can be called once in a tick, by a box without [Reach].", "This is a mistake in the box.");
        }

        CheckCount(shapes.Count);
        foreach (var shape in shapes)
        {
            CheckShape(shape);
        }

        Ask(new Request(RequestKind.Show, _node, Shapes: [.. shapes]));
    }

    void IFlowChanges.Grow(in Space space, string material, string prefab)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(prefab);
        if (!_node.Type.Grows || _run.GrownFrom == null)
        {
            throw Mistake("It wants to grow a piece of a living object, but the flow runs on a level.", _node.Type.Grows ? "Use grow of level-edit." : "Its class needs [Grows].");
        }

        var (place, size) = (space.Place, space.Size);
        if (!IsFinite(place.Position) || !float.IsFinite(place.Rotation.X + place.Rotation.Y + place.Rotation.Z + place.Rotation.W) || !IsFinite(size))
        {
            throw Mistake($"The piece \"{space.Name}\" needs finite numbers.", null);
        }

        if (size.X < 0.001 || size.Y < 0.001 || size.Z < 0.001)
        {
            throw Mistake($"The piece \"{space.Name}\" would be less than 1 mm large.", "Give the space a size first, or stop before it gets this small.");
        }

        if (space.Name.Path.Length > PieceName.Longest)
        {
            throw Mistake("The name of a piece has become too long.", "Is it growing without end?");
        }

        CheckCount(_result.Pieces.Count);
        _result.Pieces.Add(new GrownPiece(_node, space.Form, prefab, material));
    }

    private static bool IsFinite(Vector3 vector)
    {
        return float.IsFinite(vector.X) && float.IsFinite(vector.Y) && float.IsFinite(vector.Z);
    }

    private int Find(FlowPort[] ports, string name)
    {
        // Nearly always the very same text, because both come from the source of the box.
        for (var i = 0; i < ports.Length; i++)
        {
            if (ReferenceEquals(ports[i].Name, name))
            {
                return i;
            }
        }

        for (var i = 0; i < ports.Length; i++)
        {
            if (ports[i].Name == name)
            {
                return i;
            }
        }

        throw Mistake($"It uses the port \"{name}\", which it does not declare.", "This is a mistake in the box.");
    }

    private long After(double seconds)
    {
        return seconds is >= 0 and <= FlowTime.Longest
            ? FlowTime.From(seconds)
            : throw Mistake($"Nothing can be sent {seconds.ToString(CultureInfo.InvariantCulture)} seconds later.", null);
    }

    private int Existing(int block)
    {
        return ObjectOf(block).Number;
    }

    private void Ask(in Request request)
    {
        if (_run.GrownFrom != null)
        {
            throw Mistake("It wants to change the level, but the flow grows a living object, which only consists of its own pieces.", null);
        }

        CheckCount(_result.Requests.Count);
        _result.Requests.Add(request);
    }

    private void CheckCount(int count)
    {
        if (count >= _run.Limits.WaitingThings)
        {
            throw new FlowException(_node.Name, $"It wants more than {_run.Limits.WaitingThings} things at once.", "The limit is in the settings of flows.");
        }

        if ((count & 255) == 255)
        {
            Stopping.ThrowIfCancellationRequested();
        }
    }

    private void CheckReach(double distance)
    {
        if (distance > _node.Reach + 1e-4)
        {
            throw Mistake(string.Create(CultureInfo.InvariantCulture, $"It looks {distance:0.###} far, but says that it only looks {_node.Reach:0.###}."),
                "Its [Reach] has to be as large as the furthest look, or be left out.");
        }
    }

    private void CheckPose(in FlowPose pose)
    {
        if (!IsFinite(pose.Position) || !float.IsFinite(pose.Direction))
        {
            throw Mistake("A place needs finite numbers.", null);
        }
    }

    private void CheckShape(in FlowShape shape)
    {
        CheckPose(shape.Pose);
        if (!IsFinite(shape.Size) || shape.Size.X < 0 || shape.Size.Y < 0 || shape.Size.Z < 0)
        {
            throw Mistake("The size of a block needs finite numbers of at least 0.", null);
        }

        var isPoint = shape.Size.X == 0 && shape.Size.Y == 0 && shape.Size.Z == 0;
        if (isPoint ? string.IsNullOrEmpty(shape.Class) : shape.Size.X < 0.001 || shape.Size.Y < 0.001 || shape.Size.Z < 0.001)
        {
            throw Mistake("A block is at least 1 mm large in every direction. One without a size needs a class.", null);
        }
    }

    private FlowException Mistake(string message, string? hint)
    {
        return new FlowException(_node.Name, message, hint);
    }
}
