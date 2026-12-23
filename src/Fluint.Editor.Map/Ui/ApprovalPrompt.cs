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
///     in the menu bar until the person clicks it. An open question does not change into another one either.
/// </remarks>
internal sealed class ApprovalPrompt(MapController map, Theme theme, IApprovalRequests? approvals, ILocalizationManager? texts) : IDisposable
{
    private const float Width = 680, ChangesHeight = 250;
    private const int MostLines = 4000;

    private readonly HashSet<int> _closed = [.. approvals?.Requests.Select(request => request.Id) ?? []];
    private readonly HashSet<string> _folded = [];
    private readonly IDisposable? _showing = approvals?.ShowQuestions();
    private string _reason = "";
    private int? _shown;

    public bool IsOpen => _shown != null;

    private Palette Palette => theme.Palette;

    public void Dispose()
    {
        _showing?.Dispose();
    }

    /// <summary>The button in the menu bar, while there is something to answer or to read.</summary>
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
        if (Button($"{text}{(others > 0 ? $" (+{others})" : "")}###approvals", 0, first.State == ApprovalState.Waiting))
        {
            _shown = first.Id;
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

        const string popup = "###approval";
        if (!ImGui.IsPopupOpen(popup))
        {
            ImGui.OpenPopup(popup);
        }

        var screen = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(screen.Pos + screen.Size / 2, ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(Math.Min(Width, screen.Size.X - 40), 0));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, theme.Inside(6, 4));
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
        theme.Heading(Text("approval.subject", "Module"));
        Wrapped(question.Subject);
        Wrapped(question.Facts, Palette.Muted);
        theme.Heading(string.Format(Text("approval.words", "What \"{0}\" says it does (not checked)"), question.AskedBy));
        Wrapped(question.Words.Length > 0 ? $"\"{question.Words}\"" : Text("approval.no_words", "Nothing."));
        ImGui.Dummy(new Vector2(0, 2));
        Wrapped(question.Warning, Palette.Problem);
        DrawChanges(question.Changes);

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##reason", Text("approval.reason", "If not: why? The program is told. (optional)"), ref _reason, 200);
        ImGui.Dummy(new Vector2(0, 2));

        // Grey while an agent moves the mouse, so that it is clear why nothing happens. The clicks would not count anyway.
        ImGui.BeginDisabled(!approvals!.CanAnswer);
        if (Button(Text("approval.refuse", "Don't allow"), 130, true))
        {
            Leave(request);
        }

        ImGui.SameLine();
        // With the mouse only: a key that was pressed by accident must not start anything.
        if (Button(Text("approval.allow", "Allow"), 110, false) && ImGui.IsMouseReleased(ImGuiMouseButton.Left))
        {
            approvals.Allow(request.Id);
        }

        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        Wrapped(approvals.CanAnswer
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
        if (Button(Text("approval.close", "Close"), 110, true))
        {
            Leave(request);
        }

        if (!request.CanUndo)
        {
            return;
        }

        ImGui.SameLine();
        ImGui.BeginDisabled(!approvals!.CanAnswer);
        if (Button(Text("approval.undo", "Undo"), 110, false))
        {
            approvals.Undo(request.Id);
        }

        ImGui.EndDisabled();
        Theme.Tooltip(Text("approval.undo.hint", "Goes back to what was there before"));
        ImGui.SameLine();
        if (Button(Text("approval.keep", "Keep it"), 110, false))
        {
            Forget(request);
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        Wrapped(Text("approval.try", "Close this to try it. Undo stays in the menu bar until you keep it."), Palette.Muted);
    }

    private void Leave(ApprovalRequest request)
    {
        if (request.State == ApprovalState.Waiting && !approvals!.Refuse(request.Id, _reason))
        {
            return; // An agent holds the mouse.
        }

        // One that is still running, or can be undone, stays in the menu bar.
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
        theme.Heading(string.Format(Text("approval.changes", "What is different: {0} file(s), {1} line(s) added, {2} removed"),
            changes.Count, changes.Sum(change => change.Added), changes.Sum(change => change.Removed)));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.Vector(Palette.Backdrop));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, theme.Inside(-2, -4));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(theme.Space, 2));
        ImGui.BeginChild("changes", new Vector2(0, ChangesHeight), ImGuiChildFlags.AlwaysUseWindowPadding);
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
                    ApprovalMark.Note => ("... ", Palette.Faint),
                    _ => ("  ", Palette.Muted)
                };
                // Wrapped and not cut off, so that nothing can hide far to the right.
                Wrapped(mark + line.Text, color);
            }

            if (change.Lines.Count > left)
            {
                Wrapped(string.Format(Text("approval.too_long", "{0} more line(s) are not shown here. Read them in the module's folder first."),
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
        if (ImGui.InvisibleButton(change.Path, new Vector2(width, 22)) && !_folded.Remove(change.Path))
        {
            _folded.Add(change.Path);
        }

        var list = ImGui.GetWindowDrawList();
        list.AddRectFilled(at, at + new Vector2(width, 22), Theme.Color(ImGui.IsItemHovered() ? Palette.Hover : Palette.Raised), 4);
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

    private bool Button(string text, float width, bool isPrimary)
    {
        if (isPrimary && width > 0)
        {
            return Inspector.Primary(theme, text, width);
        }

        // Without a width it is the one in the menu bar, as high as the menus.
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(isPrimary ? Palette.Accent : Palette.Text));
        // One step lighter than the dialog, which has the colour that buttons usually have.
        ImGui.PushStyleColor(ImGuiCol.Button, isPrimary ? Theme.Vector(Palette.Accent, 0.16f) : Theme.Vector(width > 0 ? Palette.Hover : Palette.Raised));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.Vector(Palette.Pressed));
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
