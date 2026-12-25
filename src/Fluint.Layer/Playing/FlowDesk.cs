//
// FlowDesk.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Playing;

/// <summary>
///     The flows that were opened, their histories, and what the panel shows. Kept by the host and not in a module, so that every
///     module can be replaced. <see cref="Files" /> is written by <see cref="IFlowEditor" /> only.
/// </summary>
public sealed class FlowDesk
{
    /// <summary>Who made a change that did not come from Fluint.</summary>
    public const string Outside = "outside";

    /// <summary>Taken while <see cref="Files" /> is read or written. Commands run on other threads when there is no window.</summary>
    public Lock Gate
    {
        get;
    } = new();

    /// <summary>By path.</summary>
    public Dictionary<string, OpenFlow> Files
    {
        get;
    } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the panel shows. Only for the main thread.</summary>
    public FlowView View
    {
        get;
    } = new();
}

/// <summary>A flow as it was last read or written.</summary>
public sealed class OpenFlow
{
    /// <summary>The bytes of the file, to see whether somebody else changed it.</summary>
    public required byte[] Bytes
    {
        get;
        set;
    }

    public required FlowDrawing Drawing
    {
        get;
        set;
    }

    /// <summary>The revision of the project when the file was last looked at.</summary>
    public long SeenProject
    {
        get;
        set;
    }

    /// <summary>The boxes there were when it was last checked. Only compared, and weak, because they come from a module that can leave.</summary>
    public WeakReference? SeenNodes
    {
        get;
        set;
    }

    public bool HasSeen(object nodes)
    {
        return ReferenceEquals(SeenNodes?.Target, nodes);
    }

    public List<FlowStep> Undo
    {
        get;
    } = [];

    public List<FlowStep> Redo
    {
        get;
    } = [];
}

/// <param name="Info">What to say about it.</param>
/// <param name="Before">The flow before it.</param>
/// <param name="After">And after it.</param>
/// <param name="BytesBefore">The file before it. Undo writes these, because the same flow can be written down in more than one way.</param>
/// <param name="Stroke">See <see cref="IFlowEditor.Change" />.</param>
public sealed record FlowStep(FlowStepInfo Info, FlowDocument Before, FlowDocument After, byte[] BytesBefore, string? Stroke = null);

/// <summary>What the flow panel shows, for the panel and for whoever wants to know what a person looks at.</summary>
public sealed class FlowView
{
    /// <summary>The way inside: the flow that was opened first, then the box that was gone into, and so on. Empty when none is open.</summary>
    public List<FlowPlace> Trail
    {
        get;
    } = [];

    /// <summary>The names of the selected boxes.</summary>
    public HashSet<string> Selected
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>What every flow was looked at from, by path: the place at the upper left corner, and how large one unit is.</summary>
    public Dictionary<string, FlowCamera> Cameras
    {
        get;
    } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The boxes that were copied, with the wires between them. They can be pasted into another flow.</summary>
    public IReadOnlyList<FlowBox> Copied
    {
        get;
        set;
    } = [];

    /// <summary>The path of the flow that is shown, or null.</summary>
    public string? Path => Trail.Count == 0 ? null : Trail[^1].Path;

    /// <summary>Goes up when the panel should come to the front, because a flow was opened.</summary>
    public int Opened
    {
        get;
        set;
    }
}

/// <param name="Path">The flow.</param>
/// <param name="Box">The box of the flow around it that holds it, or null for the first one.</param>
public sealed record FlowPlace(string Path, string? Box = null);

public readonly record struct FlowCamera(Vector2 Corner, float Scale);
