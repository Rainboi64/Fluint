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
using Fluint.Editor.Map.Start;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Approvals;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Keeping;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Localization;
using Fluint.Layer.Scripts;
using Fluint.Layer.Storage;
using Fluint.Layer.Threading;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Layer.Windowing;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Ui;

/// <summary>The whole map editor on the screen: one thin line at the top, dialogs, and the space for the panels.</summary>
/// <remarks>
///     It only draws and passes on. What clicks and keys mean is in <see cref="MapController" /> and the tools, which work
///     without a window. There are no buttons for tools: those have keys, and are in the menu and in the Commander. What there is to
///     say appears at the bottom and goes again, see <see cref="LinePanel" />.
/// </remarks>
public sealed class MapWindow : IDisposable
{
    internal const float LineHeight = 30;
    private const float TextSize = 14;
    private const int LongestName = 32;

    private const string StoredIn = "editor.map", WalkerKey = "walker";

    // What a person is called in messages about the theme and the layout.
    internal const string Person = "You";

    private readonly ApprovalPrompt _approval;
    private readonly MapController _controller;
    private readonly Dialogs _dialogs;
    private readonly InstancedView<IReadOnlyList<string>> _entities;
    private readonly MapFiles _files;
    private readonly IGraphicsFactory _graphics;
    private readonly IPanelLayout _layout;
    private readonly IMaterials? _library;
    private readonly MainMenu _menus;
    private readonly IPanelOverlays? _overlays;
    private readonly IKeyMap? _keyMap;
    private readonly PanelKeys _panelKeys;
    private readonly IPanelHost _panels;
    private readonly MapRenderer _renderer;
    private readonly IInputScript? _script;
    private readonly ILocalizationManager? _texts;
    private readonly Theme _theme;
    private readonly ITheme? _themes;
    private readonly InstancedView<IReadOnlyList<IMapTool>> _tools;
    private readonly IApplicationStorage? _storage;
    private readonly LevelWorkspace _workspace;
    private readonly OpenViews _views;
    private readonly IWheel? _wheel;
    private readonly Func<bool, IReadOnlyList<PanelAction>> _windowActions;
    private IReadOnlyList<PanelAction>? _actionsInFrame;
    private readonly VisitInput _fingers;
    private bool _hadPopup, _wasOnStage;
    private string? _under;
    private LayoutChange? _layoutChange;
    private MaterialChange? _materialChange;
    private MapNote? _note;
    private string? _keptProblem;
    private MapWalker _walker = new();
    private int _themeVersion;
    private string _title = "";
    private (string Text, Action Undo)? _undoable;

