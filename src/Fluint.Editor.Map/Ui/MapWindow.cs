//
// MapWindow.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Approvals;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Layer.Windowing;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Ui;

/// <summary>The whole map editor on the screen: menu, tool bar, the four views, the panels at both sides and the status bar.</summary>
/// <remarks>
///     It only draws and passes on. What clicks and keys mean is in <see cref="MapController" /> and the tools, which work
///     without a window.
/// </remarks>
public sealed class MapWindow : IDisposable
{
    private const float MenuHeight = 30, BarHeight = 46, StatusHeight = 28, LeftWidth = 236, RightWidth = 288;

    /// <summary>Classes that games know by these names. Every other one can be typed.</summary>
    internal static readonly string[] EntityClasses = ["player_start", "light", "spawn_point", "trigger", "sound"];

    private readonly ApprovalPrompt _approval;
    private readonly MapController _controller;
    private readonly Dialogs _dialogs;
    private readonly MapFiles _files;
    private readonly Inspector _inspector;
    private readonly ObjectList _objects;
    private readonly PaneView _panes;
    private readonly MapRenderer _renderer;
    private readonly IInputScript? _script;
    private readonly Theme _theme;
    private readonly ITheme? _themes;
    private readonly InstancedView<IReadOnlyList<IMapTool>> _tools;
    private readonly LevelWorkspace _workspace;
    private int _themeVersion;
    private string _title = "";
    private string _undoable = "";

    public MapWindow(ModulePacket packet, IGraphicsFactory factory, IGraphicsDevice device, LevelWorkspace workspace,
        ILevelEditor editor, ILevelDocuments documents, ISolidTriangulator triangulator, IMaterialPalette materials, IVirtualFileSystem? project = null, ILevelExport? export = null,
        IInputScript? script = null, IBindingsManager? bindings = null, ITheme? themes = null,
        IApprovalRequests? approvals = null, ILocalizationManager? texts = null, IPrefabs? prefabs = null)
    {
        _themes = themes;
        _theme = new Theme(themes?.Current ?? new ThemeValues());
        _themeVersion = _theme.Palette.Version;
        _workspace = workspace;
        _script = script;
        // A view and not a copy: it follows when a module with a tool is added or replaced.
        _tools = packet.ViewInstances<IReadOnlyList<IMapTool>>(modules => [.. modules.OfType<IMapTool>()]);
        _controller = new MapController(workspace, editor, documents, triangulator, () => _tools.Value, new MapKeys(bindings), prefabs);
        _files = new MapFiles(workspace, documents, project, export, _controller.Say);
        _dialogs = new Dialogs(_controller, _files, _theme);
        _approval = new ApprovalPrompt(_controller, _theme, approvals, texts);
        _objects = new ObjectList(_controller, _theme);
        _inspector = new Inspector(_controller, _theme);
        _renderer = new MapRenderer(factory, materials, _theme.Palette);
        _panes = new PaneView(_controller, _renderer, _theme, device.IsTextureOriginBottomLeft);
        workspace.Map.IsOpen = true;
    }

    private Theme Theme => _theme;

    private Palette Palette => _theme.Palette;

    private bool IsAsking => _dialogs.IsOpen || _approval.IsOpen;

    public void Draw(IWindow window)
    {
        var start = Stopwatch.GetTimestamp();
        FollowTheme();
        DrawFrame(window);

        var state = _workspace.Map;
        state.FrameTime += (Stopwatch.GetElapsedTime(start).TotalMilliseconds - state.FrameTime) * 0.05;
    }

