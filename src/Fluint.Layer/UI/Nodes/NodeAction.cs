//
// NodeAction.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Layer.UI.Nodes;

/// <summary>What somebody wants to do in a drawing of boxes. <see cref="IPanelUi.Nodes" /> only says it: whoever has the boxes does it, or does not.</summary>
/// <remarks>Places are those of the drawing.</remarks>
public abstract record NodeAction;

/// <summary>Something else is selected now. It is in the <see cref="NodeView" /> already.</summary>
public sealed record NodeSelected : NodeAction;

/// <summary>Boxes and frames were taken somewhere else. Said once, when they are let go.</summary>
/// <param name="To">Their new places.</param>
public sealed record NodeMoved(IReadOnlyDictionary<string, Vector2> To) : NodeAction;

/// <summary>A frame has another size.</summary>
public sealed record NodeResized(string Frame, Vector2 Size) : NodeAction;

/// <summary>A wire was laid.</summary>
/// <param name="Wire">From an output to an input.</param>
/// <param name="Instead">The wire whose end was taken there, and which is gone then, or null.</param>
public sealed record NodeConnected(NodeWire Wire, NodeWire? Instead = null) : NodeAction;

/// <summary>A wire is taken away.</summary>
public sealed record NodeCut(NodeWire Wire) : NodeAction;

/// <summary>A wire was let go where nothing is: something that fits to it could come there.</summary>
public sealed record NodePulled(NodeEnd From, Vector2 At) : NodeAction;

/// <summary>A value was typed or dragged on a pin.</summary>
/// <param name="Box">Whose.</param>
/// <param name="Pin">The input.</param>
/// <param name="Json">The value.</param>
/// <param name="IsContinuing">Whether it is one more value of the same drag, and so belongs to the same undo step.</param>
public sealed record NodeTyped(string Box, string Pin, string Json, bool IsContinuing = false) : NodeAction;

/// <summary>A new box is wanted: a double click where nothing is, or its key.</summary>
/// <param name="At">Where, or null when nobody has pointed anywhere.</param>
public sealed record NodeWanted(Vector2? At) : NodeAction;

/// <summary>A right click. What is under the mouse is selected already; nothing is when it is the ground.</summary>
public sealed record NodeAsked(Vector2 At) : NodeAction;

/// <summary>A double click on a box: go inside.</summary>
public sealed record NodeOpened(string Box) : NodeAction;

/// <summary>A key or a menu, for what is selected.</summary>
/// <param name="What">Which.</param>
/// <param name="At">Where the mouse is, or null.</param>
public sealed record NodeOrdered(NodeOrder What, Vector2? At = null) : NodeAction;

public enum NodeOrder
{
    Delete,
    Copy,
    Cut,
    Paste,
    Duplicate,
    Undo,
    Redo,

    /// <summary>A frame around what is selected.</summary>
    Frame,

    /// <summary>Out of what is shown, one step up.</summary>
    Leave
}
