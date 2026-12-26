//
// ProjectsPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Projects;

/// <summary>The projects of the person as tiles, with what can be done to each.</summary>
/// <param name="texts">The language of the person.</param>
/// <param name="shelf">Has the projects. Null where each is a folder of the computer.</param>
/// <param name="outside">Lets the person choose a file.</param>
public sealed class ProjectsPanel(ILocalizationManager texts, IProjectShelf? shelf = null, IOutsideFiles? outside = null) : IEditorPanel
{
    private const float Tile = 168;

    private static readonly PanelIcon Folder = new("folder", [[new Vector2(0.12f, 0.8f), new Vector2(0.12f, 0.2f), new Vector2(0.42f, 0.2f), new Vector2(0.5f, 0.32f), new Vector2(0.88f, 0.32f), new Vector2(0.88f, 0.8f), new Vector2(0.12f, 0.8f)]]);

    private string? _asked, _selected, _problem;
    private bool _hadKeyboard, _isNewField;
    private string _name = "";
    private string? _renaming;

    public string Id => IProjectShelf.Panel;

    public string Title => texts.Text("title", "Projects");

    // An agent reads the panel once, and a person sees it again on the next frame.
    private static bool IsForAgent => CommandContext.Current != null;

    public void Draw(IPanelUi ui)
    {
        if (shelf == null)
        {
            ui.Text(texts.Text("missing", "On this computer a project is a folder. Start Fluint with another one to work on that."), ThemeColor.Muted);
            return;
        }

        using (ui.Line())
        {
            if (ui.Button("new", texts.Text("new", "New"), true))
            {
                Try(() => shelf.New());
            }

            using (ui.PersonOnly())
            {
                if (outside != null && ui.Button("open_file", texts.Text("open_file", "Open a file..."), hint: texts.Text("open_file.hint", "A .level, or the folder of a project as a .zip")))
                {
                    outside.AskForFile();
                }

                if (shelf.HasFolders && ui.Button("open_folder", texts.Text("open_folder", "Open a folder..."), hint: texts.Text("open_folder.hint", "Fluint on this computer can work on the same folder")))
                {
                    Try(shelf.OpenFolder);
                }

                if (ui.Button("download", texts.Text("download", "Download"), hint: texts.Text("download.hint", "What is open now, as a .zip with the folder that it is on a computer")))
                {
                    Try(shelf.Give);
                }
            }
        }

        if ((_problem ?? shelf.Problem) is { } problem)
        {
            ui.Text(problem, ThemeColor.Problem);
        }

        DrawRoom(ui, shelf);
        DrawQuestion(ui, shelf);
        DrawName(ui, shelf);
        if (shelf.Current == null)
        {
            ui.Text(texts.Text("not_yet", "What is open is not one of these yet. It is as soon as you change something."), ThemeColor.Muted);
        }

        var all = shelf.All;
        Action? then = null;
        var opensMenu = false;
        var isFree = ui.List("projects", all.Count, i =>
        {
            var project = all[i];
            var action = ui.Row($"project.{project.Id}", project.Name, selected: project.Id == (_selected ?? shelf.Current), hint: HintOf(project),
                look: new RowLook(Folder) { Note = project.IsElsewhere ? texts.Text("elsewhere", "Open in another window") : texts.Ago(project.Changed, DateTime.UtcNow), Picture = IsForAgent ? null : shelf.PictureOf(project.Id) });
            switch (action)
            {
                case RowAction.None:
                    break;
                case RowAction.Activate:
                    then = () => shelf.Open(project.Id);
                    break;
                case RowAction.Menu:
                    (_selected, opensMenu) = (project.Id, true);
                    break;
                default:
                    _selected = project.Id; // The problem stays, or the tiles would move under the second click.
                    break;
            }
        }, tile: Tile);
        if (isFree)
        {
            (_selected, _problem) = (null, null);
        }

        DrawMenu(ui, shelf, opensMenu);
        if (then != null)
        {
            Try(then);
        }
    }

    private string HintOf(ShelvedProject project)
    {
        var hint = $"{project.Name}, {texts.Ago(project.Changed, DateTime.UtcNow)}, {texts.SizeOf(project.Size)}";
        return project.IsElsewhere ? $"{hint}. {texts.Text("elsewhere", "Open in another window")}" : project.IsFolder ? $"{hint}. {texts.Text("is_folder", "A folder of this computer")}" : hint;
    }

