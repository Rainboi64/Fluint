//
// NodeSheet.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Nodes;

namespace Fluint.UI.Base.Panels.Nodes;

/// <summary>What is under the mouse.</summary>
/// <param name="Box">The box, or null.</param>
/// <param name="Input">Its input, by the number among those that are shown, or -1.</param>
/// <param name="Output">Its output, or -1.</param>
/// <param name="IsValue">Whether it is the value of the input and not its pin.</param>
/// <param name="Frame">The frame, or null.</param>
/// <param name="IsCorner">Whether it is the corner of the frame that changes its size.</param>
/// <param name="Wire">The wire, or null.</param>
internal readonly record struct NodeHit(string? Box = null, int Input = -1, int Output = -1, bool IsValue = false, string? Frame = null, bool IsCorner = false, NodeWire? Wire = null)
{
    public bool IsPin => Output >= 0 || (Input >= 0 && !IsValue);
    public bool IsNothing => Box == null && Frame == null && Wire == null;

    // The default of a struct would say that the mouse is at the first pin.
    public static NodeHit Nothing
    {
        get;
    } = new(null);
}

/// <summary>A wire with everything that is needed to draw it.</summary>
/// <param name="Ends">Where it leads.</param>
/// <param name="From">The pin where it begins, from the corner of its box.</param>
/// <param name="To">The pin where it ends, from the corner of its box.</param>
/// <param name="Color">0xRRGGBB.</param>
/// <param name="IsOrder">Whether it is one of the order.</param>
internal sealed record NodeStrand(NodeWire Ends, Vector2 From, Vector2 To, uint Color, bool IsOrder);

/// <summary>A drawing with all that follows from it: how large the boxes are, where the wires are, and what is at a point.</summary>
internal sealed class NodeSheet
{
    /// <summary>The upper left corner of a frame down to its text, and its corner at the lower right.</summary>
    public const float FrameTitle = 24;

    private const float Corner = 14;

    // In points of the screen, so that a pin can be hit in a small drawing too.
    private const float PinReach = 9;
    private const float WireReach = 5;

    private Dictionary<string, NodeBox> _boxes = [];
    private Dictionary<string, NodeFrame> _frames = [];
    private NodeGraph? _graph;
    private bool _isLetGo;

    public NodeGraph Graph => _graph ?? throw new InvalidOperationException("Nothing is shown yet.");

    public Dictionary<string, NodeShape> Shapes
    {
        get;
        private set;
    } = [];

    public IReadOnlyList<NodeStrand> Strands
    {
        get;
        private set;
    } = [];

    /// <summary>The inputs that a wire leads to, and the outputs that one comes from.</summary>
    public HashSet<NodeEnd> WiredInputs
    {
        get;
    } = [];

    public HashSet<NodeEnd> WiredOutputs
    {
        get;
    } = [];

    /// <summary>Where things are while they are dragged.</summary>
    public Dictionary<string, Vector2> Moved
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>The frame that is being made larger or smaller, and its size.</summary>
    public (string Frame, Vector2 Size)? Resized
    {
        get;
        set;
    }

    /// <summary>What is shown from now on. Whatever was dragged and let go is in it, or was refused.</summary>
    public void Take(NodeGraph graph)
    {
        if (_isLetGo)
        {
            Moved.Clear();
            (_isLetGo, Resized) = (false, null);
        }

        if (ReferenceEquals(graph, _graph))
        {
            return;
        }

        _graph = graph;
        _boxes = graph.Boxes.ToDictionary(box => box.Id, StringComparer.Ordinal);
        _frames = graph.Frames.ToDictionary(frame => frame.Id, StringComparer.Ordinal);
        Shapes = NodeShape.Of(graph);
        var strands = new List<NodeStrand>(graph.Wires.Length);
        foreach (var wire in graph.Wires)
        {
            // A wire to a pin that is not there has a mistake, and that is said at the box.
            if (Shapes.TryGetValue(wire.From.Box, out var from) && Shapes.TryGetValue(wire.To.Box, out var to) && from.PlaceOf(wire.From) is { } start && to.PlaceOf(wire.To) is { } end)
            {
                var pin = from.Outputs.First(pin => pin.Id == wire.From.Pin);
                strands.Add(new NodeStrand(wire, start, end, pin.Color, pin.IsOrder));
            }
        }

        Strands = strands;
        WiredInputs.Clear();
        WiredInputs.UnionWith(strands.Select(strand => strand.Ends.To));
        WiredOutputs.Clear();
        WiredOutputs.UnionWith(strands.Select(strand => strand.Ends.From));
    }

