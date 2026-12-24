//
// ApprovalPrompt.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Approvals;
using Fluint.Layer.Input;
using Fluint.Layer.Localization;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Ui;

/// <summary>Shows what a program asks permission for, and takes the person's answer.</summary>
/// <remarks>
///     A question never opens by itself, because it would take a click or a key that was meant for the view. It is a button
///     in the line at the top until the person clicks it. An open question does not change into another one either.
///     The dialog always has the default look, because an agent may change the theme. Only the button follows it.
/// </remarks>
internal sealed class ApprovalPrompt(MapController map, Theme bar, IApprovalRequests? approvals, ILocalizationManager? texts) : IDisposable
{
    private const float Width = 680, ChangesHeight = 250;
    private const int MostLines = 4000;

    // How long a question is open, in seconds, before it can be allowed. A click that was meant for something else is over by then.
    private const double Patience = 0.5;

    private readonly HashSet<int> _closed = [.. approvals?.Requests.Select(request => request.Id) ?? []];
    private readonly HashSet<string> _folded = [];
    private readonly IDisposable? _showing = approvals?.ShowQuestions();
    private readonly Theme _look = new(DefaultStyle.Values);
    private double _readableSince;
    private string _reason = "";
    private int? _shown;

    public bool IsOpen => _shown != null;

    /// <summary>Whether a question waits for the person, also when they have not opened it yet.</summary>
    public bool IsWaiting => approvals?.Requests.Any(request => request.State == ApprovalState.Waiting) == true;

    private Palette Palette => _look.Palette;

    // Nothing here reacts to an agent, not even what looks harmless: it could put the question under the person's next click.
    private bool CanAnswer => approvals is { CanAnswer: true };

    public void Dispose()
    {
        _showing?.Dispose();
    }

    /// <summary>The button in the line at the top, while there is something to answer or to read.</summary>
    public void DrawButton()
    {
        // What waits for the person comes first, in the order it was asked. Then the newest result.
        var open = approvals?.Requests.Where(request => !_closed.Contains(request.Id) && request.State is not ApprovalState.Withdrawn)
            .OrderBy(request => request.State != ApprovalState.Waiting)
            .ThenBy(request => request.State == ApprovalState.Waiting ? request.Id : -request.Id).ToList();
        if (open is not [var first, ..])
        {
            return;
        }

        var subject = first.Question.Subject;
        var text = first.State switch
        {
            ApprovalState.Waiting => string.Format(Text("approval.button.waiting", "{0} asks to run {1}"), first.Question.AskedBy, subject),
            ApprovalState.Running => string.Format(Text("approval.button.running", "Trying {0}..."), subject),
            _ => $"{subject}: {TitleOf(first.State)}"
        };
        var others = open.Count(request => request.State == ApprovalState.Waiting && request != first);
        ImGui.SameLine(0, 24);
        if (Button($"{text}{(others > 0 ? $" (+{others})" : "")}###approvals", 0, first.State == ApprovalState.Waiting, bar.Palette) && CanAnswer)
        {
            _shown = first.Id;
            _readableSince = ImGui.GetTime();
            _reason = "";
            _folded.Clear();
        }

        ImGui.SameLine();
    }

