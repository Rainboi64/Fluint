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
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Nodes;

namespace Fluint.Scripts.Panel;

/// <summary>The script that is open, and the only way of this module to change it: for the drawing as for the Details.</summary>
/// <remarks>
///     What has to survive a swap of this module is in <see cref="ScriptDesk" />; everything here can be made anew at any moment. The rules for a change
///     are those of <see cref="IScriptEditor" />, the same as for commands.
/// </remarks>
internal sealed class Board(LevelWorkspace workspace, IScriptEditor editor)
{
    /// <summary>What <see cref="Fluint.Layer.UI.Panels.SelectionDesk" /> gets when something is selected here.</summary>
    public const string Source = "script";

    /// <summary>Who does something with the mouse, in the history of the script.</summary>
    public const string Person = "You";

    // Every change goes into the file, and living things grow again. More often than this a hand cannot see it.
    private static readonly TimeSpan WriteEvery = TimeSpan.FromMilliseconds(80);

    private readonly Stopwatch _clock = Stopwatch.StartNew();

    // After a swap of this module the numbers begin again, and must not be taken for the drag before it.
    private readonly Guid _hand = Guid.NewGuid();
    private int _strokes;
    private Wish? _wish;
    private TimeSpan _written;

    public LevelWorkspace Workspace => workspace;

    public ScriptView View => workspace.Scripts.View;

    public IScriptEditor Editor => editor;

    /// <summary>Null while no script is open.</summary>
    public ScriptDrawing? Drawing
    {
        get;
        private set;
    }

    /// <summary>What is shown of it: one of its functions, or empty for what is outside of them.</summary>
    public string Function => View.Place?.Function ?? "";

    /// <summary>What is seen and selected in the drawing that is shown.</summary>
    public NodeView Seen => View.Drawing!;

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
    public ScriptBox? Chosen => View.Picked == null && Seen.Selected.Count == 1 ? BoxOf(Seen.Selected.First()) : null;

    /// <summary>Looks at the file. Before anything is drawn.</summary>
    public void Update()
    {
        Flush(false);
        Drawing = null;
        while (Drawing == null && View.Place is { } place)
        {
            try
            {
                var drawing = editor.Look(place.Path);
                if (place.Function.Length == 0 || drawing.Script.Functions.Any(function => function.Name == place.Function))
                {
                    Drawing = drawing;
                    continue;
                }
            }
            catch (LevelEditException exception)
            {
                Say(exception); // Deleted before it was ever read, or a name that is wrong.
            }

            View.Trail.RemoveAt(View.Trail.Count - 1);
        }

        if (Drawing is { } shown && View.Picked is { } pick && !(pick.IsFunction ? shown.Script.Functions.Any(one => one.Name == pick.Name) : shown.Script.Variables.Any(one => one.Name == pick.Name)))
        {
            View.Picked = null;
        }
    }

    public ScriptBox? BoxOf(string name)
    {
        return Drawing?.Script.Boxes.FirstOrDefault(box => box.In == Function && box.Name == name);
    }

    public ScriptNote? NoteOf(string name)
    {
        return Drawing?.Script.Notes.FirstOrDefault(note => note.In == Function && note.Name == name);
    }

    /// <summary>The comment that a frame of the drawing stands for, or null.</summary>
    public static string? NoteIn(string id)
    {
        return id.StartsWith('#') ? id[1..] : null;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Changing it
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Makes changes as one step. When they are refused, the panel says why.</summary>
    public bool Do(IReadOnlyList<ScriptChange> changes, string? label = null)
    {
        Flush(true);
        return Drawing is { } drawing && (changes.Count == 0 || Try(() => editor.Change(drawing.Path, changes, By, label)));
    }

    public bool Do(params ScriptChange[] changes)
    {
        return Do(changes, null);
    }

    /// <summary>Makes a change that may be one of many while a number is dragged. Those together are one step, and are written only as often as it makes sense.</summary>
    /// <param name="what">What is dragged, so that the next thing is a step of its own.</param>
    /// <param name="change">The change.</param>
    /// <param name="isContinuing">Whether this goes on with the drag of the last call.</param>
    public void Drag(string what, ScriptChange change, bool isContinuing)
    {
        if (!isContinuing || _wish is not { } last || last.What != what)
        {
            Flush(true);
            _strokes++;
        }

        _wish = new Wish(what, change);
        Flush(IsForAgent || !isContinuing);
    }

    public void Undo()
    {
        Flush(true);
        if (Drawing is { Undo.Count: > 0 } drawing)
        {
            Try(() => editor.Undo(drawing.Path, By));
        }
    }

    public void Redo()
    {
        Flush(true);
        if (Drawing is { Redo.Count: > 0 } drawing)
        {
            Try(() => editor.Redo(drawing.Path, By));
        }
    }

    public bool Try(Action action)
    {
        Message = null;
        var isDone = true;
        try
        {
            action();
        }
        catch (LevelEditException exception)
        {
            Say(exception);
            isDone = false;
        }

        // So that what follows in the same frame sees what was just done.
        var message = Message;
        Update();
        Message = message ?? Message;
        return isDone;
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

    private void Flush(bool now)
    {
        if (_wish is not { IsWritten: false } wish || (!now && _clock.Elapsed - _written < WriteEvery))
        {
            return;
        }

        _wish = wish with { IsWritten = true };
        _written = _clock.Elapsed;
        if (Drawing is { } drawing)
        {
            Try(() => editor.Change(drawing.Path, [wish.Change], By, null, $"{_hand} {_strokes}"));
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // What is selected, and going in and out
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Selects boxes and comments, and shows them in the Details.</summary>
    public void Select(params IEnumerable<string> things)
    {
        Seen.Select(things);
        ShowSelected();
    }

    /// <summary>Selects a variable or a function of the list.</summary>
    public void Pick(ScriptPick pick)
    {
        Seen.Select([]);
        View.Picked = pick;
        workspace.Selection.Show(Source);
    }

    /// <summary>Says that something was selected in the drawing.</summary>
    public void ShowSelected()
    {
        View.Picked = null;
        workspace.Selection.Show(Source);
    }

    public void Open(string path)
    {
        Flush(true);
        View.Open(path);
        Message = null;
        workspace.Selection.Show(Source);
        Update();
    }

    /// <summary>Goes inside a function, of this script or of another one.</summary>
    /// <returns>Whether the box has an inside.</returns>
    public bool GoInto(string kind)
    {
        var place = ScriptFiles.IsFunctionElsewhere(kind, out var path, out var function) ? new ScriptPlace(path, function)
            : kind.StartsWith(ScriptKinds.Call, StringComparison.Ordinal) ? new ScriptPlace(Drawing!.Path, kind[ScriptKinds.Call.Length..]) : null;
        if (place == null)
        {
            return false;
        }

        Flush(true);
        // One that calls itself does not lead deeper and deeper.
        var known = View.Trail.IndexOf(place);
        if (known >= 0)
        {
            View.Trail.RemoveRange(known + 1, View.Trail.Count - known - 1);
        }
        else
        {
            View.Trail.Add(place);
        }

        View.Picked = null;
        Message = null;
        workspace.Selection.Show(Source);
        Update();
        return true;
    }

    /// <summary>Goes back to a place on the way, by its number, or closes the script with -1.</summary>
    public void GoTo(int place)
    {
        Flush(true);
        if (place + 1 < View.Trail.Count)
        {
            View.Trail.RemoveRange(place + 1, View.Trail.Count - place - 1);
            View.Picked = null;
            Message = null;
            Update();
        }
    }

    private sealed record Wish(string What, ScriptChange Change, bool IsWritten = false);
}
