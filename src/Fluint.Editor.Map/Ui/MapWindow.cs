//
// MapWindow.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Approvals;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Localization;
using Fluint.Layer.Storage;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Layer.Windowing;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Ui;

/// <summary>The whole map editor on the screen: menu, tool bar, status bar and dialogs. Between them is the space for the panels.</summary>
/// <remarks>
///     It only draws and passes on. What clicks and keys mean is in <see cref="MapController" /> and the tools, which work
///     without a window.
/// </remarks>
public sealed class MapWindow : IDisposable
{
    private const float MenuHeight = 30, BarHeight = 46, StatusHeight = 28;

    // What a person is called in messages about the theme and the layout.
    private const string Person = "You";

    private readonly ApprovalPrompt _approval;
    private readonly MapController _controller;
    private readonly Dialogs _dialogs;
    private readonly InstancedView<IReadOnlyList<string>> _entities;
    private readonly MapFiles _files;
    private readonly IGraphicsFactory _graphics;
    private readonly IPanelLayout _layout;
    private readonly IMaterials? _library;
    private readonly IPanelHost _panels;
    private readonly MapRenderer _renderer;
    private readonly IInputScript? _script;
    private readonly ILocalizationManager? _texts;
    private readonly Theme _theme;
    private readonly ITheme? _themes;
    private readonly InstancedView<IReadOnlyList<IMapTool>> _tools;
    private readonly LevelWorkspace _workspace;
    private bool _hadPopup;
    private LayoutChange? _layoutChange;
    private MaterialChange? _materialChange;
    private MapNote? _note;
    private int _themeVersion;
    private string _title = "";
    private (string Text, Action Undo)? _undoable;

    public MapWindow(ModulePacket packet, IGraphicsFactory factory, LevelWorkspace workspace,
        ILevelEditor editor, ILevelDocuments documents, ISolidTriangulator triangulator, IMaterialPalette materials,
        IPanelLayout layout, IPanelHost panels, IVirtualFileSystem? project = null, ILevelExport? export = null,
        IInputScript? script = null, IBindingsManager? bindings = null, ITheme? themes = null,
        IApprovalRequests? approvals = null, ILocalizationManager? texts = null, IPrefabs? prefabs = null,
        IMaterials? library = null, IMaterialImages? images = null, IApplicationStorage? storage = null, ILogger? logger = null)
    {
        (_themes, _texts, _graphics) = (themes, texts, factory);
        _theme = new Theme(themes?.Current ?? new ThemeValues());
        _themeVersion = _theme.Palette.Version;
        _workspace = workspace;
        _script = script;
        // A view and not a copy: it follows when a module with a tool is added or replaced.
        _tools = packet.ViewInstances<IReadOnlyList<IMapTool>>(modules => [.. modules.OfType<IMapTool>()]);
        _entities = packet.ViewInstances<IReadOnlyList<string>>(modules =>
            [.. modules.OfType<IEntityCatalog>().SelectMany(catalog => catalog.Classes).Distinct(StringComparer.Ordinal)]);
        _controller = new MapController(workspace, editor, documents, triangulator, () => _tools.Value, new MapKeys(bindings), prefabs, texts, library, images);
        _files = new MapFiles(workspace, documents, project, export, _controller.Say, texts);
        (_layout, _panels, _layoutChange) = (layout, panels, layout.LastChange);
        (_library, _materialChange) = (library, library?.LastChange);
        _dialogs = new Dialogs(_controller, _files, layout, _theme, texts);
        _controller.OpenFile = _files.Open;
        Menu = new MapMenu(_controller, texts, _dialogs.MakePrefab);
        var placers = packet.ViewInstances<IReadOnlyList<IFilePlacer>>(modules => [.. modules.OfType<IFilePlacer>()]);
        Placing = new FilePlacing(_controller, () => placers.Value, texts);
        _approval = new ApprovalPrompt(_controller, _theme, approvals, texts);
        var looks = packet.ViewInstances<IReadOnlyList<ViewLookEntry>>(ViewLooks.Among);
        _controller.Looks = Looks = new LookChoice(_controller, () => looks.Value, storage, texts, logger);
        Looks.Load();
        _renderer = new MapRenderer(factory, materials, _theme.Palette, images) { Looks = () => looks.Value, Failed = Looks.Report };
        workspace.Map.IsOpen = true;
        _note = workspace.Map.Note;
    }

