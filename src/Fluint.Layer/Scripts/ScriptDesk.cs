//
// ScriptDesk.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Fluint.Layer.Playing;
using Fluint.Layer.UI.Nodes;

namespace Fluint.Layer.Scripts;

/// <summary>
///     The scripts that were opened, their histories, and what the panel shows. Kept by the host and not in a module, so that every module can be
///     replaced. <see cref="Files" /> is written by <see cref="IScriptEditor" /> only.
/// </summary>
public sealed class ScriptDesk
{
    /// <summary>Who made a change that did not come from Fluint.</summary>
    public const string Outside = "outside";

    /// <summary>Taken while <see cref="Files" /> is read or written. Commands run on other threads when there is no window.</summary>
    public Lock Gate
    {
        get;
    } = new();

    /// <summary>By path.</summary>
    public Dictionary<string, OpenScript> Files
    {
        get;
    } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the panel shows. Only for the main thread.</summary>
    public ScriptView View
    {
        get;
    } = new();
}

/// <summary>A script as it was last read or written.</summary>
public sealed class OpenScript
{
    /// <summary>The bytes of the file, to see whether somebody else changed it.</summary>
    public required byte[] Bytes
    {
        get;
        set;
    }

    public required ScriptDrawing Drawing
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
    public WeakReference? SeenBoxes
    {
        get;
        set;
    }

    public List<ScriptEditStep> Undo
    {
        get;
    } = [];

    public List<ScriptEditStep> Redo
    {
        get;
    } = [];
}

/// <summary>A step in the history of a script.</summary>
/// <param name="Label">What was done, such as <c>Move "count"</c>.</param>
/// <param name="By">Who did it. <see cref="ScriptDesk.Outside" /> for a change of the file that was not made here.</param>
/// <param name="At">When, in UTC.</param>
public sealed record ScriptStepInfo(string Label, string By, DateTime At);

/// <param name="Info">What to say about it.</param>
/// <param name="Before">The script before it.</param>
/// <param name="After">And after it.</param>
/// <param name="BytesBefore">The file before it. Undo writes these, because the same script can be written down in more than one way.</param>
/// <param name="Stroke">See <see cref="IScriptEditor.Change" />.</param>
public sealed record ScriptEditStep(ScriptStepInfo Info, ScriptDocument Before, ScriptDocument After, byte[] BytesBefore, string? Stroke = null);

/// <summary>What the script panel shows, for the panel, for the Details, and for whoever wants to know what a person looks at.</summary>
public sealed class ScriptView
{
    /// <summary>The way inside: the script that was opened first, then the function that was gone into, and so on. Empty when none is open.</summary>
    public List<ScriptPlace> Trail
    {
        get;
    } = [];

    /// <summary>What every script and function was looked at from, and what is selected there.</summary>
    public Dictionary<ScriptPlace, NodeView> Views
    {
        get;
    } = [];

    /// <summary>What is shown, or null.</summary>
    public ScriptPlace? Place => Trail.Count == 0 ? null : Trail[^1];

    /// <summary>The view of what is shown, or null.</summary>
    public NodeView? Drawing => Place is { } place ? Of(place) : null;

    /// <summary>The variable or the function that is selected in the list, or null. No box is selected then.</summary>
    public ScriptPick? Picked
    {
        get;
        set;
    }

    /// <summary>What was copied. It can be pasted into another script.</summary>
    public ScriptPiece? Copied
    {
        get;
        set;
    }

    /// <summary>Goes up when the panel should come to the front, because a script was opened.</summary>
    public int Opened
    {
        get;
        set;
    }

    /// <summary>Whether it shows which way a run goes.</summary>
    public bool IsWatching
    {
        get;
        set;
    } = true;

    /// <summary>The name of the run that was chosen, when the script runs more than once. Null for the last one that goes on.</summary>
    public string? Run
    {
        get;
        set;
    }

    public NodeView Of(ScriptPlace place)
    {
        if (!Views.TryGetValue(place, out var view))
        {
            Views.Add(place, view = new NodeView());
        }

        return view;
    }

    /// <summary>Opens a script, or one of its functions, and forgets the way that led to the last one.</summary>
    public void Open(string path, string function = "")
    {
        Trail.Clear();
        Trail.Add(new ScriptPlace(path));
        if (function.Length > 0)
        {
            Trail.Add(new ScriptPlace(path, function));
        }

        (Picked, Run) = (null, null);
        Opened++;
    }
}

/// <param name="Path">The script. Written as it was opened; capital letters make no difference.</param>
/// <param name="Function">The function of it, or empty for what is outside of functions.</param>
public sealed record ScriptPlace(string Path, string Function = "")
{
    public bool Equals(ScriptPlace? other)
    {
        return other != null && string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase) && Function == other.Function;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Path.GetHashCode(StringComparison.OrdinalIgnoreCase), Function);
    }
}

/// <param name="Name">Its name.</param>
/// <param name="IsFunction">Whether it is a function and not a variable.</param>
public sealed record ScriptPick(string Name, bool IsFunction = false);

/// <summary>Some boxes that were copied, with the wires between them, and what they need of their script.</summary>
/// <param name="Boxes">The boxes.</param>
/// <param name="Notes">The comments.</param>
/// <param name="Variables">Those the boxes use. A script that has none of that name gets them too.</param>
public sealed record ScriptPiece(ImmutableArray<ScriptBox> Boxes, ImmutableArray<ScriptNote> Notes, ImmutableArray<ScriptVariable> Variables)
{
    /// <summary>Some boxes and comments of a script.</summary>
    /// <param name="script">The script.</param>
    /// <param name="function">Where they are.</param>
    /// <param name="names">Which. Beginnings of functions stay out, because there can be only one.</param>
    /// <returns>Null when there is nothing to copy.</returns>
    public static ScriptPiece? Of(ScriptDocument script, string function, IReadOnlySet<string> names)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(names);
        var boxes = script.Boxes.Where(box => box.In == function && names.Contains(box.Name) && box.Kind != ScriptKinds.Function).ToList();
        var notes = script.Notes.Where(note => note.In == function && names.Contains(note.Name)).ToImmutableArray();
        if (boxes.Count + notes.Length == 0)
        {
            return null;
        }

        var inside = boxes.Select(box => box.Name).ToHashSet(StringComparer.Ordinal);
        var used = boxes.Select(box => ScriptKinds.VariableOf(box.Kind)).ToHashSet();
        return new ScriptPiece(
            [.. boxes.Select(box => box with { From = [.. box.From.Where(wire => inside.Contains(wire.Box))], Then = [.. box.Then.Where(step => inside.Contains(step.Box))] })], notes,
            [.. script.Variables.Where(variable => used.Contains(variable.Name) || boxes.Exists(box => box.Set.Any(set => set.Value == $"\"{variable.Name}\"")))]);
    }
}
