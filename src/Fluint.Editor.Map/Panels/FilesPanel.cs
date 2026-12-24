//
// FilesPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Panels;

/// <summary>The files of the project: folders on the left, what is in one of them on the right. From here they are dragged into the views.</summary>
/// <remarks>It changes files only with the commands for files, so that the same rules hold for everybody.</remarks>
public sealed class FilesPanel : MapPanel, IDisposable
{
    public const string PanelId = "map.files";

    private const float TileWidth = 96;

    private (FilesView View, string? Path, int Index) _chosen = (null!, null, -1);
    private readonly ICommandRunner? _commands;
    private readonly FilesLookup? _files;
    private readonly InstancedView<IReadOnlyList<IFileOpener>> _openers;
    private readonly IVirtualFileSystem? _project;
    private readonly Thumbnails _thumbnails;
    private IReadOnlySet<string> _expanded = new HashSet<string> { "" };
    private string _folder = "";
    private bool _hadKeyboard;
    private bool _isNewField;
    private FileEntry? _menuFor;
    private string _newName = "";
    private string? _problem;
    private FileEntry? _renaming;
    private int _reveals;
    private FileKind _kind;
    private readonly LevelPictures? _levels;
    private readonly MaterialColors _colors;
    private string _search = "";
    private string? _selected;

    public FilesPanel(ModulePacket packet, ILocalizationManager texts, IVirtualFileSystem? project = null, ICommandRunner? commands = null,
        IImageReader? images = null, ILevelDocuments? documents = null, IPrefabs? prefabs = null, ISolidTriangulator? triangulator = null,
        IMaterialPalette? palette = null) : base(packet, texts)
    {
        (_project, _commands) = (project, commands);
        _openers = packet.ViewInstances<IReadOnlyList<IFileOpener>>(modules => [.. modules.OfType<IFileOpener>()]);
        _files = project == null ? null : new FilesLookup(project);
        _thumbnails = new Thumbnails(images);
        _levels = documents == null || triangulator == null ? null : new LevelPictures(documents, prefabs, triangulator);
        _colors = new MaterialColors(palette);
    }

    public override string Id => PanelId;

    public override string Title => Text("files.title", "Files");

    // An agent reads the panel once, and a person sees it again on the next frame.
    private static bool IsForAgent => CommandContext.Current != null;

    public void Dispose()
    {
        _files?.Dispose();
        _thumbnails.Dispose();
    }