    internal MapController Controller => _controller;

    internal MapRenderer Renderer => _renderer;

    internal IGraphicsFactory Graphics => _graphics;

    /// <summary>What happens to a file that is dragged into a view.</summary>
    internal FilePlacing Placing
    {
        get;
    }

    /// <summary>What the project is called: the name of its folder.</summary>
    internal string ProjectName => Path.GetFileName(Path.TrimEndingDirectorySeparator(_files.Folder)) is { Length: > 0 } name ? name : _files.Folder;

    /// <summary>How every view draws the level.</summary>
    internal LookChoice Looks
    {
        get;
    }

    /// <summary>What can be done with the selection, for a right click in a panel.</summary>
    internal MapMenu Menu
    {
        get;
    }

    /// <summary>Whether more than one view is on the screen, so that the active one needs a mark.</summary>
    internal bool HasSeveralViews
    {
        get;
        private set;
    }

    private Theme Theme => _theme;

    private Palette Palette => _theme.Palette;

    /// <summary>Whether a dialog has the mouse and the keyboard.</summary>
    internal bool IsAsking => _dialogs.IsOpen || _approval.IsOpen;

    /// <inheritdoc cref="Dialogs.Ask" />
    internal void Ask(string title, string text, string yes, Action then)
    {
        _dialogs.Ask(title, text, yes, then);
    }

    public void Draw(IWindow window)
    {
        var start = Stopwatch.GetTimestamp();
        FollowTheme();
        FollowLayout();
        FollowNote();
        FollowMaterials();
        Looks.Follow();
        DrawFrame(window);

        var state = _workspace.Map;
        state.FrameTime += (Stopwatch.GetElapsedTime(start).TotalMilliseconds - state.FrameTime) * 0.05;
    }

    public void Dispose()
    {
        _approval.Dispose();
        Placing.Cancel();
        _controller.Close();
        _renderer.Dispose();
        _workspace.Map.IsOpen = false;
    }

    // Whoever changed the theme, the person sees it at once and can take it back.
    private void FollowTheme()
    {
        if (_themes == null || _themes.Current is not { } values || values.Version == _themeVersion)
        {
            return;
        }

        _themeVersion = values.Version;
        _theme.Update(values);
        if (_themes.LastChange is { } change)
        {
            Tell(change.Text, change.IsUndo ? null : () => _themes.Undo(Person));
        }
    }

    // The same for the layout, which has an undo of its own.
    private void FollowLayout()
    {
        if (_layout.LastChange is { } change && !ReferenceEquals(change, _layoutChange))
        {
            _layoutChange = change;
            Tell(change.Text, change.IsUndo ? null : () => _layout.Undo(Person));
        }
    }

    // And for what a command picked or moved in Edit mode for the person.
    private void FollowNote()
    {
        if (_workspace.Map.Note is not { } note || ReferenceEquals(note, _note))
        {
            return;
        }

        _note = note;
        if (note.Session == _controller.Session)
        {
            var step = note.Session.History.Undo.LastOrDefault();
            Tell(note.Text, () =>
            {
                if (note.Before is { } before)
                {
                    note.Session.Selection = before;
                }
                else if (ReferenceEquals(note.Session.History.Undo.LastOrDefault(), step)) // Otherwise it would take back something else.
                {
                    _controller.Actions.Undo();
                }
            });
        }
    }

    // And for materials, which all levels share.
    private void FollowMaterials()
    {
        if (_library?.LastChange is { } change && !ReferenceEquals(change, _materialChange))
        {
            _materialChange = change;
            Tell(change.Text, change.IsUndo ? null : () => _library.Undo(Person));
        }
    }