    private void DrawRoom(IPanelUi ui, IProjectShelf from)
    {
        if (from.Room is not { } room)
        {
            return;
        }

        var used = texts.Text("room", "The browser says that {0} of {1} are used.", texts.SizeOf(room.Used), texts.SizeOf(room.Limit));
        if (room.IsNearlyFull)
        {
            ui.Text($"{used} {texts.Text("room.full", "That is nearly all. Download what matters, or delete what you do not need.")}", ThemeColor.Problem);
        }
        else
        {
            ui.Text(room.IsSafe ? used : $"{used} {texts.Text("room.unsafe", "The browser may throw projects away when the computer runs out of room. Download what matters.")}", ThemeColor.Muted);
        }
    }

    private void DrawQuestion(IPanelUi ui, IProjectShelf from)
    {
        if (from.All.FirstOrDefault(project => project.Id == _asked) is not { } project)
        {
            _asked = null;
            return;
        }

        using (ui.Card())
        using (ui.PersonOnly())
        {
            ui.Text(project.IsFolder ? texts.Text("forget.ask", "Take {0} from this list? The folder stays as it is.", project.Name)
                : texts.Text("delete.ask", "Delete {0}? It is gone from this browser, and there is no way back.", project.Name));
            using (ui.Line())
            {
                if (ui.Button("delete.yes", project.IsFolder ? texts.Text("forget", "Take it out") : texts.Text("delete", "Delete"), true))
                {
                    _asked = null;
                    Try(() => from.Delete(project.Id));
                }

                if (ui.Button("delete.no", texts.Text("keep", "Keep it")))
                {
                    _asked = null;
                }
            }
        }
    }

    private void DrawName(IPanelUi ui, IProjectShelf from)
    {
        if (from.All.FirstOrDefault(project => project.Id == _renaming) is not { } project)
        {
            _renaming = null;
            return;
        }

        using (ui.Line())
        {
            ui.Text(texts.Text("new_name", "New name of {0}", project.Name), ThemeColor.Muted);
            if (ui.TextField("name", ref _name, "", focus: _isNewField && !IsForAgent))
            {
                _renaming = null;
                Try(() => from.Rename(project.Id, _name));
                return;
            }

            if (IsForAgent)
            {
                return;
            }

            // Done without another name, or with Esc.
            if (!_isNewField && _hadKeyboard && !ui.HasKeyboard)
            {
                _renaming = null;
            }

            (_isNewField, _hadKeyboard) = (false, ui.HasKeyboard);
        }
    }

    private void DrawMenu(IPanelUi ui, IProjectShelf from, bool opens)
    {
        var project = from.All.FirstOrDefault(one => one.Id == (_selected ?? from.Current));
        var chosen = ui.Menu("menu", opens, () => project == null ? [] :
        [
            new PanelMenuItem("open", texts.Text("open", "Open"), IsEnabled: !project.IsElsewhere && project.Id != from.Current),
            new PanelMenuItem("rename", texts.Text("rename", "Rename"), IsEnabled: !project.IsElsewhere),
            new PanelMenuItem("copy", texts.Text("copy", "Make a copy")),
            new PanelMenuItem("delete", project.IsFolder ? texts.Text("forget.menu", "Take out of the list...") : texts.Text("delete.menu", "Delete..."), IsEnabled: !project.IsElsewhere, StartsGroup: true, IsPersonOnly: true)
        ]);
        switch (chosen)
        {
            case "open":
                Try(() => from.Open(project!.Id));
                break;
            case "rename":
                (_renaming, _name, _isNewField, _hadKeyboard, _problem) = (project!.Id, project.Name, true, false, null);
                break;
            case "copy":
                Try(() => from.Copy(project!.Id));
                break;
            case "delete":
                _asked = project!.Id;
                break;
        }
    }

    private void Try(Action act)
    {
        try
        {
            _problem = null;
            act();
        }
        catch (LevelEditException exception)
        {
            _problem = $"{exception.Message} {exception.Hint}".TrimEnd();
        }
    }
}
