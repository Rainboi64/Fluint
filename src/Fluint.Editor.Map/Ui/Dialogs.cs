//
// Dialogs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Ui;

/// <summary>The questions in the middle of the window: which level to open, under which name to save, what to do with changes.</summary>
internal sealed class Dialogs(MapController map, MapFiles files, IPanelLayout layout, Theme theme, ILocalizationManager? texts)
{
    private (string Title, string Text, string Yes, Action Then)? _ask;
    private string _format = "glb";
    private string _name = "";
    private bool _isNew;
    private Kind _kind;

    // What was wrong with a name, and with which. It is shown until the person types another one.
    private (string Name, string Text)? _problem;

    // Set when saving under a name is the answer to "Save changes?".
    private bool _thenGoOn;

    /// <summary>Lets the person choose another folder than that of the project, or null where that is not possible.</summary>
    public Action? OtherFolder
    {
        get;
        set;
    }

    private enum Kind
    {
        None,
        Open,
        SaveAs,
        Export,
        SaveLayout,
        MakePrefab,
        SaveAsPrefab,
        Ask
    }

    private Theme Theme => theme;

    private Palette Palette => theme.Palette;

    public bool IsOpen => _kind != Kind.None || files.Question != null;

    public void Open()
    {
        Show(Kind.Open);
    }

    public void Save()
    {
        // Asking for a name does not help when the level is somebody else's.
        if (!files.Save() && map.Document is { Path: null, Sharing: null or { MaySave: true } })
        {
            SaveAs();
        }
    }

    public void SaveAs()
    {
        _name = map.Document.Path == null ? "" : MapFiles.NameOf(map.Document);
        _thenGoOn = false;
        Show(Kind.SaveAs);
    }

    /// <summary>Asks what the prefab of the selection is called.</summary>
    public void MakePrefab()
    {
        if (map.Actions.HasSelection)
        {
            _name = files.FreePrefabName(map.Actions.PrefabName());
            Show(Kind.MakePrefab);
        }
    }

    public void SaveAsPrefab()
    {
        _name = map.Document.Path == null ? "" : files.FreePrefabName(MapFiles.NameOf(map.Document));
        Show(Kind.SaveAsPrefab);
    }

    public void Export()
    {
        _name = map.Document.Path == null ? "level" : MapFiles.NameOf(map.Document);
        Show(Kind.Export);
    }

    /// <summary>A question before something is done that a person may regret.</summary>
    /// <param name="title">The question.</param>
    /// <param name="text">What would happen.</param>
    /// <param name="yes">What the button says that does it.</param>
    /// <param name="then">Runs when that one is pressed.</param>
    public void Ask(string title, string text, string yes, Action then)
    {
        _ask = (title, text, yes, then);
        Show(Kind.Ask);
    }

    public void SaveLayout()
    {
        _name = layout.Workspace.IsBuiltIn ? "" : layout.Workspace.Title;
        Show(Kind.SaveLayout);
    }

    public void Draw()
    {
        // The question comes first; the dialog for a name is part of its answer "Save".
        if (files.Question != null && _kind != Kind.SaveAs)
        {
            _kind = Kind.None;
            Window("Save changes?", 420, Question, files.Cancel);
            return;
        }

        switch (_kind)
        {
            case Kind.Open:
                Window("Open", 460, DrawOpen, Close);
                break;
            case Kind.SaveAs:
                Window(map.Document.IsPrefab ? Text("dialog.save_prefab", "Save prefab") : "Save level", 420, DrawSaveAs, Close);
                break;
            case Kind.Export:
                Window("Export level", 440, DrawExport, Close);
                break;
            case Kind.MakePrefab:
                Window(Text("dialog.make_prefab", "Make prefab"), 440, DrawMakePrefab, Close);
                break;
            case Kind.SaveAsPrefab:
                Window(Text("dialog.save_as_prefab", "Save as prefab"), 440, DrawSaveAsPrefab, Close);
                break;
            case Kind.Ask:
                Window(_ask!.Value.Title, 440, DrawAsk, Close);
                break;
            case Kind.SaveLayout:
                Window("Save layout", 420, DrawSaveLayout, Close);
                break;
        }
    }

    private void Show(Kind kind)
    {
        (_kind, _isNew, _problem) = (kind, true, null);
    }

    private void Close()
    {
        if (_kind == Kind.SaveAs && _thenGoOn)
        {
            files.Cancel();
        }

        (_kind, _thenGoOn, _ask) = (Kind.None, false, null);
    }

    private void DrawAsk()
    {
        var (_, text, yes, then) = _ask!.Value;
        Wrapped(text);
        ImGui.Dummy(new Vector2(0, 8));
        // Not with Enter: it is about something that is hard to take back.
        if (theme.Primary(yes, 130))
        {
            Close();
            then();
            return;
        }

        ImGui.SameLine();
        CancelButton();
    }