    private void Tell(string text, Action? undo)
    {
        _undoable = undo == null ? null : (text, undo);
        _controller.Say(text);
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is ThemeException or PanelException or LevelEditException)
        {
            _undoable = null;
            _controller.Say(exception.Message, true);
        }
    }

    private void DrawFrame(IWindow window)
    {
        var screen = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(screen.Pos);
        ImGui.SetNextWindowSize(screen.Size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0);
        ImGui.Begin("Map", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings
                           | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNavFocus);
        ImGui.PopStyleVar(2);
        ImGui.GetWindowDrawList().AddRectFilled(screen.Pos, screen.Pos + screen.Size, Theme.Color(Palette.Backdrop));

        // Before the input is handed out, so that Cmd+S is not also "S".
        var io = ImGui.GetIO();
        if (!io.WantTextInput && !IsAsking && !_controller.IsDragging)
        {
            FileShortcuts(window.InputManager);
        }

        var top = MenuHeight + BarHeight + 1;
        var area = new Vector2(screen.Size.X, Math.Max(screen.Size.Y - top - StatusHeight, 100));
        DrawPanels(window, screen.Pos + new Vector2(0, top), area, io);

        // While the selection follows the mouse without a button, a click anywhere means "there". It must not also press what
        // happens to be under it.
        ImGui.PushStyleVar(ImGuiStyleVar.DisabledAlpha, 1);
        ImGui.BeginDisabled(_controller.Transform.IsRunning);
        Panel("menu", Vector2.Zero, new Vector2(screen.Size.X, MenuHeight), new Vector2(8, 4), DrawMenu);
        Panel("bar", new Vector2(0, MenuHeight), new Vector2(screen.Size.X, BarHeight), new Vector2(8, 6), DrawBar);
        ImGui.EndDisabled();
        ImGui.PopStyleVar();
        Panel("status", new Vector2(0, top + area.Y + 1), new Vector2(screen.Size.X, StatusHeight - 1), new Vector2(12, 6), DrawStatus);

        // Closing the window with unsaved changes first asks here.
        window.AsksBeforeClosing = _workspace.Documents.Any(document => document.IsModified);
        if (window.IsCloseRequested)
        {
            window.IsCloseRequested = false;
            _files.LeaveAll(() =>
            {
                window.AsksBeforeClosing = false;
                window.Close();
            });
        }

        _dialogs.Draw();
        if (!_dialogs.IsOpen)
        {
            _approval.Draw(window.InputManager);
        }

        ImGui.End();
        _hadPopup = ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup);
        ShowTitle(window);
    }

    private static void Panel(string id, Vector2 position, Vector2 size, Vector2 padding, Action content)
    {
        ImGui.SetCursorPos(position);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, padding);
        ImGui.BeginChild(id, size, ImGuiChildFlags.AlwaysUseWindowPadding,
            ImGuiWindowFlags.NoNavFocus | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.PopStyleVar();
        content();
        ImGui.EndChild();
    }

    // ---------------------------------------------------------------------------------------------------------
    // The panels
    // ---------------------------------------------------------------------------------------------------------

    private void DrawPanels(IWindow window, Vector2 position, Vector2 area, ImGuiIOPtr io)
    {
        var map = _controller;
        // The menu is closed by the same Esc that would leave a tool, and by now it is closed already.
        var hasPopup = _hadPopup || ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup);
        // ImGui goes to the first field of a panel with Tab, also when nobody is typing. In a view that key is for Edit mode.
        ImGui.PushItemFlag(ImGuiItemFlags.NoTabStop, !io.WantTextInput);
        _layout.Draw(new PanelFrame(new Layer.Mathematics.Vector2(position.X, position.Y), new Layer.Mathematics.Vector2(area.X, area.Y))
        {
            Alone = map.State.Maximised is { } view ? ViewPanel.IdOf(view) : null,
            IsHeld = IsAsking || map.IsDragging,
            Fingers = window.GestureManager?.Snapshot ?? default,
            Update = Update
        });
        Placing.Update();
        ImGui.PopItemFlag();
        return;

        bool Update(string? panel)
        {
            LevelView? over = null;
            foreach (var kind in Enum.GetValues<LevelView>())
            {
                over = !IsAsking && panel == ViewPanel.IdOf(kind) ? kind : over;
            }

            // Esc puts back what is dragged from a panel, and nothing else.
            var isPutBack = _panels.Dragged != null && ImGui.IsKeyPressed(ImGuiKey.Escape, false);
            map.Update(window.InputManager, io.DeltaTime, over, !io.WantTextInput && !IsAsking && !hasPopup && !isPutBack && _panels.Keyboard == null,
                window.GestureManager?.Snapshot ?? default);

            // Every view says where it is when it is drawn. One that is closed or behind another tab does not.
            HasSeveralViews = map.State.Panes.Count > 1;
            map.State.Panes.Clear();
            var others = map.Document.Sessions.Where(session => session != map.Session).SelectMany(session => session.Selection.Objects).ToList();
            _renderer.Update(map.Scene, Palette, map.Session.Selection.Objects, others, map.IsDragging ? default : map.Hovered,
                map.Edit.Block is { } block ? (block, map.Session.Selection, map.IsDragging ? [] : map.HoveredElements) : null, map.ChosenPiece, map.Session.Inside);
            return map.IsDragging;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Menu
    // ---------------------------------------------------------------------------------------------------------

    // For the view that the mouse was in last, as with the key.
    private void DrawLooks()
    {
        var view = _controller.State.ActiveView;
        if (!ImGui.BeginMenu($"{Text("menu.look", "Look of {0}", _texts.NameOf(view))}###look"))
        {
            return;
        }

        foreach (var item in Looks.Items(view))
        {
            if (ImGui.MenuItem($"{item.Label}###{item.Id}", "", item.IsChosen))
            {
                Looks.Choose(view, item.Id);
            }
        }

        ImGui.Separator();
        Item(Text("menu.next_look", "Next look"), _controller.Keys.NameOf(MapKeys.NextLook), () => Looks.Next(view));
        ImGui.EndMenu();
    }

    private void DrawMenu()
    {
        var map = _controller;
        var (actions, keys) = (map.Actions, map.Keys);
        MenuButton("File", () =>
        {
            Item("New", keys.NameOf(MapKeys.New), _files.New);
            Item(Text("file.new_prefab", "New prefab"), keys.NameOf(MapKeys.NewPrefab), _files.NewPrefab);
            Item("Open...", keys.NameOf(MapKeys.Open), _dialogs.Open);
            if (_workspace.Documents.Count > 1 && ImGui.BeginMenu("Open levels"))
            {
                foreach (var document in _workspace.Documents.ToList())
                {
                    if (ImGui.MenuItem($"{_files.TitleOf(document)}{(document.IsModified ? " *" : "")}##{_workspace.Documents.IndexOf(document)}",
                            "", document == map.Document))
                    {
                        _workspace.Current = document;
                    }
                }

                ImGui.EndMenu();
            }

            if (_files.Previous is { } previous)
            {
                Item(Text("file.back", "Back to {0}", _files.TitleOf(previous)), keys.NameOf(MapKeys.Back), _files.GoBack);
            }

            ImGui.Separator();
            Item("Save", keys.NameOf(MapKeys.Save), _dialogs.Save);
            Item("Save as...", keys.NameOf(MapKeys.SaveAs), _dialogs.SaveAs);
            Item(Text("file.save_as_prefab", "Save as prefab..."), keys.NameOf(MapKeys.SaveAsPrefab), _dialogs.SaveAsPrefab, !map.Document.IsPrefab);
            ImGui.Separator();
            Item("Export...", keys.NameOf(MapKeys.Export), _dialogs.Export, _files.Formats.Count > 0);
        });
        MenuButton("Edit", () =>
        {
            var history = map.Session.History;
            Item(history.Undo.Count > 0 ? $"Undo {MapActions.Words(history.Undo[^1].Label)}" : "Undo", keys.NameOf(MapKeys.Undo), actions.Undo, actions.CanUndo);
            Item(history.Redo.Count > 0 ? $"Redo {MapActions.Words(history.Redo[^1].Label)}" : "Redo", keys.NameOf(MapKeys.Redo), actions.Redo, actions.CanRedo);
            ImGui.Separator();
            Items(Menu.Edit);
            foreach (var kind in Enum.GetValues<ElementKind>())
            {
                if (ImGui.MenuItem(_texts.NameOf(kind), keys.NameOf(MapKeys.KindAction(kind)), map.Edit.IsOn && map.Edit.Kind == kind, map.Edit.IsOn))
                {
                    map.Edit.Choose(kind);
                }
            }

            ImGui.Separator();
            foreach (var follow in map.Follows.All)
            {
                Item(follow.Title, keys.NameOf(follow.Key), follow.Begin, map.Edit.IsOn || (actions.HasSelection && !follow.IsForElements));
            }
        });
        MenuButton("Object", () =>
        {
            Items(Menu.Object);
            ImGui.Separator();
            if (ImGui.BeginMenu("Add entity", !map.Edit.IsOn))
            {
                foreach (var name in _entities.Value)
                {
                    Item(name, "", () => actions.AddEntity(name));
                }

                ImGui.EndMenu();
            }
        });
        MenuButton("View", () =>
        {
            Item("Show selection", keys.NameOf(MapKeys.Frame), actions.Frame);
            ImGui.Separator();
            Item("All views", keys.NameOf(MapKeys.Maximise), () => map.State.Maximised = null, map.State.Maximised != null);
            foreach (var kind in Enum.GetValues<LevelView>())
            {
                if (ImGui.MenuItem(kind == LevelView.Perspective ? "Only 3D" : $"Only {kind.ToString().ToLowerInvariant()}", "", map.State.Maximised == kind))
                {
                    map.State.Maximised = kind;
                }
            }

            ImGui.Separator();
            DrawLooks();
            if (ImGui.BeginMenu("Panels"))
            {
                foreach (var panel in _panels.Panels)
                {
                    var isOpen = _layout.IsOpen(panel.Id);
                    if (ImGui.MenuItem($"{panel.Title}###{panel.Id}", "", isOpen))
                    {
                        Try(() => _ = isOpen ? _layout.Close(panel.Id, Person) : _layout.Open(panel.Id, Person));
                    }
                }

                ImGui.EndMenu();
            }

            Item("Reset layout", "", () => Try(() => _layout.Reset(Person)));
            Item("Save layout as...", "", _dialogs.SaveLayout);
            Item("Undo layout change", "", () => Try(() => _layout.Undo(Person)), _layout.CanUndo);
            if (!_layout.Workspace.IsBuiltIn)
            {
                Item($"Delete the workspace {_layout.Workspace.Title}", "", () => Try(() => _layout.Delete(_layout.Workspace.Id, Person)));
            }
        });

        _approval.DrawButton();

        // Who else works here. Their selections have the colour of the dot in the views.
        var names = NamesOf(map.Document.Sessions);
        var others = map.Document.Sessions.Where(session => session != map.Session).Select(session => names[session]).ToList();
        if (others.Count == 0)
        {
            return;
        }

        var text = others.Count <= 2 ? string.Join(", ", others) : $"{others.Count} others";
        var width = Theme.Width(text, 14);
        ImGui.SameLine(ImGui.GetWindowWidth() - width - 30);
        var at = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(width + 18, 20));
        Theme.Tooltip($"Also working in this level: {string.Join(", ", others)}. What they have selected has the colour of this dot.");
        ImGui.GetWindowDrawList().AddCircleFilled(at + new Vector2(5, 11), 4, Theme.Color(Palette.Other));
        Theme.Text(ImGui.GetWindowDrawList(), at + new Vector2(15, 4), text, Theme.Color(Palette.Muted), 14);
    }

    /// <summary>
    ///     What to call everybody. Agents are known as "name (connection number)", which says nothing to a person, so the
    ///     number is left out; the second one of the same name is "name 2".
    /// </summary>
    internal static IReadOnlyDictionary<LevelSession, string> NamesOf(IEnumerable<LevelSession> sessions)
    {
        var names = new Dictionary<LevelSession, string>();
        var used = new Dictionary<string, int>();
        foreach (var session in sessions)
        {
            var user = session.User;
            var name = user.EndsWith(')') && user.LastIndexOf(" (", StringComparison.Ordinal) is > 0 and var end ? user[..end] : user;
            used[name] = used.GetValueOrDefault(name) + 1;
            names[session] = used[name] == 1 ? name : $"{name} {used[name]}";
        }

        return names;
    }

    private void MenuButton(string name, Action items)
    {
        // Buttons with popups instead of ImGui's menu bar: that one always lies at the edge of a real window.
        var at = ImGui.GetCursorScreenPos();
        var id = $"##menu{name}";
        ImGui.PushStyleColor(ImGuiCol.Button, ImGui.IsPopupOpen(id) ? Theme.Vector(Palette.Hover) : Theme.Vector(Palette.Panel));
        var isPressed = ImGui.Button(name);
        ImGui.PopStyleColor();
        // With one menu open, moving the mouse along opens the next.
        var isMoving = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByPopup) && ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId)
                                                                                      && !ImGui.IsPopupOpen(id);
        if (isPressed || isMoving)
        {
            ImGui.OpenPopup(id);
        }

        ImGui.SetNextWindowPos(at + new Vector2(0, ImGui.GetFrameHeight() + 2));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 8));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(12, 8));
        if (ImGui.BeginPopup(id, ImGuiWindowFlags.NoMove))
        {
            items();
            CloseWithEsc();
            ImGui.EndPopup();
        }

        ImGui.PopStyleVar(2);
        ImGui.SameLine(0, 2);
    }

    // ImGui itself only does this when its keyboard navigation is on, which would also take keys from the views.
    private static void CloseWithEsc()
    {
        if (ImGui.IsKeyPressed(ImGuiKey.Escape, false))
        {
            ImGui.CloseCurrentPopup();
        }
    }

    private void Items(IReadOnlyList<MapMenuEntry> entries)
    {
        foreach (var (item, run) in entries)
        {
            if (item.StartsGroup)
            {
                ImGui.Separator();
            }

            Item(item.Label, item.Keys, run, item.IsEnabled);
        }
    }

    private void Item(string text, string shortcut, Action action, bool isEnabled = true)
    {
        // The window switches the fading of disabled things off, so the color has to show it.
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(isEnabled ? Palette.Text : Palette.Muted));
        var isChosen = ImGui.MenuItem(text, shortcut, false, isEnabled);
        ImGui.PopStyleColor();
        if (isChosen)
        {
            action();
        }
    }

    private void FileShortcuts(IInputManager input)
    {
        foreach (var (action, run) in ((string, Action)[])
                 [
                     (MapKeys.New, _files.New), (MapKeys.Open, _dialogs.Open), (MapKeys.Save, _dialogs.Save),
                     (MapKeys.SaveAs, _dialogs.SaveAs), (MapKeys.Export, _dialogs.Export), (MapKeys.NewPrefab, _files.NewPrefab),
                     (MapKeys.Back, _files.GoBack), (MapKeys.MakePrefab, _dialogs.MakePrefab),
                     (MapKeys.SaveAsPrefab, () =>
                     {
                         if (!_controller.Document.IsPrefab)
                         {
                             _dialogs.SaveAsPrefab();
                         }
                     })
                 ])
        {
            if (_controller.Keys.IsPressed(input, action))
            {
                run();
                return;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Tool bar
    // ---------------------------------------------------------------------------------------------------------

    private void DrawBar()
    {
        var map = _controller;
        var state = map.State;
        foreach (var tool in map.Tools)
        {
            if (Tool(tool.Id, tool.Icon, tool.Title, map.ActiveTool == tool, map.Keys.Describe(tool.Title, MapKeys.ToolAction(tool.Id))))
            {
                map.Choose(tool);
            }
        }

        Gap();
        var edit = map.Edit;
        var title = _texts.Text("edit.button", "Edit");
        if (Tool("edit", Icons.Edit, title, edit.IsOn, map.Keys.Describe(_texts.Text("edit.button.hint", "Edit the corners, edges and faces of the selected block"), MapKeys.EditMode)))
        {
            edit.Toggle();
        }

        foreach (var kind in edit.IsOn ? Enum.GetValues<ElementKind>() : [])
        {
            if (Tool(kind.ToString(), Icons.Of(kind), "", edit.Kind == kind, map.Keys.Describe(_texts.NameOf(kind), MapKeys.KindAction(kind))))
            {
                edit.Choose(kind);
            }
        }

        Gap();
        // What is picked in Edit mode always has the arrows, so there is nothing to choose, only something to do.
        foreach (var follow in edit.IsOn ? map.Follows.All : [])
        {
            if (Tool(follow.Key, follow.Icon, "", false, map.Keys.Describe(follow.Title, follow.Key)))
            {
                follow.Begin();
            }
        }

        foreach (var gizmo in edit.IsOn ? [] : Enum.GetValues<MapGizmo>())
        {
            if (Tool(gizmo.ToString(), Icons.Of(gizmo), "", state.Gizmo == gizmo, $"{gizmo} in the 3D view"))
            {
                state.Gizmo = gizmo;
            }
        }

        Gap();
        if (Tool("undo", Icons.Undo, "", false, map.Keys.Describe("Undo", MapKeys.Undo), map.Actions.CanUndo))
        {
            map.Actions.Undo();
        }

        if (Tool("redo", Icons.Redo, "", false, map.Keys.Describe("Redo", MapKeys.Redo), map.Actions.CanRedo))
        {
            map.Actions.Redo();
        }

        Gap();
        var grid = map.Session.Grid;
        if (Tool("snap", Icons.Magnet, "", grid.Snap, $"{map.Keys.Describe("Snap to the grid", MapKeys.Snap)}. Hold {MapKeys.Command} while dragging to place freely"))
        {
            map.Actions.ToggleSnap();
        }

        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 8));
        ImGui.SetNextItemWidth(96);
        if (ImGui.BeginCombo("##grid", Snapping.Metres(grid.Size)))
        {
            for (var size = 1 / 32f; size <= 16; size *= 2)
            {
                if (ImGui.Selectable(Snapping.Metres(size), size == grid.Size))
                {
                    map.Actions.SetGrid(size);
                }
            }

            CloseWithEsc();
            ImGui.EndCombo();
        }

        ImGui.PopStyleVar();
        Theme.Tooltip($"Grid size ({map.Keys.NameOf(MapKeys.GridSmaller)} and {map.Keys.NameOf(MapKeys.GridLarger)})");
        ImGui.SameLine();
        Gap();
        if (Tool("frame", Icons.Frame, "", false, map.Keys.Describe("Show the selection, or the whole level", MapKeys.Frame)))
        {
            map.Actions.Frame();
        }

        if (Tool("layout", state.Maximised == null ? Icons.Four : Icons.One, "", false, map.Keys.Describe("One view or all of them", MapKeys.Maximise)))
        {
            map.Actions.ToggleMaximised(state.ActiveView);
        }

        DrawPrefab();
        DrawWorkspaces();
    }

    // Only while a prefab is edited: that it is one, because saving it changes all its copies, and the way back.
    private void DrawPrefab()
    {
        var document = _controller.Document;
        if (!document.IsPrefab)
        {
            return;
        }

        Gap();
        if (_files.Previous is { } previous)
        {
            var back = Text("file.back", "Back to {0}", Short(MapFiles.NameOf(previous)));
            if (Tool("back", Icons.Back, back, false, _controller.Keys.Describe(Text("bar.back", "Back to {0}. The prefab stays open", _files.TitleOf(previous)), MapKeys.Back)))
            {
                _files.GoBack();
            }
        }

        var text = Text("bar.prefab", "Prefab: {0}", Short(MapFiles.NameOf(document)));
        var at = ImGui.GetCursorScreenPos();
        var list = ImGui.GetWindowDrawList();
        var size = new Vector2(38 + ImGui.CalcTextSize(text).X, 26);
        ImGui.Dummy(new Vector2(size.X, 34));
        Theme.Tooltip(Text("bar.prefab.hint", "A prefab is edited here. Its copies change in all levels when it is saved. The ring in the views is where a copy is placed."));
        list.AddRectFilled(at + new Vector2(0, 4), at + new Vector2(0, 4) + size, Theme.Color(Palette.Hover), Theme.Rounding);
        Theme.Icon(list, Icons.Copy, at + new Vector2(16, 17), Theme.Color(Palette.Text), 15);
        Theme.Text(list, at + new Vector2(29, 9), text, Theme.Color(Palette.Text), 16);
        ImGui.SameLine();

        static string Short(string name)
        {
            return name.Length > 24 ? name[..22] + "..." : name;
        }
    }

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        return _texts.Text(name, english, values);
    }

    private void DrawWorkspaces()
    {
        const float width = 150;
        var current = _layout.Workspace;
        ImGui.SameLine(ImGui.GetWindowWidth() - width - 8);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 8));
        ImGui.SetNextItemWidth(width);
        if (ImGui.BeginCombo("##workspace", current.Title))
        {
            foreach (var workspace in _layout.Workspaces)
            {
                if (ImGui.Selectable($"{workspace.Title}###{workspace.Id}", workspace.Id == current.Id))
                {
                    Try(() => _layout.Switch(workspace.Id, Person));
                }
            }

            CloseWithEsc();
            ImGui.EndCombo();
        }

        ImGui.PopStyleVar();
        Theme.Tooltip("Workspace: where the panels are. The menu View has more");
    }

    private void Gap()
    {
        var at = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(at + new Vector2(4, 6), at + new Vector2(4, 28), Theme.Color(Palette.Pressed, 0.7f));
        ImGui.Dummy(new Vector2(8, 34));
        ImGui.SameLine();
    }

    private bool Tool(string id, PanelIcon? icon, string title, bool isActive, string tooltip, bool isEnabled = true)
    {
        const float height = 34;
        var width = title.Length == 0 ? 36 : 38 + ImGui.CalcTextSize(title).X + 10;
        var at = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(!isEnabled);
        var isPressed = ImGui.InvisibleButton(id, new Vector2(width, height));
        ImGui.EndDisabled();
        var isHovered = isEnabled && ImGui.IsItemHovered();
        Theme.Tooltip(tooltip);
        var list = ImGui.GetWindowDrawList();
        if (isActive || isHovered)
        {
            list.AddRectFilled(at, at + new Vector2(width, height),
                isActive ? Theme.Color(Palette.Accent, isHovered ? 0.24f : 0.17f) : Theme.Color(Palette.Hover), Theme.Rounding);
        }

        var color = Theme.Color(isActive ? Palette.Accent : Palette.Text, isEnabled ? 1 : 0.3f);
        if (icon is { } known)
        {
            Theme.Icon(list, known, at + new Vector2(18, height / 2), color);
        }
        else
        {
            // A tool of another module has no icon here; the first letter stands for it.
            list.AddCircle(at + new Vector2(18, height / 2), 9, color, 20, 1.4f);
            var letter = title.Length == 0 ? "?" : title[..1];
            Theme.Text(list, at + new Vector2(18 - Theme.Width(letter, 13) / 2, height / 2 - 7), letter, color);
        }

        if (title.Length > 0)
        {
            Theme.Text(list, at + new Vector2(36, 9), title, color, 16);
        }

        ImGui.SameLine(0, 2);
        return isPressed;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Status bar
    // ---------------------------------------------------------------------------------------------------------

    private void DrawStatus()
    {
        var map = _controller;
        var list = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        var right = at.X + ImGui.GetContentRegionAvail().X;
        var step = map.Session.Grid;
        Part(step.Snap ? $"Grid {Snapping.Metres(step.Size)}" : $"Grid {Snapping.Metres(step.Size)}, not snapping", 0);
        if (map.SelectionBounds is { } box && box.Size.LengthSquared() > 0)
        {
            Part($"Selection {Snapping.Metres(box.Size)}", 0);
        }

        if (map.Cursor is { } cursor)
        {
            // The coordinate the view looks along is not known from the mouse.
            var parts = Enumerable.Range(0, 3).Where(axis => axis != (int)map.View.Depth).Select(axis => $"{"xyz"[axis]} {cursor[axis]:0.00}");
            Part(string.Join("  ", parts), 104);
        }

        var message = map.Message;
        var canUndo = message.Text.Length > 0 && message.Text == _undoable?.Text && !map.Transform.IsRunning;
        var limit = message.IsProblem || canUndo ? 10 : 4;
        var isMessage = message.Age < limit && message.Text.Length > 0;
        list.PushClipRect(at - new Vector2(0, 4), new Vector2(right - 12, at.Y + 22), true);
        Theme.Text(list, at, isMessage ? message.Text : map.Hint,
            Theme.Color(!isMessage ? Palette.Muted : message.IsProblem ? Palette.Problem : Palette.Text), 14);
        if (isMessage && canUndo)
        {
            const string undo = "Undo";
            var place = at + new Vector2(Theme.Width(message.Text, 14) + 12, 0);
            ImGui.SetCursorScreenPos(place - new Vector2(4, 4));
            if (ImGui.InvisibleButton("undo change", new Vector2(Theme.Width(undo, 14) + 8, 22)))
            {
                Try(_undoable!.Value.Undo);
            }

            Theme.Text(list, place, undo, Theme.Color(ImGui.IsItemHovered() ? Palette.AccentHover : Palette.Accent), 14);
        }

        list.PopClipRect();
        return;

        void Part(string text, float least)
        {
            var width = Math.Max(Theme.Width(text, 14), least);
            right -= width;
            Theme.Text(list, new Vector2(right, at.Y), text, Theme.Color(Palette.Muted), 14);
            right -= 22;
            list.AddLine(new Vector2(right + 11, at.Y + 1), new Vector2(right + 11, at.Y + 15), Theme.Color(Palette.Border));
        }
    }

    private void ShowTitle(IWindow window)
    {
        var document = _controller.Document;
        var title = $"{_files.TitleOf(document)}{(document.IsModified ? " *" : "")} - Fluint{(_script?.IsEnabled == true ? " (driven by a script)" : "")}";
        if (title != _title)
        {
            window.Title = _title = title;
        }
    }
}
