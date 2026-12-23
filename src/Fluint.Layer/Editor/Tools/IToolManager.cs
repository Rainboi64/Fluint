//
// IToolManager.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Editor.Tools;

/// <summary>
///     Owns the tools of one viewport and routes that viewport's input.
///     <para>
///         Every frame the input goes down this chain, top to bottom. Whoever acts on it marks it consumed
///         (<see cref="InputFrame" />), and everything below then ignores it:
///     </para>
///     <list type="number">
///         <item>the UI: whatever the UI already wants never enters the chain;</item>
///         <item>gizmos under the cursor (<see cref="AddGizmo" />);</item>
///         <item>the running modal operation, if any (<see cref="Modal" />), which consumes everything;</item>
///         <item>the active tool (<see cref="ActiveTool" />), exactly one;</item>
///         <item>the always-on tools (<see cref="ITool.AlwaysOn" />): shortcuts and camera navigation.</item>
///     </list>
/// </summary>
public interface IToolManager
{
    /// <summary>The tools the user can switch between. Always-on tools are not in this list.</summary>
    IReadOnlyList<ITool> Tools
    {
        get;
    }

    /// <summary>The one tool that currently receives ticks, or <c>null</c> before the first activation.</summary>
    ITool ActiveTool
    {
        get;
    }

    /// <summary>The running modal operation, or <c>null</c>.</summary>
    IModalOperation Modal
    {
        get;
    }

    event Action<ITool> ActiveToolChanged;

    /// <summary>
    ///     Makes <paramref name="tool" /> the active tool: cancels a running modal operation, deactivates the
    ///     previous tool, then activates this one. Does nothing if it is already active.
    /// </summary>
    void Activate(ITool tool);

    /// <summary>Starts a modal operation. Returns <c>false</c>, and starts nothing, if one is already running.</summary>
    bool TryBeginModal(IModalOperation operation);

    /// <summary>Adds a layer that gets its turn before the modal operation and the tools.</summary>
    void AddGizmo(IInputLayer gizmo);

    /// <summary>Routes this frame's input down the chain.</summary>
    void Tick(double time);
}