    public MapWindow(ModulePacket packet, IGraphicsFactory factory, LevelWorkspace workspace,
        ILevelEditor editor, ILevelDocuments documents, ISolidTriangulator triangulator, IMaterialPalette materials,
        IPanelLayout layout, IPanelHost panels, IBackground background, IVirtualFileSystem? project = null, ILevelExport? export = null,
        IInputScript? script = null, IBindingsManager? bindings = null, ITheme? themes = null,
        IApprovalRequests? approvals = null, ILocalizationManager? texts = null, IPrefabs? prefabs = null,
        IMaterials? library = null, IMaterialImages? images = null, IPanelOverlays? overlays = null, ILevelLights? lights = null, IMaterialScripts? scripts = null, IWheel? wheel = null,
        IApplicationStorage? storage = null, ISolidRounder? rounder = null, IRoundEdges? rounds = null, IOutsideFiles? outside = null, IProjectShelf? shelf = null, IImageReader? reader = null, IWindowCapture? capture = null,
        ILevelViewRenderer? renderer = null, IFolderDialog? folders = null, IKeyMap? keyMap = null, IKeptWork? kept = null)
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
        _controller = new MapController(workspace, editor, documents, triangulator, () => _tools.Value, new MapKeys(bindings), prefabs, texts, library, images, scripts, rounder, background);
        var operations = packet.ViewInstances<IReadOnlyList<OperationInfo>>(_ => editor.GetOperations());
        _controller.KnownOperations = () => operations.Value;
        var forms = packet.ViewInstances<IReadOnlyList<EntityForm>>(modules => [.. modules.OfType<IEntityCatalog>().SelectMany(catalog => catalog.Forms)]);
        _controller.FormOf = name => forms.Value.FirstOrDefault(form => form.ClassName == name);
        _controller.Others.Theme = _theme.Values;
        _files = new MapFiles(workspace, documents, project, export, background, _controller.Say, texts, outside, shelf);
        (_layout, _panels, _layoutChange) = (layout, panels, layout.LastChange);
        (_library, _materialChange) = (library, library?.LastChange);
        _dialogs = new Dialogs(_controller, _files, layout, _theme, texts);
        var overlaid = packet.ViewInstances<IReadOnlyList<IMapOverlay>>(modules => [.. modules.OfType<IMapOverlay>()]);
        _controller.Overlays = () => overlaid.Value;
        var sources = packet.ViewInstances<IReadOnlyList<ICatchSource>>(modules => [.. modules.OfType<ICatchSource>()]);
        _controller.CatchSources = () => sources.Value;
        _controller.Rounds = () => rounds;
        (_controller.OpenFile, _controller.Fill) = (_files.Open, Fill);
        _views = new OpenViews(_controller, layout);
        _controller.Remembered = _views.CameraOf;
        Menu = new MapMenu(_controller, texts, _dialogs.MakePrefab);
        (_overlays, _wheel, _keyMap) = (overlays, wheel, keyMap);
        _controller.ShowKeys = keyMap == null ? null : keyMap.Toggle;
        _panels.WheelKeys = _controller.Keys;
        var slices = packet.ViewInstances<IReadOnlyList<IMapSlices>>(modules => [.. modules.OfType<IMapSlices>()]);
        _controller.Slices = () => slices.Value;
        _panelKeys = new PanelKeys(_controller.Keys, layout, panels, Quietly);
        _menus = new MainMenu(_controller, _files, _dialogs, layout, panels, overlays, Menu, _panelKeys, workspace, () => _entities.Value, Try, texts);
        _panels.WindowActions = _windowActions = new ActionList(_controller, _menus, () => Start, texts).Now;
        var placers = packet.ViewInstances<IReadOnlyList<IFilePlacer>>(modules => [.. modules.OfType<IFilePlacer>()]);
        Placing = new FilePlacing(_controller, () => placers.Value, texts);
        _approval = new ApprovalPrompt(_controller, _theme, approvals, texts);
        var looks = packet.ViewInstances<IReadOnlyList<ViewLookEntry>>(ViewLooks.Among);
        _controller.Looks = Looks = new LookChoice(_controller, () => looks.Value, Keep, texts);
        _controller.Switch = new ViewSwitch(_controller, Keep, texts) { Reset = () => Try(() => layout.ResetViews(Person)), IsAlone = () => layout.Alone != null };
        _controller.Corner = new ViewCorner(_controller, Looks, _controller.Switch);
        _controller.Section = new SectionChoice(_controller, Keep, texts);
        _renderer = new MapRenderer(factory, materials, _theme.Palette, images, library, lights, scripts)
        {
            Looks = () => looks.Value, Failed = Looks.Report,
            ScriptFailed = (script, exception) => _controller.Say(texts.Text("look.script_failed", "The graphics card cannot draw {0}, so it stays as it was. {1}", script, exception.Message.Split('\n')[0]), true)
        };
        _fingers = new VisitInput(_controller);
        _storage = storage;
        Start = StartScreen.For(packet, workspace, new KeptOffers(kept, _files, Tell, texts), new SmallPictures(factory, background, reader), _files, _controller, texts, outside, shelf,
            storage == null ? null : new RecentLevels(workspace, storage.State, capture, renderer, background), documents, editor, folders, _dialogs.Open);
        _dialogs.OtherFolder = Start.Door is FolderDoor { HasFolders: true } door ? door.ChooseFolder : null;
        RecallWalker();
        workspace.Map.IsOpen = true;
        _note = workspace.Map.Note;
        return;