    public void Dispose()
    {
        _approval.Dispose();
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
            _undoable = change.IsUndo ? "" : change.Text;
            _controller.Say(change.Text);
        }
    }

    private void UndoTheme()
    {
        try
        {
            _themes!.Undo("You");
        }
        catch (ThemeException exception)
        {
            _undoable = "";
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
        var area = new Vector2(Math.Max(screen.Size.X - LeftWidth - RightWidth, 100), Math.Max(screen.Size.Y - top - StatusHeight, 100));
        ImGui.SetCursorPos(new Vector2(LeftWidth, top));
        DrawViews(window, area, io);

        // While the selection follows the mouse without a button, a click anywhere means "there". It must not also press what
        // happens to be under it.
        ImGui.PushStyleVar(ImGuiStyleVar.DisabledAlpha, 1);
        ImGui.BeginDisabled(_controller.Transform.IsRunning);
        Panel("menu", Vector2.Zero, new Vector2(screen.Size.X, MenuHeight), new Vector2(8, 4), DrawMenu);
        Panel("bar", new Vector2(0, MenuHeight), new Vector2(screen.Size.X, BarHeight), new Vector2(8, 6), DrawBar);
        Panel("objects", new Vector2(0, top), new Vector2(LeftWidth - 1, area.Y), Theme.Inside(-2, -2), _objects.Draw);
        Panel("inspector", new Vector2(LeftWidth + area.X + 1, top), new Vector2(RightWidth - 1, area.Y), Theme.Inside(2, 0), _inspector.Draw, true);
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
        ShowTitle(window);
    }

    private static void Panel(string id, Vector2 position, Vector2 size, Vector2 padding, Action content, bool canScroll = false)
    {
        ImGui.SetCursorPos(position);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, padding);
        ImGui.BeginChild(id, size, ImGuiChildFlags.AlwaysUseWindowPadding,
            canScroll ? ImGuiWindowFlags.NoNavFocus : ImGuiWindowFlags.NoNavFocus | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.PopStyleVar();
        content();
        ImGui.EndChild();
    }

    // ---------------------------------------------------------------------------------------------------------
    // The views
    // ---------------------------------------------------------------------------------------------------------

    private void DrawViews(IWindow window, Vector2 area, ImGuiIOPtr io)
    {
        var position = ImGui.GetCursorScreenPos();
        // One invisible button over all views: ImGui then knows that a drag that began here is not for its panels.
        ImGui.InvisibleButton("views", area, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle);
        var hasMouse = ImGui.IsItemHovered() || ImGui.IsItemActive();
        if (ImGui.IsItemActivated())
        {
            ImGui.SetKeyboardFocusHere(-1); // Takes the keyboard away from a text field.
        }

        var map = _controller;
        map.Arrange(new Layer.Mathematics.Vector2(position.X, position.Y), new Layer.Mathematics.Vector2(area.X, area.Y));
        map.Update(window.InputManager, io.DeltaTime, hasMouse && !IsAsking, !io.WantTextInput && !IsAsking,
            window.GestureManager?.Snapshot ?? default);
        map.Arrange(new Layer.Mathematics.Vector2(position.X, position.Y), new Layer.Mathematics.Vector2(area.X, area.Y));

        var others = map.Document.Sessions.Where(session => session != map.Session).SelectMany(session => session.Selection.Objects).ToList();
        _renderer.Update(map.Scene, Palette, map.Session.Selection.Objects, others, map.IsDragging ? default : map.Hovered);
        var scale = new Layer.Mathematics.Vector2(Math.Max(io.DisplayFramebufferScale.X, 0.5f), Math.Max(io.DisplayFramebufferScale.Y, 0.5f));
        var list = ImGui.GetWindowDrawList();
        foreach (var (kind, pane) in map.State.Panes.ToList())
        {
            _panes.Draw(list, kind, pane, scale);
        }

        if (map.Layout.Hot is var (x, y) && (x || y) && map.State.Panes.TryGetValue(LevelView.Top, out var corner))
        {
            var center = new Vector2(corner.Position.X + corner.Size.X, corner.Position.Y + corner.Size.Y) + new Vector2(PaneLayout.Gap, PaneLayout.Gap) / 2;
            var color = Theme.Color(Palette.Accent, 0.8f);
            if (x)
            {
                list.AddLine(new Vector2(center.X, position.Y), new Vector2(center.X, position.Y + area.Y), color, 2);
            }

            if (y)
            {
                list.AddLine(new Vector2(position.X, center.Y), new Vector2(position.X + area.X, center.Y), color, 2);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Menu
    // ---------------------------------------------------------------------------------------------------------

    private void DrawMenu()
    {
        var map = _controller;
        var (actions, keys) = (map.Actions, map.Keys);
        Menu("File", () =>
        {
            Item("New", keys.NameOf(MapKeys.New), _files.New);
            Item("Open...", keys.NameOf(MapKeys.Open), _dialogs.Open);
            if (_workspace.Documents.Count > 1 && ImGui.BeginMenu("Open levels"))
            {
                foreach (var document in _workspace.Documents.ToList())
                {
                    if (ImGui.MenuItem($"{MapFiles.NameOf(document)}{(document.IsModified ? " *" : "")}##{_workspace.Documents.IndexOf(document)}",
                            "", document == map.Document))
                    {
                        _workspace.Current = document;
                    }
                }

                ImGui.EndMenu();
            }

            ImGui.Separator();
            Item("Save", keys.NameOf(MapKeys.Save), _dialogs.Save);
            Item("Save as...", keys.NameOf(MapKeys.SaveAs), _dialogs.SaveAs);
            ImGui.Separator();
            Item("Export...", keys.NameOf(MapKeys.Export), _dialogs.Export, _files.Formats.Count > 0);
        });
        Menu("Edit", () =>
        {
            var history = map.Session.History;
            Item(history.Undo.Count > 0 ? $"Undo {MapActions.Words(history.Undo[^1].Label)}" : "Undo", keys.NameOf(MapKeys.Undo), actions.Undo, actions.CanUndo);
            Item(history.Redo.Count > 0 ? $"Redo {MapActions.Words(history.Redo[^1].Label)}" : "Redo", keys.NameOf(MapKeys.Redo), actions.Redo, actions.CanRedo);
            ImGui.Separator();
            Item("Duplicate", keys.NameOf(MapKeys.Duplicate), actions.Duplicate, actions.HasSelection);
            Item("Delete", keys.NameOf(MapKeys.Delete), actions.Delete, actions.HasSelection);
            Item("Select all", keys.NameOf(MapKeys.SelectAll), actions.SelectAll);
        });
        Menu("Object", () =>
        {
            Item("Group", keys.NameOf(MapKeys.Group), actions.Group, actions.HasSelection);
            Item("Ungroup", keys.NameOf(MapKeys.Ungroup), actions.Ungroup, actions.HasSelection);
            Item("Hide", keys.NameOf(MapKeys.Hide), actions.HideSelection, actions.HasSelection);
            Item("Show all", keys.NameOf(MapKeys.ShowAll), actions.ShowAll);
            ImGui.Separator();
            if (ImGui.BeginMenu("Add entity"))
            {
                foreach (var name in EntityClasses)
                {
                    Item(name, "", () => actions.AddEntity(name));
                }

                ImGui.EndMenu();
            }
        });
        Menu("View", () =>
        {
            Item("Show selection", keys.NameOf(MapKeys.Frame), actions.Frame);
            ImGui.Separator();
            Item("Four views", keys.NameOf(MapKeys.Maximise), () => map.State.Maximised = null, map.State.Maximised != null);
            foreach (var kind in Enum.GetValues<LevelView>())
            {
                if (ImGui.MenuItem(kind == LevelView.Perspective ? "Only 3D" : $"Only {kind.ToString().ToLowerInvariant()}", "", map.State.Maximised == kind))
                {
                    map.State.Maximised = kind;
                }
            }

            Item("Even views", "", () => map.State.SplitX = map.State.SplitY = 0.5f);
        });

        _approval.DrawButton();

        // Who else works here. Their selections are violet in the views.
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
        Theme.Tooltip($"Also working in this level: {string.Join(", ", others)}. What they have selected is violet.");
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

    private void Menu(string name, Action items)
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
            ImGui.EndPopup();
        }

        ImGui.PopStyleVar(2);
        ImGui.SameLine(0, 2);
    }

    private static void Item(string text, string shortcut, Action action, bool isEnabled = true)
    {
        if (ImGui.MenuItem(text, shortcut, false, isEnabled))
        {
            action();
        }
    }

    private void FileShortcuts(IInputManager input)
    {
        foreach (var (action, run) in ((string, Action)[])
                 [
                     (MapKeys.New, _files.New), (MapKeys.Open, _dialogs.Open), (MapKeys.Save, _dialogs.Save),
                     (MapKeys.SaveAs, _dialogs.SaveAs), (MapKeys.Export, _dialogs.Export)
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
            if (Tool(tool.Id, Icons.Of(tool.Id), tool.Title, state.Tool == tool.Id, map.Keys.Describe(tool.Title, MapKeys.ToolAction(tool.Id))))
            {
                state.Tool = tool.Id;
            }
        }

        Gap();
        foreach (var gizmo in Enum.GetValues<MapGizmo>())
        {
            if (Tool(gizmo.ToString(), Icons.Of(gizmo), "", state.Gizmo == gizmo, $"{gizmo} in the 3D view"))
            {
                state.Gizmo = gizmo;
            }
        }

        Gap();
        if (Tool("undo", Icon.Undo, "", false, map.Keys.Describe("Undo", MapKeys.Undo), map.Actions.CanUndo))
        {
            map.Actions.Undo();
        }

        if (Tool("redo", Icon.Redo, "", false, map.Keys.Describe("Redo", MapKeys.Redo), map.Actions.CanRedo))
        {
            map.Actions.Redo();
        }

        Gap();
        var grid = map.Session.Grid;
        if (Tool("snap", Icon.Magnet, "", grid.Snap, $"{map.Keys.Describe("Snap to the grid", MapKeys.Snap)}. Hold {MapKeys.Command} while dragging to place freely"))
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

            ImGui.EndCombo();
        }

        ImGui.PopStyleVar();
        Theme.Tooltip($"Grid size ({map.Keys.NameOf(MapKeys.GridSmaller)} and {map.Keys.NameOf(MapKeys.GridLarger)})");
        ImGui.SameLine();
        Gap();
        if (Tool("frame", Icon.Frame, "", false, map.Keys.Describe("Show the selection, or the whole level", MapKeys.Frame)))
        {
            map.Actions.Frame();
        }

        if (Tool("layout", state.Maximised == null ? Icon.Four : Icon.One, "", false, map.Keys.Describe("One view or all four", MapKeys.Maximise)))
        {
            map.Actions.ToggleMaximised(state.ActiveView);
        }
    }

    private void Gap()
    {
        var at = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(at + new Vector2(4, 6), at + new Vector2(4, 28), Theme.Color(Palette.Pressed, 0.7f));
        ImGui.Dummy(new Vector2(8, 34));
        ImGui.SameLine();
    }

    private bool Tool(string id, Icon? icon, string title, bool isActive, string tooltip, bool isEnabled = true)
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
                isActive ? Theme.Color(Palette.Accent, isHovered ? 0.24f : 0.17f) : Theme.Color(Palette.Hover), 5);
        }

        var color = Theme.Color(isActive ? Palette.Accent : Palette.Text, isEnabled ? 1 : 0.3f);
        if (icon is { } known)
        {
            Icons.Draw(list, known, at + new Vector2(18, height / 2), color);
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
            Part($"Selection {Fields.Format(box.Size.X)} × {Fields.Format(box.Size.Y)} × {Fields.Format(box.Size.Z)} m", 0);
        }

        if (map.Cursor is { } cursor)
        {
            // The coordinate the view looks along is not known from the mouse.
            var parts = Enumerable.Range(0, 3).Where(axis => axis != (int)map.View.Depth).Select(axis => $"{"xyz"[axis]} {cursor[axis]:0.00}");
            Part(string.Join("  ", parts), 104);
        }

        var message = map.Message;
        var canUndo = message.Text.Length > 0 && message.Text == _undoable && !map.Transform.IsRunning;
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
            if (ImGui.InvisibleButton("undo theme", new Vector2(Theme.Width(undo, 14) + 8, 22)))
            {
                UndoTheme();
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
        var title = $"{MapFiles.NameOf(document)}{(document.IsModified ? " *" : "")} - Fluint{(_script?.IsEnabled == true ? " (driven by a script)" : "")}";
        if (title != _title)
        {
            window.Title = _title = title;
        }
    }
}
