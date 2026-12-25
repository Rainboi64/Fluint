//
// NodeGraph.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Layer.UI.Nodes;

/// <summary>Boxes with wires between them, as <see cref="IPanelUi.Nodes" /> shows them. What they mean is only known to whoever made it.</summary>
/// <remarks>It never changes. Keep it as long as nothing in it is another, because what is worked out from it is kept with it.</remarks>
public sealed record NodeGraph
{
    public ImmutableArray<NodeBox> Boxes
    {
        get;
        init;
    } = [];

    public ImmutableArray<NodeWire> Wires
    {
        get;
        init;
    } = [];

    /// <summary>What stands behind the boxes and holds some of them together.</summary>
    public ImmutableArray<NodeFrame> Frames
    {
        get;
        init;
    } = [];

    /// <summary>Whether it can only be looked at.</summary>
    public bool IsLocked
    {
        get;
        init;
    }

    /// <summary>
    ///     Why a wire cannot lead from an output to an input, in words for the person, or null when it can. Asked once for every place a wire is held
    ///     over. Null when every wire can.
    /// </summary>
    public Func<NodeEnd, NodeEnd, string?>? WhyNot
    {
        get;
        init;
    }
}

/// <summary>How a box looks.</summary>
public enum NodeLook
{
    /// <summary>One that does something.</summary>
    Plain,

    /// <summary>Where something begins, or one with an inside of its own: its title is on the main colour.</summary>
    Start,

    /// <summary>One that only works something out.</summary>
    Quiet,

    /// <summary>Only one value: round, without a title.</summary>
    Pill
}

/// <param name="Id">Unique among the boxes and frames.</param>
/// <param name="Title">What is written on it.</param>
/// <param name="Position">Its upper left corner on the drawing.</param>
public sealed record NodeBox(string Id, string Title, Vector2 Position)
{
    public NodeLook Look
    {
        get;
        init;
    }

    /// <summary>On the left side, from the top.</summary>
    public ImmutableArray<NodePin> Inputs
    {
        get;
        init;
    } = [];

    /// <summary>On the right side, from the top. The first one is beside the first input.</summary>
    public ImmutableArray<NodePin> Outputs
    {
        get;
        init;
    } = [];

    /// <summary>Shown when the mouse rests on it.</summary>
    public string? Hint
    {
        get;
        init;
    }

    /// <summary>What is wrong with it. It is shown at the box.</summary>
    public NodeProblem? Problem
    {
        get;
        init;
    }
}

/// <param name="Text">In words, with what can be done about it.</param>
/// <param name="IsError">False for something that only should be looked at.</param>
public sealed record NodeProblem(string Text, bool IsError = true);

/// <summary>Where a wire can begin or end.</summary>
/// <param name="Id">Unique on its side of the box.</param>
/// <param name="Label">What is written beside it, or empty.</param>
/// <param name="Color">0xRRGGBB. It says what goes through, and the wire has it too.</param>
public sealed record NodePin(string Id, string Label, uint Color)
{
    /// <summary>For what comes after what, and not for a value: an arrow, with a wider wire.</summary>
    public bool IsOrder
    {
        get;
        init;
    }

    /// <summary>For an input: what can be typed right here while no wire leads to it, or null for nothing.</summary>
    public ValueInfo? Value
    {
        get;
        init;
    }

    /// <summary>What was typed, as JSON, or null for the default of <see cref="Value" />.</summary>
    public string? Json
    {
        get;
        init;
    }

    /// <summary>
    ///     Whether it is left out as long as no wire leads to it. A wire that is let go on the box can still find it, so nothing is lost by
    ///     leaving out what is hardly ever needed.
    /// </summary>
    public bool IsQuiet
    {
        get;
        init;
    }

    /// <summary>Shown when the mouse rests on it.</summary>
    public string? Hint
    {
        get;
        init;
    }
}

/// <summary>One end of a wire.</summary>
/// <param name="Box">The <see cref="NodeBox.Id" />.</param>
/// <param name="Pin">The <see cref="NodePin.Id" />.</param>
/// <param name="IsOutput">Whether it is on the right side.</param>
public readonly record struct NodeEnd(string Box, string Pin, bool IsOutput);

/// <param name="From">An output.</param>
/// <param name="To">An input.</param>
public readonly record struct NodeWire(NodeEnd From, NodeEnd To);

/// <summary>A comment around some boxes. Moving it takes along those that are in it.</summary>
/// <param name="Id">Unique among the boxes and frames.</param>
/// <param name="Text">What is written on it.</param>
/// <param name="Position">Its upper left corner.</param>
/// <param name="Size">How large it is.</param>
public sealed record NodeFrame(string Id, string Text, Vector2 Position, Vector2 Size);

/// <summary>What is going on in the boxes right now. It comes on top of the drawing and changes nothing in it.</summary>
public sealed record NodeLive
{
    /// <summary>The wires that were used last. While there are any, those of the order that were not are fainter.</summary>
    public IReadOnlySet<NodeWire> Used
    {
        get;
        init;
    } = ImmutableHashSet<NodeWire>.Empty;

    /// <summary>What an output has given last, as a short text.</summary>
    public IReadOnlyDictionary<NodeEnd, string> Values
    {
        get;
        init;
    } = ImmutableDictionary<NodeEnd, string>.Empty;

    /// <summary>The boxes that somebody else has just changed, and how fresh that is: 1 at first, and then less.</summary>
    public IReadOnlyDictionary<string, float> Touched
    {
        get;
        init;
    } = ImmutableDictionary<string, float>.Empty;
}

/// <summary>Which part of a drawing is seen, and what is selected in it. Whoever shows the drawing keeps it, and can change it too.</summary>
public sealed class NodeView
{
    public const float Smallest = 0.15f;
    public const float Largest = 2.5f;

    /// <summary>The place in the middle.</summary>
    public Vector2 Center
    {
        get;
        set;
    }

    /// <summary>Points per unit.</summary>
    public float Scale
    {
        get;
        set;
    } = 1;

    /// <summary>Whether to look at everything the next time it is shown, as for a drawing that is new.</summary>
    public bool ShowsAll
    {
        get;
        set;
    } = true;

    /// <summary>The selected boxes and frames.</summary>
    public HashSet<string> Selected
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>The selected wire. There are no boxes selected then.</summary>
    public NodeWire? Wire
    {
        get;
        set;
    }

    /// <summary>How large it was on the screen the last time.</summary>
    public Vector2 Size
    {
        get;
        set;
    } = new(800, 600);

    /// <summary>The place in the drawing where the mouse was last, or null when it was never there.</summary>
    public Vector2? Pointer
    {
        get;
        set;
    }

    public void Select(params IEnumerable<string> boxes)
    {
        string[] chosen = [.. boxes];
        Selected.Clear();
        Selected.UnionWith(chosen);
        Wire = null;
    }

    public void Select(NodeWire wire)
    {
        Selected.Clear();
        Wire = wire;
    }

    public Vector2 ToScreen(Vector2 place)
    {
        return (place - Center) * Scale + Size / 2;
    }

    public Vector2 ToDrawing(Vector2 point)
    {
        return (point - Size / 2) / Scale + Center;
    }

    /// <summary>Makes it larger or smaller while a point of the screen stays where it is.</summary>
    public void Zoom(float times, Vector2 around)
    {
        var place = ToDrawing(around);
        Scale = Math.Clamp(Scale * times, Smallest, Largest);
        Center += place - ToDrawing(around);
    }
}