        void Keep(string id, MapViewInfo view)
        {
            layout.Change(MapViews.PanelOf(id), MapViews.StateOf(view), Person);
        }
    }

    internal MapController Controller => _controller;

    internal MapFiles Files => _files;

    /// <summary>What to work on, before anything is open.</summary>
    internal StartScreen Start
    {
        get;
    }

    internal MapRenderer Renderer => _renderer;

    internal IGraphicsFactory Graphics => _graphics;

    /// <summary>Everything in the menu.</summary>
    internal MainMenu Menus => _menus;

    /// <summary>What can be done now, in the view that was used last. The search has everything from here.</summary>
    internal IReadOnlyList<PanelAction> ActionsNow => _panels.ActionsOf(MapViews.PanelOf(_controller.State.ActiveView));

    /// <summary>The same for several who ask in one frame, with nothing done in between: every letter in the search asks more than once.</summary>
    internal IReadOnlyList<PanelAction> ActionsInFrame => _actionsInFrame ??= ActionsNow;

    /// <summary>Whether the person can take back what the last message is about.</summary>
    internal bool CanTakeBack => _controller.Message.Text.Length > 0 && _controller.Message.Text == _undoable?.Text && !_controller.Transform.IsRunning;

    internal void TakeBack()
    {
        if (CanTakeBack)
        {
            Try(_undoable!.Value.Undo);
        }
    }

    /// <summary>What happens to a file that is dragged into a view.</summary>
    internal FilePlacing Placing
    {
        get;
    }

    /// <summary>What the project is called: the name of its folder.</summary>
    internal string ProjectName => Path.GetFileName(Path.TrimEndingDirectorySeparator(_files.Folder)) is { Length: > 0 } name ? name : _files.Folder;

    /// <summary>How every view draws the level.</summary>
    /// <summary>What a view is called that looks in a direction.</summary>
    internal string TitleOf(LevelView direction)
    {
        return _texts.NameOf(direction);
    }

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
        _actionsInFrame = null;
        FollowTheme();
        FollowLayout();
        FollowNote();
        FollowMaterials();
        FollowWalker();
        FollowKept();
        Looks.Follow();
        (_controller.ReadClipboard, _controller.WriteClipboard) = (() => window.Clipboard, text => window.Clipboard = text);
        DrawFrame(window);

        var state = _workspace.Map;
        state.FrameTime += (Stopwatch.GetElapsedTime(start).TotalMilliseconds - state.FrameTime) * 0.05;
    }

    public void Dispose()
    {
        Start.Dispose();
        if (_panels.WheelKeys == _controller.Keys)
        {
            _panels.WheelKeys = null;
        }

        if (_panels.WindowActions == _windowActions)
        {
            _panels.WindowActions = null;
        }

        _approval.Dispose();
        _files.Dispose();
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
        _controller.Others.Theme = values;
        if (_themes.LastChange is { } change)
        {
            Tell(change.Text, change.IsUndo ? null : () => _themes.Undo(Person));
        }
    }

    // The same for the layout, which has an undo of its own.
    private void FollowLayout()
    {
        // An example turns a view and turns it back. There is nothing to tell and nothing to take back.
        var isOnStage = _controller.State.Stage != null;
        if (isOnStage || _wasOnStage)
        {
            (_layoutChange, _wasOnStage) = (_layout.LastChange, isOnStage);
            return;
        }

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

    // How large somebody is on foot is the same in every level and after a restart.
    private void RecallWalker()
    {
        try
        {
            var state = _workspace.Map;
            if (state.Walker == new MapWalker() && _storage?.State.TryGet<MapWalker>(StoredIn, WalkerKey, out var stored) == true && stored != null)
            {
                state.Walker = stored;
            }
        }
        catch (Exception)
        {
            // What cannot be read is as usual.
        }

        _walker = _workspace.Map.Walker;
    }

    private void FollowWalker()
    {
        if (_workspace.Map.Walker is var walker && walker != _walker)
        {
            _walker = walker;
            Try(() => _storage?.State.Set(StoredIn, WalkerKey, walker));
        }
    }

    // Said once, and again when it is something else.
    private void FollowKept()
    {
        if (Start.Kept.Problem is var problem && problem != _keptProblem)
        {
            _keptProblem = problem;
            if (problem != null)
            {
                _controller.Say(problem, true);
            }
        }
    }

    // What is under the mouse, whatever it is. From a button or a menu, where nothing is, the view that was used last.
    private void Fill()
    {
        Try(() => _layout.ShowAlone(_layout.Alone != null ? null : _under ?? MapViews.PanelOf(_controller.State.ActiveView)));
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

    // What the person does to the panels with a key is on the screen, so nobody has to say it.
    private void Quietly(Action action)
    {
        Try(action);
        _layoutChange = _layout.LastChange;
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
        Start.Follow(!IsAsking && !_hadPopup && _controller.State.Stage == null, screen.Size); // An example is no picture of the level.
        FollowKeys(window.InputManager, io);
        if (!io.WantTextInput && !IsAsking && !_controller.IsDragging && !_controller.IsWaiting)
        {
            FileShortcuts(window.InputManager);
        }

        const float top = LineHeight + 1;
        var area = new Vector2(screen.Size.X, Math.Max(screen.Size.Y - top, 100));
        DrawPanels(window, screen.Pos + new Vector2(0, top), area, io);

        // While the selection follows the mouse without a button, a click anywhere means "there". It must not also press what
        // happens to be under it.
        ImGui.PushStyleVar(ImGuiStyleVar.DisabledAlpha, 1);
        ImGui.BeginDisabled(_controller.Transform.IsRunning);
        Panel("line", Vector2.Zero, new Vector2(screen.Size.X, LineHeight), new Vector2(8, 4), DrawLine);
        ImGui.EndDisabled();
        ImGui.PopStyleVar();

        _overlays?.Draw(new Layer.Mathematics.Vector2(screen.Pos.X, screen.Pos.Y), new Layer.Mathematics.Vector2(screen.Size.X, screen.Size.Y), IsAsking,
            !_approval.IsWaiting, _views.Space());
        DrawWheel(window.InputManager, io);
        DrawKeyMap(window.InputManager, io);
        _overlays?.DrawGlass(new Layer.Mathematics.Vector2(screen.Pos.X, screen.Pos.Y), new Layer.Mathematics.Vector2(screen.Size.X, screen.Size.Y));

        _files.FollowExports();
        if (!IsAsking)
        {
            _files.FollowOutside();
        }

        // Closing the window with unsaved changes first asks here.
        window.AsksBeforeClosing = _files.HasUnsaved;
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

    // Also from inside a text field, which is where a person often is. Not while a button is down: the tool that is being used has it.
    private void FollowKeys(IInputManager input, ImGuiIOPtr io)
    {
        var isHeld = input.IsMouseButtonHeld(MouseButton.Left) || input.IsMouseButtonHeld(MouseButton.Right) || input.IsMouseButtonHeld(MouseButton.Middle);
        var isFree = !IsAsking && !isHeld && _wheel is not { IsOpen: true };
        // Looking at the keys never gives up what somebody is in the middle of. All other keys do what they always do.
        var isLookedAt = _keyMap is { IsOpen: true } && _overlays is not { HasBox: true } && _wheel is not { IsOpen: true } && input.IsKeyJustPressed(Key.Escape);
        if (isLookedAt)
        {
            _keyMap!.Close();
        }

        if (Start.IsOpen && !isLookedAt && isFree && !_hadPopup && !io.WantTextInput)
        {
            Start.Update(input);
        }

        _panelKeys.Update(input, io.DeltaTime, isFree && !Start.IsOpen, io.WantTextInput);
        // On the wheel too, which then goes away.
        if ((isFree || _wheel is { IsOpen: true }) && _controller.Keys.IsPressed(input, MapKeys.Commander))
        {
            _overlays?.Toggle(IPanelOverlays.Commander);
        }

        // Also on the frame on which it closes, so that the click or the key that closed it does nothing else.
        _controller.IsWaiting = _overlays is { HasKeyboard: true } || _wheel is { IsOpen: true } || isLookedAt;
    }

    // Last, when the editor knows where the mouse is and everything below is drawn. Whoever has the keyboard has the wheel, like all other keys.
    private void DrawWheel(IInputManager input, ImGuiIOPtr io)
    {
        var isOpen = _wheel is { IsOpen: true };
        var isFree = IsFree(input, io);
        var screen = ImGui.GetMainViewport();
        _wheel?.Draw(new WheelFrame(new Layer.Mathematics.Vector2(screen.Pos.X, screen.Pos.Y), new Layer.Mathematics.Vector2(screen.Size.X, screen.Size.Y), input.MouseLocation)
        {
            Panel = _panels.Keyboard ?? _under,
            Uncovered = _overlays?.Lines,
            IsPressed = (isFree || isOpen) && _controller.Keys.IsPressed(input, MapKeys.Wheel, isOpen),
            IsHeld = _controller.Keys.IsHeld(input, MapKeys.Wheel),
            Letters = isFree || isOpen ? LettersIn(input) : [],
            IsClicked = input.IsMouseButtonJustReleased(MouseButton.Left),
            IsGivenUp = IsAsking || _overlays is { HasKeyboard: true } || input.IsMouseButtonJustPressed(MouseButton.Right) || _controller.Keys.IsPressed(input, MapKeys.Cancel, true),
            Refuse = reason => _controller.Say(reason, true)
        });
        if (isOpen && _wheel is not { IsOpen: true })
        {
            _controller.Keys.KeepLetters();
        }
    }

    // Whether a key can open something over the window.
    private bool IsFree(IInputManager input, ImGuiIOPtr io, bool isOnStart = false)
    {
        var isHeld = input.IsMouseButtonHeld(MouseButton.Left) || input.IsMouseButtonHeld(MouseButton.Right) || input.IsMouseButtonHeld(MouseButton.Middle);
        return !isHeld && !io.WantTextInput && !(isOnStart ? _overlays is { HasBox: true } : _controller.IsWaiting) && _panels.Dragged == null && !ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup);
    }

    // After the wheel, so that a slice of it can open this.
    private void DrawKeyMap(IInputManager input, ImGuiIOPtr io)
    {
        if (_keyMap == null)
        {
            return;
        }

        var isOpen = _keyMap.IsOpen;
        var isPressed = _controller.Keys.IsPressed(input, MapKeys.KeyMap, isOpen) && (isOpen || IsFree(input, io, Start.IsOpen));
        var screen = ImGui.GetMainViewport();
        _keyMap.Draw(new KeyMapFrame(new Layer.Mathematics.Vector2(screen.Pos.X, screen.Pos.Y), new Layer.Mathematics.Vector2(screen.Size.X, screen.Size.Y),
            Start.IsOpen ? StartPanel.PanelId : _panels.Keyboard ?? MapViews.PanelOf(_controller.State.ActiveView))
        {
            IsPressed = isPressed,
            IsHeld = _controller.Keys.IsHeld(input, MapKeys.KeyMap),
            Modifiers = (input.IsCommandHeld() ? KeyModifiers.Command : 0) | (input.IsAltHeld() ? KeyModifiers.Alt : 0) | (input.IsShiftHeld() ? KeyModifiers.Shift : 0),
            IsOtherPressed = isOpen && Array.Exists(AllKeys, input.IsKeyJustPressed),
            IsGivenUp = (isOpen || isPressed) && (IsAsking || _overlays is { HasBox: true }),
            Uncovered = _overlays?.Lines
        });
    }

    // Those that are pressed, and not held for others.
    private static readonly Key[] AllKeys = [.. Enum.GetValues<Key>().Distinct().Where(key => key != Key.Unknown && KeyMapContent.ModifierOf(key) == KeyModifiers.None)];

    // Whether a hand is on the pointer, the touchpad or the keys.
    private static bool IsUsed(IWindow window, ImGuiIOPtr io)
    {
        return io.MouseDelta != default || io.MouseWheel != 0 || io.MouseWheelH != 0 || ImGui.IsAnyMouseDown() || window.GestureManager?.Snapshot.IsEmpty == false
               || AllKeys.Any(window.InputManager.IsKeyHeld);
    }

    // With Cmd, Ctrl or Alt a key means something else.
    private static IReadOnlyList<Key> LettersIn(IInputManager input)
    {
        if (input.IsCommandHeld() || input.IsAltHeld())
        {
            return [];
        }

        List<Key>? letters = null;
        for (var key = Key.A; key <= Key.Z; key++)
        {
            Add(key);
        }

        for (var key = Key.D0; key <= Key.D9; key++)
        {
            Add(key);
        }

        Add(Key.Slash);
        return letters ?? (IReadOnlyList<Key>)[];

        void Add(Key key)
        {
            if (input.IsKeyJustPressed(key))
            {
                (letters ??= []).Add(key);
            }
        }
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
        _views.Update();
        // The menu is closed by the same Esc that would leave a tool, and by now it is closed already.
        var hasPopup = _hadPopup || ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup);
        // ImGui goes to the first field of a panel with Tab, also when nobody is typing. In a view that key is for Edit mode.
        ImGui.PushItemFlag(ImGuiItemFlags.NoTabStop, !io.WantTextInput);
        _layout.Draw(new PanelFrame(new Layer.Mathematics.Vector2(position.X, position.Y), new Layer.Mathematics.Vector2(area.X, area.Y))
        {
            IsHeld = IsAsking || map.IsDragging,
            Fingers = window.GestureManager?.Snapshot ?? default,
            Update = Update
        });
        Placing.Update();
        ImGui.PopItemFlag();
        return;

        bool Update(string? panel)
        {
            _under = panel;
            // Esc puts back what is dragged from a panel, and nothing else.
            var isPutBack = _panels.Dragged != null && ImGui.IsKeyPressed(ImGuiKey.Escape, false);
            map.Update(HandsOf(window), io.DeltaTime, IsAsking ? null : MapViews.ViewIn(panel), !io.WantTextInput && !IsAsking && !hasPopup && !isPutBack && _panels.Keyboard == null,
                window.GestureManager?.Snapshot ?? default);

            // Every view says where it is when it is drawn. One that is closed or behind another tab does not.
            HasSeveralViews = map.State.Panes.Count > 1;
            map.State.Panes.Clear();
            var others = map.Others.All.Where(_ => !map.State.Others.AreHidden).SelectMany(other => other.Selected).ToList();
            if (IsUsed(window, io))
            {
                _renderer.Attend();
            }

            _renderer.Update(map.Scene, Palette, map.Session.Selection.Objects, others, map.IsDragging ? default : map.Hovered,
                map.Edit.Block is { } block ? (block, map.Session.Selection, map.IsDragging ? [] : map.HoveredElements) : null, map.Session.Inside);
            _renderer.Show(map.Drafts.Ghosts, map.Drafts.Version);
            return map.IsDragging;
        }
    }

    // A finger looks. For editing it is too thick, and it has no second button.
    private IInputManager HandsOf(IWindow window)
    {
        var hands = window.InputManager;
        _fingers.Follow(hands, hands.IsTouch, window.GestureManager?.Snapshot.IsTouchpadScroll == true);
        return hands.IsTouch ? _fingers : hands;
    }

    // ---------------------------------------------------------------------------------------------------------
    // The line at the top
    // ---------------------------------------------------------------------------------------------------------

    // The menu, what is edited, and what is in use. At the right what is selected and who else is here.
    private void DrawLine()
    {
        var at = ImGui.GetCursorScreenPos();
        var right = at.X + ImGui.GetContentRegionAvail().X;
        DrawMenu();
        DrawKeysButton();
        if (Start.IsOpen)
        {
            _approval.DrawButton(); // It has to be seen also there.
            return;
        }

        DrawName();
        DrawTool();
        _approval.DrawButton();
        ImGui.SameLine(0, 0);
        var left = ImGui.GetCursorScreenPos().X + 24;
        right = DrawOthers(right);
        DrawPath(left, right, at.Y);
    }

    // All menus behind one quiet button.
    private void DrawMenu()
    {
        const string popup = "##menu";
        const float width = 28;
        var at = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton("menu", new Vector2(width, 22)))
        {
            ImGui.OpenPopup(popup);
        }

        var isHot = ImGui.IsItemHovered() || ImGui.IsPopupOpen(popup);
        var keys = _overlays?.Has(IPanelOverlays.Commander) == true ? _controller.Keys.NameOf(MapKeys.Commander) : "";
        Theme.Tooltip(keys.Length > 0 ? Text("line.menu.keys", "Menu. {0} finds everything in it", keys) : Text("line.menu", "Menu"));
        var list = ImGui.GetWindowDrawList();
        if (isHot)
        {
            list.AddRectFilled(at, at + new Vector2(width, 22), Theme.Color(Palette.Hover), Theme.Rounding);
        }

        Theme.Icon(list, Icons.Menu, at + new Vector2(width / 2, 11), Theme.Color(isHot ? Palette.Text : Palette.Muted), 16);
        ImGui.SetNextWindowPos(at + new Vector2(0, 26));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 8));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(12, 8));
        if (ImGui.BeginPopup(popup, ImGuiWindowFlags.NoMove))
        {
            foreach (var (title, entries) in _menus.All)
            {
                if (ImGui.BeginMenu(title))
                {
                    Items(entries());
                    ImGui.EndMenu();
                }
            }

            CloseWithEsc();
            ImGui.EndPopup();
        }

        ImGui.PopStyleVar(2);
        ImGui.SameLine(0, 8);
    }

    // As quiet as the menu, for somebody who does not know the key yet.
    private void DrawKeysButton()
    {
        if (_keyMap == null)
        {
            return;
        }

        ImGui.SameLine(0, 0);
        const float width = 28;
        var at = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton("keys", new Vector2(width, 22)))
        {
            _keyMap.Toggle();
        }

        var isHot = ImGui.IsItemHovered() || _keyMap.IsOpen;
        if (ImGui.IsItemHovered())
        {
            Theme.Tooltip(_controller.Keys.Describe(Text("line.keys", "What every key does now"), MapKeys.KeyMap));
        }

        var list = ImGui.GetWindowDrawList();
        if (isHot)
        {
            list.AddRectFilled(at, at + new Vector2(width, 22), Theme.Color(Palette.Hover), Theme.Rounding);
        }

        Theme.Icon(list, Icons.Keys, at + new Vector2(width / 2, 11), Theme.Color(isHot ? Palette.Text : Palette.Muted), 16);
        ImGui.SameLine(0, 0);
        ImGui.Dummy(new Vector2(6, 22));
        ImGui.SameLine(0, 0);
    }

    // The level, or a prefab with the way back to the level it was opened from.
    private void DrawName()
    {
        var document = _controller.Document;
        if (_controller.State.Stage != null)
        {
            Word("example", _workspace.Start.IsOpen ? Text("line.example.start", "An example") : Text("line.example", "An example. {0} is as you left it", Short(MapFiles.NameOf(_workspace.Current!))), Palette.Muted);
            return;
        }

        if (document.IsPrefab && _files.Previous is { } previous)
        {
            if (Word("back", Short(MapFiles.NameOf(previous)), Palette.Muted,
                    _controller.Keys.Describe(Text("bar.back", "Back to {0}. The prefab stays open", _files.TitleOf(previous)), MapKeys.Back)))
            {
                _files.GoBack();
                return; // The rest is about what was open until now.
            }

            Word("back arrow", ">", Palette.Muted);
        }

        Word("name", Short(MapFiles.NameOf(document)), Palette.Text);
        if (document.IsModified)
        {
            var at = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(10, 22));
            Theme.Tooltip(_controller.Keys.Describe(Text("line.unsaved", "Not saved yet"), MapKeys.Save));
            ImGui.GetWindowDrawList().AddCircleFilled(at + new Vector2(3, 11.5f), 3, Theme.Color(Palette.Muted));
            ImGui.SameLine(0, 0);
        }

        if (document.IsPrefab)
        {
            Word("prefab", Text("line.prefab", "Prefab"), Palette.Muted, Text("bar.prefab.hint",
                "A prefab is edited here. Its copies change in all levels when it is saved. The ring in the views is where a copy is placed."));
        }
    }

    // Nobody has to be told that nothing special is going on.
    private void DrawTool()
    {
        var map = _controller;
        var edit = map.Edit;
        if (edit.IsOn)
        {
            if (Word("edit", Text("line.edit", "Edit {0}", _texts.NameOf(edit.Kind).ToLowerInvariant()), Palette.Accent, Text("line.leave", "Click to leave it ({0})", map.Keys.NameOf(MapKeys.EditMode)), 14))
            {
                edit.Toggle();
            }
        }
        else if (map.ActiveTool is { } tool && map.Tools is [var usual, ..] && tool != usual)
        {
            if (Word("tool", tool.Title, Palette.Accent, Text("line.leave", "Click to leave it ({0})", map.Keys.NameOf(MapKeys.Cancel)), 14))
            {
                map.Choose(usual);
            }
        }
    }

    // What is selected and the groups around it. A click on one of them selects it.
    private void DrawPath(float left, float right, float top)
    {
        var map = _controller;
        var selected = map.Session.Selection.Objects;
        if (selected.Count() > 1)
        {
            Last(Text("line.selected", "{0} objects", selected.Count()));
            return;
        }

        var path = map.Inside.PathOf(selected.FirstOrDefault());
        for (var i = path.Count - 1; i >= 0; i--)
        {
            var step = path[i];
            var name = Short(step.Name);
            var width = Theme.Width(name, TextSize);
            if (right - width < left)
            {
                return; // The outermost groups go first when there is no space.
            }

            right -= width;
            ImGui.SetCursorScreenPos(new Vector2(right - 3, top));
            ImGui.BeginDisabled(map.Edit.IsOn);
            if (ImGui.InvisibleButton($"path {step.Id}", new Vector2(width + 6, 22)))
            {
                map.Session.Selection = LevelSelection.Of(step.Id);
            }

            ImGui.EndDisabled();
            var isLast = i == path.Count - 1;
            Theme.Text(ImGui.GetWindowDrawList(), new Vector2(right, top + 4), name, Theme.Color(isLast || ImGui.IsItemHovered() ? Palette.Text : Palette.Muted), TextSize);
            if (i > 0)
            {
                Last(" > ");
            }
        }

        return;

        void Last(string text)
        {
            right -= Theme.Width(text, TextSize);
            Theme.Text(ImGui.GetWindowDrawList(), new Vector2(right, top + 4), text, Theme.Color(Palette.Muted), TextSize);
        }
    }

    // A word in the line, which can be one to click on.
    private bool Word(string id, string text, uint color, string? hint = null, float before = 0)
    {
        ImGui.SameLine(0, before);
        var at = ImGui.GetCursorScreenPos();
        var width = Theme.Width(text, TextSize);
        var isPressed = ImGui.InvisibleButton(id, new Vector2(width + 6, 22));
        if (hint != null)
        {
            Theme.Tooltip(hint);
        }

        var isHot = hint != null && ImGui.IsItemHovered();
        Theme.Text(ImGui.GetWindowDrawList(), at + new Vector2(0, 4), text, Theme.Color(!isHot ? color : color == Palette.Accent ? Palette.AccentHover : Palette.Text), TextSize);
        ImGui.SameLine(0, 0);
        return isPressed;
    }

    private static string Short(string name)
    {
        return name.Length > LongestName ? name[..(LongestName - 3)] + "..." : name;
    }

    // Who else works here, with the colours of their cursors. A click opens what the person can do about it.
    private float DrawOthers(float right)
    {
        const string popup = "##others";
        const float radius = 4, step = radius * 2 + 3, size = TextSize;
        var others = _controller.Others.All;
        if (others.Count == 0)
        {
            return right - 4;
        }

        var state = _controller.State.Others;
        var names = string.Join(", ", others.Select(other => other.Name));
        var followed = others.FirstOrDefault(other => other.Work == state.Following);
        var text = followed != null ? Text("others.following", "Following {0}", followed.Name)
            : others.Count <= 2 ? names : Text("others.some", "{0} others", others.Count);
        var dots = others.Take(6).ToList();
        var width = dots.Count * step + 4 + Theme.Width(text, size);
        ImGui.SameLine(ImGui.GetWindowWidth() - width - 14);
        var at = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton("others", new Vector2(width, 22)))
        {
            ImGui.OpenPopup(popup);
        }

        var isHot = ImGui.IsItemHovered() || ImGui.IsPopupOpen(popup);
        Theme.Tooltip(Text("others.hint", "Also working in this level: {0}. Click to follow somebody or to hide them in the views.", names));
        var list = ImGui.GetWindowDrawList();
        for (var i = 0; i < dots.Count; i++)
        {
            list.AddCircleFilled(at + new Vector2(radius + 1 + i * step, 11), radius, Theme.Color(dots[i].Color.In(Theme.Values), state.AreHidden ? 0.4f : 1));
        }

        Theme.Text(list, at + new Vector2(dots.Count * step + 4, 4), text, Theme.Color(isHot || followed != null ? Palette.Text : Palette.Muted), size);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 8));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(12, 8));
        ImGui.SetNextWindowPos(at + new Vector2(width + 8, 28), ImGuiCond.Always, new Vector2(1, 0)); // Under the names, which stay readable.
        if (ImGui.BeginPopup(popup, ImGuiWindowFlags.NoMove))
        {
            foreach (var other in others.Where(other => other.IsAgent || other.IsElsewhere))
            {
                if (ImGui.MenuItem($"{Text("others.follow", "Follow {0} in the 3D view", other.Name)}###{other.Name}", "", other == followed))
                {
                    state.Following = other == followed ? null : other.Work;
                    state.AreHidden = false;
                }
            }

            if (ImGui.MenuItem(Text("others.show", "Show others in the views"), "", !state.AreHidden))
            {
                state.AreHidden = !state.AreHidden;
                state.Following = null;
            }

            CloseWithEsc();
            ImGui.EndPopup();
        }

        ImGui.PopStyleVar(2);
        return at.X - 24;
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
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Item.StartsGroup && i > 0)
            {
                ImGui.Separator();
            }

            if (entries[i].Submenu is not { } submenu)
            {
                Item(entries[i]);
                continue;
            }

            var end = i;
            while (end + 1 < entries.Count && entries[end + 1].Submenu == submenu)
            {
                end++;
            }

            if (ImGui.BeginMenu(submenu, entries[i].Item.IsEnabled || end > i))
            {
                foreach (var entry in entries.Skip(i).Take(end - i + 1))
                {
                    Item(entry);
                }

                ImGui.EndMenu();
            }

            i = end;
        }
    }

    private void Item(MapMenuEntry entry)
    {
        var (item, run) = entry;
        // The window switches the fading of disabled things off, so the color has to show it.
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(item.IsEnabled ? Palette.Text : Palette.Muted));
        var isChosen = ImGui.MenuItem($"{item.Label.Replace("##", "# #")}###{item.Id}", item.Keys, entry.IsChosen == true, item.IsEnabled);
        ImGui.PopStyleColor();
        if (isChosen)
        {
            run();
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

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        return _texts.Text(name, english, values);
    }

    private void ShowTitle(IWindow window)
    {
        var document = _workspace.Current ?? _controller.Document;
        var title = $"{_files.TitleOf(document)}{(document.IsModified ? " *" : "")} - Fluint{(_script?.IsEnabled == true ? " (driven by a script)" : "")}";
        if (title != _title)
        {
            window.Title = _title = title;
        }
    }
}