    /// <summary>Things stay where they were dragged to until the next frame, which has the new drawing.</summary>
    public void LetGo()
    {
        _isLetGo = true;
    }

    public bool Has(string id)
    {
        return _boxes.ContainsKey(id) || _frames.ContainsKey(id);
    }

    public NodeBox? Box(string id)
    {
        return _boxes.GetValueOrDefault(id);
    }

    public NodeFrame? Frame(string id)
    {
        return _frames.GetValueOrDefault(id);
    }

    public Vector2 PlaceOf(string id)
    {
        return Moved.TryGetValue(id, out var moved) ? moved : _boxes.TryGetValue(id, out var box) ? box.Position : _frames[id].Position;
    }

    public Vector2 SizeOf(string id)
    {
        return Shapes.TryGetValue(id, out var shape) ? shape.Size : Resized is { } resized && resized.Frame == id ? resized.Size : _frames[id].Size;
    }

    public NodePin? PinOf(NodeEnd end)
    {
        return _boxes.TryGetValue(end.Box, out var box) ? (end.IsOutput ? box.Outputs : box.Inputs).FirstOrDefault(pin => pin.Id == end.Pin) : null;
    }

    public NodeEnd EndOf(NodeHit hit)
    {
        var shape = Shapes[hit.Box!];
        return hit.Output >= 0 ? new NodeEnd(hit.Box!, shape.Outputs[hit.Output].Id, true) : new NodeEnd(hit.Box!, shape.Inputs[hit.Input].Id, false);
    }

    /// <summary>The wire that leads to an input, or null.</summary>
    public NodeWire? WireTo(NodeEnd input)
    {
        return Strands.FirstOrDefault(strand => strand.Ends.To == input)?.Ends;
    }

    /// <summary>The whole drawing, or null when it is empty.</summary>
    public (Vector2 From, Vector2 To)? Bounds()
    {
        var all = _boxes.Keys.Concat(_frames.Keys).ToList();
        return all.Count == 0 ? null
            : (all.Select(PlaceOf).Aggregate(Vector2.Min), all.Select(id => PlaceOf(id) + SizeOf(id)).Aggregate(Vector2.Max));
    }

    /// <summary>The two points that a wire is bent towards.</summary>
    public static (Vector2 Towards, Vector2 ComingFrom) BendOf(Vector2 from, Vector2 to, float scale)
    {
        var bend = Math.Max(24 * scale, Math.Abs(to.X - from.X) * 0.45f);
        return (from + new Vector2(bend, 0), to - new Vector2(bend, 0));
    }

    /// <summary>What is at a point of the screen. Of two boxes the later one, which is drawn above the other.</summary>
    public NodeHit Find(Vector2 point, NodeView view)
    {
        var place = view.ToDrawing(point);
        var reach = PinReach / view.Scale;
        for (var i = Graph.Boxes.Length - 1; i >= 0; i--)
        {
            var id = Graph.Boxes[i].Id;
            var shape = Shapes[id];
            var inside = place - PlaceOf(id);
            if (inside.X < -reach || inside.Y < -reach || inside.X > shape.Size.X + reach || inside.Y > shape.Size.Y + reach)
            {
                continue;
            }

            if (Nearest(shape.Inputs.Length, shape.InputAt, inside, reach) is >= 0 and var input)
            {
                return new NodeHit(id, input);
            }

            if (Nearest(shape.Outputs.Length, shape.OutputAt, inside, reach) is >= 0 and var output)
            {
                return new NodeHit(id, -1, output);
            }

            if (inside.X < 0 || inside.Y < 0 || inside.X > shape.Size.X || inside.Y > shape.Size.Y)
            {
                continue;
            }

            for (var row = 0; row < shape.Inputs.Length; row++)
            {
                if (shape.HasValue[row] && shape.PlateOf(row) is var (from, to) && inside.X >= from.X && inside.X <= to.X && inside.Y >= from.Y && inside.Y <= to.Y)
                {
                    return new NodeHit(id, row, -1, true);
                }
            }

            return new NodeHit(id);
        }

        return FindWire(point, view) is { } wire ? new NodeHit(Wire: wire) : FindFrame(place, view);
    }