    public void Draw(IInputManager input)
    {
        if (_shown is not { } id)
        {
            return;
        }

        if (approvals?.Find(id) is not { } request)
        {
            _shown = null;
            return;
        }

        if (!CanAnswer)
        {
            _readableSince = ImGui.GetTime();
        }

        using var style = DefaultStyle.Push();
        const string popup = "###approval";
        if (!ImGui.IsPopupOpen(popup))
        {
            ImGui.OpenPopup(popup);
        }

        var screen = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(screen.Pos + screen.Size / 2, ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(Math.Min(Width, screen.Size.X - 40), 0));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, _look.Inside(6, 4));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10, 6));
        if (ImGui.BeginPopupModal($"{TitleOf(request.State)}{popup}", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings))
        {
            if (request.State == ApprovalState.Waiting)
            {
                DrawQuestion(request);
            }
            else
            {
                DrawResult(request);
            }

            // Closing a question is a no.
            if (map.Keys.IsPressed(input, MapKeys.Cancel, true))
            {
                Leave(request);
            }

            if (!IsOpen)
            {
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }

        ImGui.PopStyleVar(2);
    }

    private void DrawQuestion(ApprovalRequest request)
    {
        var question = request.Question;
        Wrapped(string.Format(Text("approval.who", "A program that calls itself \"{0}\" wants to run code it wrote."), question.AskedBy));
        _look.Heading(Text("approval.subject", "Module"));
        Wrapped(question.Subject);
        Wrapped(question.Facts, Palette.Muted);
        _look.Heading(string.Format(Text("approval.words", "What \"{0}\" says it does (not checked)"), question.AskedBy));
        Wrapped(question.Words.Length > 0 ? $"\"{question.Words}\"" : Text("approval.no_words", "Nothing."));
        ImGui.Dummy(new Vector2(0, 2));
        Wrapped(question.Warning, Palette.Problem);
        DrawChanges(question.Changes);

        // Grey while an agent moves the mouse, so that it is clear why nothing happens. The clicks would not count anyway.
        ImGui.BeginDisabled(!CanAnswer);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##reason", Text("approval.reason", "If not: why? The program is told. (optional)"), ref _reason, 200);
        ImGui.Dummy(new Vector2(0, 2));

        if (Button(Text("approval.refuse", "Don't allow"), 130, true))
        {
            Leave(request);
        }

        ImGui.SameLine();
        // ImGui wants the mouse button to go down on it too, and nothing can go down on it while it is disabled.
        var isTooLong = question.Changes.Sum(change => change.Lines.Count) > MostLines;
        ImGui.BeginDisabled(isTooLong || ImGui.GetTime() - _readableSince < Patience);
        // With the mouse only: a key that was pressed by accident must not start anything.
        if (Button(Text("approval.allow", "Allow"), 110, false) && ImGui.IsMouseReleased(ImGuiMouseButton.Left))
        {
            approvals!.Allow(request.Id);
        }

        ImGui.EndDisabled();
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        if (isTooLong)
        {
            Wrapped(string.Format(Text("approval.too_much", "You cannot allow this: it has more than the {0} lines that can be shown here."), MostLines),
                Palette.Problem);
            return;
        }

        Wrapped(CanAnswer
            ? Text("approval.once", "For this version only, and only this once.")
            : Text("approval.agent_input", "An agent is moving the mouse. Only you can answer."), Palette.Muted);
    }

    private void DrawResult(ApprovalRequest request)
    {
        Wrapped(request.Question.Subject);
        Wrapped(request.State == ApprovalState.Running
            ? Text("approval.running", "It is being tested in a process of its own and then swapped in. You can close this and go on working.")
            : request.Text, request.State == ApprovalState.Failed ? Palette.Problem : Palette.Muted);
        ImGui.Dummy(new Vector2(0, 4));
        ImGui.BeginDisabled(!CanAnswer);
        if (Button(Text("approval.close", "Close"), 110, true))
        {
            Leave(request);
        }

        if (!request.CanUndo)
        {
            ImGui.EndDisabled();
            return;
        }

        ImGui.SameLine();
        if (Button(Text("approval.undo", "Undo"), 110, false))
        {
            approvals!.Undo(request.Id);
        }

        Theme.Tooltip(Text("approval.undo.hint", "Goes back to what was there before"));
        ImGui.SameLine();
        if (Button(Text("approval.keep", "Keep it"), 110, false))
        {
            Forget(request);
        }

        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        Wrapped(Text("approval.try", "Close this to try it. Undo stays in the line at the top until you keep it."), Palette.Muted);
    }

    private void Leave(ApprovalRequest request)
    {
        if (!CanAnswer || (request.State == ApprovalState.Waiting && !approvals!.Refuse(request.Id, _reason)))
        {
            return; // An agent holds the mouse.
        }

        // One that is still running, or can be undone, stays in the line at the top.
        if (request.State == ApprovalState.Running || request.CanUndo)
        {
            _shown = null;
            return;
        }

        Forget(request);
    }

    private void Forget(ApprovalRequest request)
    {
        _closed.Add(request.Id);
        _shown = null;
    }

    private void DrawChanges(IReadOnlyList<ApprovalChange> changes)
    {
        _look.Heading(string.Format(Text("approval.changes", "What is different: {0} file(s), {1} line(s) added, {2} removed"),
            changes.Count, changes.Sum(change => change.Added), changes.Sum(change => change.Removed)));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.Vector(Palette.Backdrop));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, _look.Inside(-2, -4));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(_look.Space, 2));
        ImGui.BeginChild("changes", new Vector2(0, ChangesHeight), ImGuiChildFlags.AlwaysUseWindowPadding,
            CanAnswer ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoInputs);
        var left = MostLines;
        foreach (var change in changes)
        {
            DrawHeader(change);
            if (_folded.Contains(change.Path))
            {
                continue;
            }

            foreach (var line in change.Lines.Take(left))
            {
                var (mark, color) = line.Mark switch
                {
                    ApprovalMark.Added => ("+ ", Palette.Accent),
                    ApprovalMark.Removed => ("- ", Palette.Problem),
                    ApprovalMark.Note => ("... ", Palette.Muted),
                    _ => ("  ", Palette.Muted)
                };
                // Wrapped and not cut off, so that nothing can hide far to the right.
                Wrapped(mark + line.Text, color);
            }

            if (change.Lines.Count > left)
            {
                Wrapped(string.Format(Text("approval.too_long", "{0} more line(s) are not shown here."),
                    change.Lines.Count - left), Palette.Problem);
            }

            left = Math.Max(left - change.Lines.Count, 0);
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor();
    }

    private void DrawHeader(ApprovalChange change)
    {
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        if (ImGui.InvisibleButton(change.Path, new Vector2(width, 22)) && CanAnswer && !_folded.Remove(change.Path))
        {
            _folded.Add(change.Path);
        }

        var list = ImGui.GetWindowDrawList();
        list.AddRectFilled(at, at + new Vector2(width, 22), Theme.Color(ImGui.IsItemHovered() ? Palette.Hover : Palette.Raised), _look.Rounding);
        var count = $"+{change.Added}  -{change.Removed}";
        list.PushClipRect(at, at + new Vector2(width - Theme.Width(count, Theme.Small) - 20, 22), true);
        Theme.Text(list, at + new Vector2(8, 4), $"{(_folded.Contains(change.Path) ? "+" : "-")}  {change.Path}", Theme.Color(Palette.Text));
        list.PopClipRect();
        Theme.Text(list, at + new Vector2(width - Theme.Width(count, Theme.Small) - 8, 4), count, Theme.Color(Palette.Muted));
    }

    private string TitleOf(ApprovalState state)
    {
        return state switch
        {
            ApprovalState.Waiting => Text("approval.title.waiting", "Allow this code to run?"),
            ApprovalState.Running => Text("approval.title.running", "Trying it"),
            ApprovalState.Done => Text("approval.title.done", "In use"),
            ApprovalState.Undone => Text("approval.title.undone", "Taken back"),
            ApprovalState.Withdrawn => Text("approval.title.withdrawn", "Not asked any more"),
            ApprovalState.Refused => Text("approval.title.refused", "Not allowed"),
            _ => Text("approval.title.failed", "It did not work")
        };
    }

    private bool Button(string text, float width, bool isPrimary, Palette? palette = null)
    {
        palette ??= Palette;
        if (isPrimary && width > 0)
        {
            return _look.Primary(text, width);
        }

        // Without a width it is the one in the line at the top.
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(isPrimary ? palette.Accent : palette.Text));
        // One step lighter than the dialog, which has the colour that buttons usually have.
        ImGui.PushStyleColor(ImGuiCol.Button, isPrimary ? Theme.Vector(palette.Accent, 0.16f) : Theme.Vector(width > 0 ? palette.Hover : palette.Raised));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.Vector(palette.Pressed));
        var isPressed = ImGui.Button(text, new Vector2(width, width > 0 ? 30 : 0));
        ImGui.PopStyleColor(3);
        return isPressed;
    }

    private void Wrapped(string text, uint? color = null)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(color ?? Palette.Text));
        ImGui.PushTextWrapPos();
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    private string Text(string name, string english)
    {
        return texts?.Fetch(name, english) ?? english;
    }
}