    private void Question()
    {
        Wrapped($"{MapFiles.NameOf(files.Question!)} has changes that are not saved. They will be lost if you do not save them.");
        ImGui.Dummy(new Vector2(0, 8));
        if (theme.Primary("Save", 110) || ImGui.IsKeyPressed(ImGuiKey.Enter, false))
        {
            if (files.Question!.Path == null)
            {
                SaveAs();
                _thenGoOn = true;
            }
            else
            {
                files.SaveAndGoOn();
            }

            return;
        }

        ImGui.SameLine();
        if (ImGui.Button("Do not save", new Vector2(120, 30)))
        {
            files.GoOn();
            return;
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(100, 30)))
        {
            files.Cancel();
        }
    }

    private void DrawOpen()
    {
        var levels = files.List();
        if (levels.Count == 0)
        {
            Wrapped($"There are no levels in {files.Folder} yet.");
        }

        ImGui.BeginChild("levels", new Vector2(0, Math.Clamp(levels.Count, 1, 9) * 32 + 4));
        foreach (var (name, path, changed) in levels)
        {
            var at = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            if (ImGui.InvisibleButton(path, new Vector2(width, 30)))
            {
                Close();
                files.Open(path);
            }

            var list = ImGui.GetWindowDrawList();
            if (ImGui.IsItemHovered())
            {
                list.AddRectFilled(at, at + new Vector2(width, 30), Theme.Color(Palette.Hover), Theme.Rounding);
            }

            Theme.Icon(list, LevelFiles.IsPrefab(path) ? Icons.Copy : Icons.Block, at + new Vector2(16, 15), Theme.Color(path == map.Document.Path ? Palette.Accent : Palette.Muted), 15);
            Theme.Text(list, at + new Vector2(32, 7), name, Theme.Color(Palette.Text), 16);
            var when = changed.Date == DateTime.Today ? changed.ToString("HH:mm") : changed.ToString("d MMM yyyy");
            Theme.Text(list, at + new Vector2(width - Theme.Width(when, Theme.Small) - 10, 9), when, Theme.Color(Palette.Muted));
        }

        ImGui.EndChild();
        Folder();
        if (OtherFolder is { } other)
        {
            if (ImGui.Button($"{Text("dialog.other_folder", "Another folder...")}###other_folder", new Vector2(150, 30)))
            {
                Close();
                other();
                return;
            }

            ImGui.SameLine();
        }

        CancelButton();
    }

    private void DrawSaveAs()
    {
        NameField();
        Folder();
        var exists = files.Exists(_name);
        if (exists)
        {
            Problem(map.Document.IsPrefab ? ReplacesPrefab() : $"{_name.Trim()} exists already and will be replaced.");
        }

        ImGui.BeginDisabled(_name.Trim().Length == 0);
        var save = theme.Primary(exists ? "Replace" : "Save", 110);
        ImGui.EndDisabled();

        // Enter does the harmless thing only: replacing another level needs a click.
        if ((save || (!exists && _name.Trim().Length > 0 && ImGui.IsKeyPressed(ImGuiKey.Enter, false))) && files.SaveAs(_name))
        {
            var goOn = _thenGoOn;
            (_kind, _thenGoOn) = (Kind.None, false);
            if (goOn)
            {
                files.GoOn();
            }

            return;
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(100, 30)))
        {
            Close();
        }
    }

    private void DrawMakePrefab()
    {
        NameField(Text("dialog.prefab_example", "For example: door"));
        Wrapped(Text("dialog.make_prefab.text", "What is selected becomes a prefab, and its first copy takes its place. Copies change whenever the prefab does."));
        ImGui.Dummy(new Vector2(0, 4));
        if (_problem is { } problem && problem.Name == _name)
        {
            Problem(problem.Text);
        }

        var isNamed = _name.Trim().Length > 0;
        ImGui.BeginDisabled(!isNamed);
        var make = theme.Primary(Text("dialog.make", "Make prefab"), 130);
        ImGui.EndDisabled();
        if (make || (isNamed && ImGui.IsKeyPressed(ImGuiKey.Enter, false)))
        {
            if (map.Actions.MakePrefab(_name) is not { } error)
            {
                Close();
                return;
            }

            _problem = (_name, error.Code == "file_exists"
                ? Text("dialog.prefab_exists", "There is a prefab called {0} already. Use another name.", _name.Trim())
                : $"{error.Message} {error.Hint}".TrimEnd());
            _isNew = true; // Back into the field, to type another one.
        }

        ImGui.SameLine();
        CancelButton();
    }

    private void DrawSaveAsPrefab()
    {
        NameField(Text("dialog.prefab_example", "For example: door"));
        Wrapped(Text("dialog.save_as_prefab.text", "The prefab gets everything that is in the level now. Its copies are placed by the zero point of the level."));
        ImGui.Dummy(new Vector2(0, 2));
        Wrapped(Text("dialog.save_as_prefab.level", "{0} stays open and is not changed or saved by this.", MapFiles.NameOf(map.Document)));
        ImGui.Dummy(new Vector2(0, 4));
        var exists = files.Exists(_name, true);
        if (exists)
        {
            Problem(ReplacesPrefab());
        }

        var isNamed = _name.Trim().Length > 0;
        ImGui.BeginDisabled(!isNamed);
        var save = theme.Primary(exists ? Text("dialog.replace", "Replace") : Text("dialog.save", "Save"), 110);
        ImGui.EndDisabled();
        if ((save || (isNamed && !exists && ImGui.IsKeyPressed(ImGuiKey.Enter, false))) && files.SaveAsPrefab(_name))
        {
            Close();
            return;
        }

        ImGui.SameLine();
        CancelButton();
    }

    private void CancelButton()
    {
        if (ImGui.Button(Text("dialog.cancel", "Cancel"), new Vector2(100, 30)))
        {
            Close();
        }
    }

    private string ReplacesPrefab()
    {
        return Text("dialog.prefab_replaced", "There is a prefab called {0} already. It will be replaced, and all its copies change.", _name.Trim());
    }

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        return texts.Text(name, english, values);
    }

    private void DrawExport()
    {
        NameField();
        Theme.Heading("Format");
        foreach (var format in files.Formats)
        {
            if (ImGui.RadioButton(format.Name, format.Name == _format))
            {
                _format = format.Name;
            }

            ImGui.Indent(26);
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(Palette.Muted));
            Wrapped(format.Description);
            ImGui.PopStyleColor();
            ImGui.Unindent(26);
        }

        ImGui.Dummy(new Vector2(0, 2));
        ImGui.BeginDisabled(_name.Trim().Length == 0 || files.Formats.All(format => format.Name != _format));
        if (theme.Primary("Export", 110) && files.Export(_name.Trim(), _format))
        {
            Close();
        }

        ImGui.EndDisabled();
        Theme.Tooltip($"Into {Path.Combine(files.Folder, "exports")}, replacing files of the same name");
        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(100, 30)))
        {
            Close();
        }
    }

    private void DrawSaveLayout()
    {
        NameField("For example: lighting");
        Wrapped("The panels as they are now become a workspace of your own, for all levels.");
        ImGui.Dummy(new Vector2(0, 4));
        var name = _name.Trim();
        var exists = layout.Workspaces.Any(workspace => !workspace.IsBuiltIn && string.Equals(workspace.Title, name, StringComparison.OrdinalIgnoreCase));
        if (exists)
        {
            Problem($"{name} exists already and will be replaced.");
        }

        ImGui.BeginDisabled(name.Length == 0);
        var save = theme.Primary(exists ? "Replace" : "Save", 110);
        ImGui.EndDisabled();
        if (save || (!exists && name.Length > 0 && ImGui.IsKeyPressed(ImGuiKey.Enter, false)))
        {
            try
            {
                layout.Save(name, "You");
                Close();
                return;
            }
            catch (PanelException exception)
            {
                map.Say(exception.Message, true);
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(100, 30)))
        {
            Close();
        }
    }

    private void NameField(string example = "For example: harbour")
    {
        Theme.Heading("Name");
        if (_isNew)
        {
            ImGui.SetKeyboardFocusHere();
            _isNew = false;
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##levelname", example, ref _name, 80, ImGuiInputTextFlags.AutoSelectAll);
    }

    private void Folder()
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(Palette.Muted));
        Wrapped($"Project folder: {files.Folder}");
        ImGui.PopStyleColor();
        ImGui.Dummy(new Vector2(0, 4));
    }

    // A failure from the line at the bottom is repeated where the person is looking.
    private void Window(string title, float width, Action content, Action close)
    {
        var id = $"{title}###dialog";
        if (!ImGui.IsPopupOpen("###dialog"))
        {
            ImGui.OpenPopup("###dialog");
        }

        var screen = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(screen.Pos + screen.Size / 2, ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(width, 0));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Theme.Inside(6, 4));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10, 6));
        // ImGui counts a dialog as a window, but it lies above everything like a menu, so it has the same line around it.
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, ImGui.GetStyle().PopupBorderSize);
        // One step lighter than the dialog, which has the colour that buttons usually have.
        ImGui.PushStyleColor(ImGuiCol.Button, Theme.Vector(Palette.Hover));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.Vector(Palette.Pressed));
        if (ImGui.BeginPopupModal(id, ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings))
        {
            content();
            if (_problem == null && map.Message is { IsProblem: true, Age: < 6 } problem)
            {
                Problem(problem.Text);
            }

            if (ImGui.IsKeyPressed(ImGuiKey.Escape, false))
            {
                close();
            }

            if (!IsOpen)
            {
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }

        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(3);
    }

    private void Problem(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(Palette.Problem));
        Wrapped(text);
        ImGui.PopStyleColor();
    }

    private static void Wrapped(string text)
    {
        ImGui.PushTextWrapPos();
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }
}