    /// <summary>The boxes and frames that are in a part of the screen: boxes also when they are only touched.</summary>
    public IEnumerable<string> In(Vector2 a, Vector2 b, NodeView view)
    {
        var (from, to) = (view.ToDrawing(Vector2.Min(a, b)), view.ToDrawing(Vector2.Max(a, b)));
        foreach (var id in _boxes.Keys.Where(id => PlaceOf(id) is var at && at.X < to.X && at.Y < to.Y && (at + SizeOf(id)) is var end && end.X > from.X && end.Y > from.Y))
        {
            yield return id;
        }

        foreach (var id in _frames.Keys.Where(id => PlaceOf(id) is var at && at.X >= from.X && at.Y >= from.Y && (at + SizeOf(id)) is var end && end.X <= to.X && end.Y <= to.Y))
        {
            yield return id;
        }
    }

    /// <summary>The boxes and frames that a frame holds together.</summary>
    public IEnumerable<string> InFrame(string frame)
    {
        var from = PlaceOf(frame);
        var to = from + SizeOf(frame);
        return _boxes.Keys.Concat(_frames.Keys.Where(id => id != frame && SizeOf(id) is var size && size.X * size.Y < SizeOf(frame).X * SizeOf(frame).Y)).Where(id =>
        {
            var middle = PlaceOf(id) + SizeOf(id) / 2;
            return middle.X > from.X && middle.Y > from.Y && middle.X < to.X && middle.Y < to.Y;
        });
    }

    private static int Nearest(int count, Func<int, Vector2> placeOf, Vector2 point, float reach)
    {
        var (best, least) = (-1, reach);
        for (var i = 0; i < count; i++)
        {
            // Not far into the box, where the texts and values are.
            var way = placeOf(i) - point;
            if (Math.Abs(way.Y) < NodeShape.RowHeight / 2 && way.Length() < least)
            {
                (best, least) = (i, way.Length());
            }
        }

        return best;
    }

    private NodeWire? FindWire(Vector2 point, NodeView view)
    {
        const int Parts = 20;
        NodeWire? found = null;
        var least = WireReach * WireReach;
        foreach (var strand in Strands)
        {
            var (from, to) = (view.ToScreen(PlaceOf(strand.Ends.From.Box) + strand.From), view.ToScreen(PlaceOf(strand.Ends.To.Box) + strand.To));
            var (towards, coming) = BendOf(from, to, view.Scale);
            var (low, high) = (Vector2.Min(Vector2.Min(from, to), Vector2.Min(towards, coming)), Vector2.Max(Vector2.Max(from, to), Vector2.Max(towards, coming)));
            if (point.X < low.X - WireReach || point.Y < low.Y - WireReach || point.X > high.X + WireReach || point.Y > high.Y + WireReach)
            {
                continue;
            }

            var before = from;
            for (var i = 1; i <= Parts; i++)
            {
                var next = Layer.UI.Panels.ICanvas.PointOf(from, towards, coming, to, i / (float)Parts);
                var way = next - before;
                var part = way.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(point - before, way) / way.LengthSquared(), 0, 1) : 0;
                var distance = (before + way * part - point).LengthSquared();
                if (distance < least)
                {
                    (found, least) = (strand.Ends, distance);
                }

                before = next;
            }
        }

        return found;
    }

    /// <summary>A frame is taken at its title, at its edge, or at its corner. Inside of it is ground, so that boxes in it can be selected.</summary>
    private NodeHit FindFrame(Vector2 place, NodeView view)
    {
        var edge = 5 / view.Scale;
        for (var i = Graph.Frames.Length - 1; i >= 0; i--)
        {
            var id = Graph.Frames[i].Id;
            var (at, size) = (place - PlaceOf(id), SizeOf(id));
            if (at.X < -edge || at.Y < -edge || at.X > size.X + edge || at.Y > size.Y + edge)
            {
                continue;
            }

            if (at.X > size.X - Corner && at.Y > size.Y - Corner)
            {
                return new NodeHit(Frame: id, IsCorner: true);
            }

            if (at.Y < FrameTitle || at.X < edge || at.X > size.X - edge || at.Y > size.Y - edge)
            {
                return new NodeHit(Frame: id);
            }
        }

        return NodeHit.Nothing;
    }
}
