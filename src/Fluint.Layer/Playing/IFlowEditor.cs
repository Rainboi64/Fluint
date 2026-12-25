//
// IFlowEditor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Playing;

/// <summary>Draws flows: changes the files of flows one box and one wire at a time, for people and agents alike.</summary>
/// <remarks>
///     <para>
///         <b>When it is saved.</b> At once: every change is written to the file before the call returns. So there is only one
///         flow, the one in the file, and living things and runs follow it. Undo writes the flow of before.
///     </para>
///     <para>
///         <b>Changes from outside</b>, by Git or a text editor, are taken before anything else happens, and are a step of their
///         own that can be undone. A file that cannot be read is never written over: the last flow that could be read is still
///         shown, and changes are refused until the file is in order.
///     </para>
///     <para>What was read, and the history of every file, is in <see cref="LevelWorkspace.Flows" />, so that it outlives this module.</para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IFlowEditor : IModule
{
    /// <summary>The boxes there are, by name, as <see cref="IFlowRunner.GetNodes" /> has them. Cheap enough for every frame.</summary>
    IReadOnlyDictionary<string, FlowNodeInfo> Nodes
    {
        get;
    }

    /// <summary>A flow as its file is now. Cheap enough for every frame: the same object as long as nothing has changed.</summary>
    /// <param name="path">Where it is in the project.</param>
    /// <exception cref="LevelEditException">There is no such file, and there was none since it was last opened.</exception>
    FlowDrawing Look(string path);

    /// <summary>Makes changes, all or none, as one step.</summary>
    /// <param name="path">Which flow.</param>
    /// <param name="changes">In this order.</param>
    /// <param name="by">Who makes them, for the history.</param>
    /// <param name="label">What to call the step, or null for a name after the changes.</param>
    /// <param name="stroke">
    ///     The same text for all calls that belong to one movement of the hand, such as dragging a number: together they are one
    ///     step.
    /// </param>
    /// <exception cref="LevelEditException">One of them is not possible. Then nothing has changed.</exception>
    FlowDrawing Change(string path, IReadOnlyList<FlowChange> changes, string by, string? label = null, string? stroke = null);

    /// <exception cref="LevelEditException">There is nothing to take back, or the file cannot be read now.</exception>
    FlowDrawing Undo(string path, string by);

    /// <exception cref="LevelEditException">There is nothing to do again, or the file cannot be read now.</exception>
    FlowDrawing Redo(string path, string by);

    /// <summary>Makes a new flow without boxes.</summary>
    /// <exception cref="LevelEditException">There is something at this path already.</exception>
    FlowDrawing Make(string path, string by);

    /// <summary>
    ///     Moves boxes into a new flow and puts one box with that flow in their place. The wires that lead in and out become its
    ///     ports, and the settings of the flow that the boxes use become its settings.
    /// </summary>
    /// <param name="path">The flow that has the boxes.</param>
    /// <param name="boxes">Their names.</param>
    /// <param name="into">The path of the new flow.</param>
    /// <param name="by">Who does it.</param>
    /// <returns>The outer flow. Undo brings the boxes back; the new file stays.</returns>
    FlowDrawing Gather(string path, IReadOnlyList<string> boxes, string into, string by);

    /// <summary>Why a wire cannot be drawn, or null. Looks only at the two ports, so it can be asked while the wire is pulled.</summary>
    string? WhyNot(FlowDocument flow, string from, string to);
}

/// <summary>A flow and everything a panel needs to draw it. Never changes; a changed flow is another object.</summary>
/// <param name="Path">Where it is in the project.</param>
/// <param name="Version">Goes up with every change.</param>
/// <param name="Flow">The flow, or the last one that could be read.</param>
/// <param name="Places">Where the boxes are drawn. Not the same as in the file when that says nothing about it.</param>
/// <param name="Problems">What is wrong with it.</param>
public sealed record FlowDrawing(string Path, long Version, FlowDocument Flow, IReadOnlyDictionary<string, Vector2> Places, IReadOnlyList<ScriptProblem> Problems)
{
    /// <summary>Why the file cannot be read, or null. Then nothing can be changed.</summary>
    public string? Damage
    {
        get;
        init;
    }

    /// <summary>What can be taken back, the newest at the end.</summary>
    public IReadOnlyList<FlowStepInfo> Undo
    {
        get;
        init;
    } = [];

    /// <summary>What can be done again, the next one at the end.</summary>
    public IReadOnlyList<FlowStepInfo> Redo
    {
        get;
        init;
    } = [];
}

/// <summary>A step in the history of a flow.</summary>
/// <param name="Label">What was done, such as <c>Move "count"</c>.</param>
/// <param name="By">Who did it. <see cref="FlowDesk.Outside" /> for a change of the file that was not made here.</param>
/// <param name="At">When, in UTC.</param>
public sealed record FlowStepInfo(string Label, string By, DateTime At);