    internal override void Draw(IPanelUi ui, MapWindow window)
    {
        if (_project == null || _files == null || _commands == null)
        {
            ui.Text(Text("files.missing", "No loaded module provides the files of the project."), ThemeColor.Muted);
            return;
        }

        if (!IsForAgent)
        {
            _thumbnails.Begin(window.Graphics);
            _levels?.Begin();
        }

        Follow();
        var view = _files.Current;
        DrawTools(ui, window, view);
        DrawName(ui, window);
        if (_problem != null)
        {
            ui.Text(_problem, ThemeColor.Problem);
        }

        if (view.Problem != null)
        {
            ui.Text(view.Problem, ThemeColor.Problem);
        }

        // What was done is done afterwards, because it can change what is just being shown.
        Action? then = null;
        var opensMenu = false;
        using (ui.Columns(1, 4))
        {
            DrawFolders(ui, window, view, action => then = action, ref opensMenu);
            DrawFiles(ui, window, view, action => then = action, ref opensMenu);
        }

        then?.Invoke();
        if (ui.Menu("menu", opensMenu, MenuItems) is { } chosen)
        {
            Choose(chosen, window);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // What there is
    // ---------------------------------------------------------------------------------------------------------

    private void Follow()
    {
        if (!_files!.Update(_folder, _search.Trim(), _kind, _expanded, IsForAgent))
        {
            return;
        }

        // The folder was deleted or renamed by another program. The one around it is still there.
        var view = _files.Current;
        if (view.For.Folder == _folder && view.Folder != _folder && view.Problem == null)
        {
            _folder = view.Folder;
        }
    }

    private void GoTo(string folder)
    {
        (_folder, _selected, _menuFor, _search, _kind, _problem) = (folder, null, null, "", FileKind.All, null);
        Expand(FilePaths.FolderOf(folder));
        _reveals++;
    }

    // A new set and not another one in the same, because the thread that looks reads it.
    private void Expand(string folder)
    {
        var all = new HashSet<string>(_expanded) { "" };
        for (; folder != ""; folder = FilePaths.FolderOf(folder))
        {
            all.Add(folder);
        }

        if (all.Count != _expanded.Count)
        {
            _expanded = all;
        }
    }

    private void Toggle(string folder)
    {
        var all = new HashSet<string>(_expanded);
        _ = all.Remove(folder) || all.Add(folder);
        _expanded = all;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    private void DrawTools(IPanelUi ui, MapWindow window, FilesView view)
    {
        using (ui.Line())
        {
            var kinds = Enum.GetValues<FileKind>();
            var names = Array.ConvertAll(kinds, NameOf);
            var kind = NameOf(_kind);
            if (ui.Choice("kind", ref kind, names, open: true))
            {
                (_kind, _selected, _menuFor, _problem) = (kinds[Array.IndexOf(names, kind)], null, null, null);
            }

            if (ui.TextField("search", ref _search, "", Text("files.search", "Search the project"), true))
            {
                (_selected, _menuFor, _problem) = (null, null, null);
            }

            DrawPath(ui, window);
            if (ui.Button("new_folder", Text("files.new_folder", "New folder")))
            {
                NewFolder(window);
            }

            // Only while there is something that they can be done to.
            if (SelectedIn(view) is { } selected)
            {
                if (ui.Button("rename", Text("files.rename", "Rename")))
                {
                    BeginRename(selected);
                }

                using (ui.PersonOnly())
                {
                    if (ui.Button("delete", Text("files.delete", "Delete"), hint: Text("files.delete.hint", "Moves it to the trash of the project")))
                    {
                        AskToDelete(selected.Path, window);
                    }
                }
            }

            // Where a trash that is empty cannot be emptied, the button would only be in the way.
            if (view.InTrash > 0)
            {
                using (ui.PersonOnly())
                {
                    if (ui.Button("empty_trash", Text("files.empty_trash", "Empty trash"), hint: Text("files.in_trash", "Deletions in the trash: {0}", view.InTrash)))
                    {
                        AskToEmptyTrash(view.InTrash, window);
                    }
                }
            }
        }
    }

    // The way to here, from the project down. Each part is a place to go and to drop something.
    private void DrawPath(IPanelUi ui, MapWindow window)
    {
        string? wanted = null;
        for (var end = 0; end >= 0;)
        {
            var part = _folder[..end];
            var isLast = end == _folder.Length;
            if (ui.Link($"path.{part}", isLast ? NameOf(part, window) : $"{NameOf(part, window)}  /", isLast ? ThemeColor.Text : ThemeColor.Muted))
            {
                wanted = part;
            }

            AcceptInto(ui, part, window);
            end = isLast ? -1 : _folder.IndexOf('/', end == 0 ? 0 : end + 1) is >= 0 and var next ? next : _folder.Length;
        }

        if (wanted != null)
        {
            GoTo(wanted);
        }
    }

    private void DrawName(IPanelUi ui, MapWindow window)
    {
        if (_renaming is not { } file)
        {
            return;
        }

        var ending = FilePaths.EndingOf(file);
        using (ui.Line())
        {
            ui.Text(Text("files.new_name", "New name of {0}", file.Name), ThemeColor.Muted);
            if (ui.TextField($"name.{file.Path}", ref _newName, "", focus: _isNewField && !IsForAgent))
            {
                Rename(file, _newName.Trim() + ending, window);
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
            if (ending != "")
            {
                ui.Text(ending, ThemeColor.Muted);
            }
        }
    }

    private void DrawFolders(IPanelUi ui, MapWindow window, FilesView view, Action<Action> then, ref bool opensMenu)
    {
        var menu = false;
        var here = 0;
        while (here < view.Folders.Count && view.Folders[here].Path != _folder)
        {
            here++;
        }

        ui.List("folders", view.Folders.Count, i =>
        {
            var row = view.Folders[i];
            var action = ui.Row($"folder.{row.Path}", NameOf(row.Path, window), row.Depth, row.Path == _folder && _search.Length == 0 && _kind == FileKind.All, row.IsExpanded,
                look: new RowLook(Icons.Group));
            Offer(ui, row.Path);
            AcceptInto(ui, row.Path, window);
            switch (action)
            {
                case RowAction.Toggle:
                    then(() => Toggle(row.Path));
                    break;
                case RowAction.Activate when row.IsExpanded != null:
                    then(() => Toggle(row.Path));
                    break;
                case RowAction.Menu when row.Path != "":
                    (_menuFor, menu) = (new FileEntry(row.Path, true, 0, default), true);
                    break;
                case RowAction.None or RowAction.Activate or RowAction.Menu:
                    break;
                default:
                    then(() => GoTo(row.Path));
                    break;
            }
        }, (here, $"{_reveals}"));
        opensMenu |= menu;
    }

    private void DrawFiles(IPanelUi ui, MapWindow window, FilesView view, Action<Action> then, ref bool opensMenu)
    {
        var menu = false;
        var files = view.Files;
        var isSearch = view.For.IsEverywhere;
        SelectedIn(view);
        var isFree = ui.List("files", files.Count, i =>
        {
            var file = files[i];
            var action = ui.Row($"file.{file.Path}", LabelOf(file), selected: file.Path == _selected, hint: HintOf(file, isSearch), look: LookOf(file, window.Controller));
            Offer(ui, file.Path);
            if (file.IsFolder)
            {
                AcceptInto(ui, file.Path, window);
            }

            switch (action)
            {
                case RowAction.None:
                    break;
                case RowAction.Activate:
                    then(() => Open(file, window));
                    break;
                case RowAction.Menu:
                    (_selected, _menuFor, menu) = (file.Path, null, true);
                    break;
                default:
                    (_selected, _menuFor, _problem) = (file.Path, null, null);
                    break;
            }
        }, (_chosen.Index, _selected ?? ""), TileWidth);
        if (!isSearch)
        {
            AcceptInto(ui, _folder, window);
        }

        if (isFree)
        {
            (_selected, _menuFor, _problem) = (null, null, null);
        }

        opensMenu |= menu;
    }

    // Only looked for again when there is something new, because there may be thousands.
    private FileEntry? SelectedIn(FilesView view)
    {
        if (!ReferenceEquals(_chosen.View, view) || _chosen.Path != _selected)
        {
            var index = _selected == null ? -1 : view.Files.Count - 1;
            while (index >= 0 && view.Files[index].Path != _selected)
            {
                index--;
            }

            _chosen = (view, _selected, index);
        }

        return _chosen.Index < 0 ? null : view.Files[_chosen.Index];
    }

    private string NameOf(string folder, MapWindow window)
    {
        return folder == "" ? window.ProjectName : FilePaths.NameOf(folder);
    }

    private string NameOf(FileKind kind)
    {
        return kind switch
        {
            FileKind.Levels => Text("files.kind.levels", "Levels"),
            FileKind.Flows => Text("files.kind.flows", "Flows"),
            FileKind.Prefabs => Text("files.kind.prefabs", "Prefabs"),
            FileKind.Materials => Text("files.kind.materials", "Materials"),
            _ => Text("files.kind.all", "All")
        };
    }

    // The picture says already what kind it is, where Fluint knows it.
    private string LabelOf(FileEntry file)
    {
        return file.IsFolder ? file.Name
            : LevelFiles.IsOld(file.Name) ? Text("files.old", "{0} (old)", file.Name)
            : FilePaths.KindOf(file.Name) != FileKind.All ? file.Name[..^FilePaths.EndingOf(file).Length] : file.Name;
    }

    private string? HintOf(FileEntry file, bool isSearch)
    {
        var place = isSearch || file.Name.Length > 14 ? file.Path : null;
        return file.IsFolder || !LevelFiles.IsOld(file.Name) ? place
            : Text("files.old.hint", "A level of an older version of Fluint. It can be opened, and is saved as a .level file.");
    }

    private RowLook LookOf(FileEntry file, MapController map)
    {
        var look = new RowLook(Icons.Of(file), ThemeColor.Muted, !file.IsFolder && LevelFiles.IsOld(file.Name));
        if (file.IsFolder || IsForAgent)
        {
            return look;
        }

        if (MaterialFiles.NameOf(file.Path) is { } material)
        {
            return look with { Picture = map.Images?.Find(material)?.Pixels is { } pixels ? _thumbnails.Of(pixels) : null, Swatch = _colors.Of(map, material) };
        }

        return _levels?.Of(file) is { } drawing
            ? look with { Drawing = canvas => drawing.Draw(canvas, new Vector2(6, 5), canvas.Size - new Vector2(6, 5)) }
            : look with { Picture = _thumbnails.Of(file, _project!) };
    }

    // ---------------------------------------------------------------------------------------------------------
    // Dragging
    // ---------------------------------------------------------------------------------------------------------

    private static void Offer(IPanelUi ui, string path)
    {
        if (path != "")
        {
            ui.Offer(new PanelDrag(PanelDrag.File, path, FilePaths.NameOf(path)));
        }
    }

    private void AcceptInto(IPanelUi ui, string folder, MapWindow window)
    {
        var dropped = ui.Accept(drop =>
        {
            if (drop.Item is not { Kind: PanelDrag.File, Value: var path })
            {
                return null;
            }

            return FilePaths.FolderOf(path) == folder ? new DropAnswer(Text("files.drop.same", "It is in this folder already"), true)
                : folder != "" && FilePaths.IsIn(folder, path) ? new DropAnswer(Text("files.drop.itself", "A folder cannot be moved into itself"), true)
                : new DropAnswer(Text("files.drop.move", "Move to {0}", NameOf(folder, window)));
        });
        if (dropped != null)
        {
            Move(dropped.Item.Value, FilePaths.In(folder, FilePaths.NameOf(dropped.Item.Value)), window);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Doing something
    // ---------------------------------------------------------------------------------------------------------

    private IReadOnlyList<PanelMenuItem> MenuItems()
    {
        var file = _menuFor ?? SelectedIn(_files!.Current);
        return
        [
            new PanelMenuItem("open", Text("files.open", "Open"), IsEnabled: file != null && CanOpen(file)),
            new PanelMenuItem("rename", Text("files.rename", "Rename"), IsEnabled: file != null, StartsGroup: true),
            new PanelMenuItem("delete", Text("files.delete", "Delete"), IsEnabled: file != null, IsPersonOnly: true),
            new PanelMenuItem("new_folder", Text("files.new_folder", "New folder"), StartsGroup: true)
        ];
    }

    private void Choose(string item, MapWindow window)
    {
        var file = _menuFor ?? SelectedIn(_files!.Current);
        _menuFor = null;
        switch (item)
        {
            case "open" when file != null:
                Open(file, window);
                break;
            case "rename" when file != null:
                BeginRename(file);
                break;
            case "delete" when file != null:
                AskToDelete(file.Path, window);
                break;
            case "new_folder":
                NewFolder(window);
                break;
        }
    }

    private bool CanOpen(FileEntry file)
    {
        return OpenerOf(file) != null || file.IsFolder || MapFiles.CanOpen(file.Name);
    }

    private void Open(FileEntry file, MapWindow window)
    {
        if (file.IsFolder)
        {
            GoTo(file.Path);
        }
        else if (OpenerOf(file) is { } opener)
        {
            try
            {
                opener.Open(file.Path, CommandContext.Current?.Caller.Name ?? "You");
                _problem = null;
            }
            catch (Exception exception) when (exception is LevelEditException or PanelException)
            {
                _problem = exception.Message;
            }
        }
        else if (!CanOpen(file))
        {
            window.Controller.Say(Text("files.cannot_open", "Fluint cannot open {0}.", file.Name), true);
        }
        else if (IsForAgent)
        {
            // Without a question that only the person could answer. The level that is open stays open.
            Run("level-open", new { level = file.Path }, window);
        }
        else
        {
            window.Controller.OpenFile?.Invoke(file.Path);
        }
    }

    // Whoever knows this kind of file: a module that can come and go.
    private IFileOpener? OpenerOf(FileEntry file)
    {
        return file.IsFolder ? null : _openers.Value.FirstOrDefault(opener => opener.CanOpen(file.Path));
    }

    private void NewFolder(MapWindow window)
    {
        var name = Text("files.new_folder.name", "New folder");
        var path = FilePaths.In(_folder, name);
        for (var number = 2; _project!.Find(path) != null; number++)
        {
            path = FilePaths.In(_folder, $"{name} {number}");
        }

        if (Run("folder-create", new { path }, window))
        {
            (_selected, _search) = (path, "");
            BeginRename(new FileEntry(path, true, 0, default));
        }
    }

    private void BeginRename(FileEntry file)
    {
        (_renaming, _newName, _isNewField, _hadKeyboard, _problem) = (file, file.Name[..^FilePaths.EndingOf(file).Length], true, false, null);
    }

    private void Rename(FileEntry file, string name, MapWindow window)
    {
        if (name.Contains('/'))
        {
            _problem = Text("files.slash", "A name cannot have a / in it. To move a file, drag it onto a folder.");
            _renaming = null;
            return;
        }

        _renaming = null;
        if (name != file.Name)
        {
            Move(file.Path, FilePaths.In(FilePaths.FolderOf(file.Path), name), window);
        }
    }

    private void Move(string from, string to, MapWindow window)
    {
        if (!Run("file-move", new { from, to }, window))
        {
            return;
        }

        // Where the person is may have moved with it.
        _folder = FilePaths.After(_folder, from, to);
        _selected = _selected == null ? null : FilePaths.After(_selected, from, to);
        _expanded = _expanded.Select(folder => FilePaths.After(folder, from, to)).ToHashSet();
    }

    private void AskToDelete(string path, MapWindow window)
    {
        window.Ask(Text("files.delete.title", "Delete {0}?", FilePaths.NameOf(path)),
            Text("files.delete.text", "{0} goes to the trash of the project. It stays there until the trash is emptied.", path),
            Text("files.delete", "Delete"), () =>
            {
                if (Run("file-delete", new { path }, window) && _selected == path)
                {
                    _selected = null;
                }
            });
    }

    private void AskToEmptyTrash(int count, MapWindow window)
    {
        window.Ask(Text("files.empty.title", "Empty the trash?"),
            Text("files.empty.text", "Everything that was deleted in this project is removed for good. Deletions in the trash: {0}. Nothing brings them back.", count),
            Text("files.empty_trash", "Empty trash"), () => Run("trash-empty", new { }, window));
    }

    /// <summary>Without a context, so that what an agent pressed here is checked for the agent.</summary>
    private bool Run(string command, object arguments, MapWindow window)
    {
        var result = _commands!.Run(command, JsonSerializer.SerializeToElement(arguments));
        var isDone = result.Status == CommandStatus.Success;
        _problem = isDone ? null : ProblemOf(result);
        window.Controller.Say(isDone ? result.Message : _problem!, !isDone);
        return isDone;
    }

    // The hint of the command is about its parameters, which a person does not see.
    private string ProblemOf(CommandResult result)
    {
        return result.Data is JsonElement { ValueKind: JsonValueKind.Object } data && data.TryGetProperty("error", out var error)
                                                                                   && error.TryGetProperty("code", out var code) && code.GetString() is "prefab_in_use" or "material_in_use" or "folder_in_use"
            ? $"{error.GetProperty("message").GetString()} {Text("files.in_use", "Fluint cannot change the links in those files yet, so nothing was changed.")}"
            : result.Message;
    }
}
