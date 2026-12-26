//
// IScriptEditor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.UI.Nodes;

namespace Fluint.Layer.Scripts;

/// <summary>Draws scripts: changes their files one box and one wire at a time, for people and agents alike.</summary>
/// <remarks>
///     <para>
///         <b>When it is saved.</b> At once: every change is written to the file before the call returns, and runs and living things follow. So there is
///         only one script, the one in the file. One with mistakes is written too, and what runs goes on with the last one that could.
///     </para>
///     <para>
///         <b>Changes from outside</b>, by Git or a text editor, are taken before anything else happens, and are a step of their own that can be undone. A
///         file that cannot be read is never written over: the last script that could be read is still shown, and changes are refused until the file is in
///         order.
///     </para>
///     <para>What was read, and the history of every file, is in <see cref="LevelWorkspace.Scripts" />, so that it outlives this module.</para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IScriptEditor : IModule
{
    /// <summary>A script as its file is now. Cheap enough for every frame: the same object as long as nothing has changed.</summary>
    /// <param name="path">Where it is in the project.</param>
    /// <exception cref="LevelEditException">There is no such file, and there was none since it was last opened.</exception>
    ScriptDrawing Look(string path);

    /// <summary>Makes changes, all or none, as one step.</summary>
    /// <param name="path">Which script.</param>
    /// <param name="changes">In this order.</param>
    /// <param name="by">Who makes them, for the history.</param>
    /// <param name="label">What to call the step, or null for a name after the changes.</param>
    /// <param name="stroke">
    ///     The same text for all calls that belong to one movement of the hand, such as dragging a number: together they are one step.
    /// </param>
    /// <exception cref="LevelEditException">One of them is not possible. Then nothing has changed.</exception>
    ScriptDrawing Change(string path, IReadOnlyList<ScriptChange> changes, string by, string? label = null, string? stroke = null);

    /// <exception cref="LevelEditException">There is nothing to take back, or the file cannot be read now.</exception>
    ScriptDrawing Undo(string path, string by);

    /// <exception cref="LevelEditException">There is nothing to do again, or the file cannot be read now.</exception>
    ScriptDrawing Redo(string path, string by);

    /// <summary>Makes a new script without boxes.</summary>
    /// <exception cref="LevelEditException">There is something at this path already.</exception>
    ScriptDrawing Make(string path, string by);

    /// <summary>The boxes and wires of a script, or of one of its functions, as they are drawn. The same object as long as nothing has changed.</summary>
    NodeGraph Graph(ScriptDrawing drawing, string function);

    /// <summary>Why a wire cannot lead from one end to another, or null. Asked while it is pulled.</summary>
    string? WhyNot(ScriptDrawing drawing, string function, NodeEnd from, NodeEnd to);

    /// <summary>What can be added here: the language, C#, the variables and functions of this script, and the functions of all others.</summary>
    /// <param name="drawing">The script.</param>
    /// <param name="function">Where it would come.</param>
    /// <param name="pulled">The end of a wire that something has to fit to, or null for everything.</param>
    IReadOnlyList<ScriptChoice> Choices(ScriptDrawing drawing, string function, NodeEnd? pulled = null);
}

/// <summary>A script and everything a panel needs to draw it. Never changes; a changed script is another object.</summary>
/// <param name="Path">Where it is in the project.</param>
/// <param name="Version">Goes up with every change.</param>
/// <param name="Script">The script, or the last one that could be read.</param>
/// <param name="Reading">What was found out about it.</param>
public sealed record ScriptDrawing(string Path, long Version, ScriptDocument Script, ScriptReading Reading)
{
    public IReadOnlyList<ScriptProblem> Problems => Reading.Problems;

    /// <summary>Why the file cannot be read, or null. Then nothing can be changed.</summary>
    public string? Damage
    {
        get;
        init;
    }

    /// <summary>What can be taken back, the newest at the end.</summary>
    public IReadOnlyList<ScriptStepInfo> Undo
    {
        get;
        init;
    } = [];

    /// <summary>What can be done again, the next one at the end.</summary>
    public IReadOnlyList<ScriptStepInfo> Redo
    {
        get;
        init;
    } = [];

    /// <summary>What the last change has added or changed, by <see cref="ScriptReading.LabelOf" />, so that a panel can show what somebody else did.</summary>
    public ImmutableHashSet<string> Touched
    {
        get;
        init;
    } = [];
}

/// <summary>What can be said about a script that may have mistakes in it.</summary>
/// <param name="Problems">Everything that is wrong with it.</param>
/// <param name="Boxes">The pins of every box that is known, by <see cref="LabelOf" />.</param>
public sealed record ScriptReading(IReadOnlyList<ScriptProblem> Problems, IReadOnlyDictionary<string, ScriptBoxPins> Boxes)
{
    public ScriptBoxPins? PinsOf(ScriptBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        return Boxes.GetValueOrDefault(LabelOf(box.In, box.Name));
    }

    /// <summary>How a box is called in a <see cref="ScriptProblem" /> and here: with its function in front.</summary>
    public static string LabelOf(string function, string box)
    {
        return function.Length == 0 ? box : $"{function}/{box}";
    }
}

/// <summary>The pins that a box of a script has where it is.</summary>
/// <param name="Inputs">With the types that they have here. One that says any is not known yet.</param>
/// <param name="Outputs">The same.</param>
/// <param name="Then">The names of the white outputs.</param>
/// <param name="Acts">Whether a white wire can lead to it.</param>
public sealed record ScriptBoxPins(IReadOnlyList<ScriptInput> Inputs, IReadOnlyList<ScriptPin> Outputs, IReadOnlyList<string> Then, bool Acts)
{
    /// <summary>See <see cref="ScriptBoxInfo.Title" />.</summary>
    public string? Title
    {
        get;
        init;
    }

    /// <summary>What it does, or empty for what the script itself has.</summary>
    public string About
    {
        get;
        init;
    } = "";

    /// <summary>Whether something begins here: an event or a function.</summary>
    public bool Begins
    {
        get;
        init;
    }
}

/// <summary>Something that can be added to a script.</summary>
/// <param name="Kind">What <see cref="AddScriptBox.Box" /> gets.</param>
/// <param name="Title">Its name for the screen.</param>
/// <param name="Group">What it belongs to, for the screen.</param>
/// <param name="About">What it does.</param>
/// <param name="Pin">Where the pulled wire goes, as the end of a wire for <see cref="ConnectScript" />: empty for a white one without a name.</param>
/// <param name="Words">Other words that people look for it with.</param>
public sealed record ScriptChoice(string Kind, string Title, string Group, string About, string Pin = "", string Words = "")
{
    /// <summary>Why it cannot be added, as a sentence, or null. It is listed all the same, so that nobody has to look for it.</summary>
    public string? Problem
    {
        get;
        init;
    }
}
