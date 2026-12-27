//
// MapController.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Editor.Map.Catching;
using Fluint.Editor.Map.Others;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>
///     The map editor without its looks: which level and session it works on, the four cameras, and who gets the input.
///     It draws nothing and knows no window, so tests drive it with a made-up mouse.
/// </summary>
/// <remarks>
///     Input goes to one consumer: a move, turn or scale that was started with a key, then the cameras, then the active tool,
///     then keyboard shortcuts. Whoever uses it marks it as used, and the ones after it see nothing.
/// </remarks>
public sealed partial class MapController : IMapContext
{
    // How often the list of operations is asked for again, in frames. A new module shows up within half a second.
    private const int OperationsRefresh = 30;

    // Fingers that rest for this many seconds have finished; what comes next may be for another view.
    private const double TouchPause = 0.25;

    private readonly Navigation _navigation;
    private readonly ScrollSteps _scroll = new();
    private readonly IMaterialImages? _images;
    private readonly IMaterialScripts? _scripts;
    private long _scriptVersion;
    private readonly IMaterials? _materials;
    private readonly IPrefabs? _prefabs;
    private readonly Func<IEnumerable<IMapTool>> _tools;
    private readonly LevelWorkspace _workspace;
    private IMapTool? _activeTool;
    private string? _captured;

    // The overlay that took the click, as long as the button is down.
    private IMapOverlay? _held;
    private string? _touched;
    private double _sinceTouch = double.MaxValue;
    private LevelDocument? _document;
    private long _frame;
    private string? _materialProblem;
    private LevelDocument? _materialDocument;
    private (LevelDocument? Document, long Revision, IReadOnlyList<string> Texts) _goneOf = (null, -1, []);
    private long _imageVersion;
    private long _materialVersion;
    private string? _prefabProblem;
    private IReadOnlyList<OperationInfo> _operations = [];
    private LevelBounds? _selectionBounds;
    private (int, LevelSelection?) _selectionBoundsOf;
    private LevelSharing? _sharing;
    private long _sharingVersion, _lastNotice;
    private string? _toldThatItOnlyShows;
    private (LevelSession Session, LevelSelection Selection, IMapTool? Tool)? _pickedBefore;
    private readonly ConditionalWeakTable<IMapOverlay, string> _brokenOverlays = [];

    /// <param name="workspace">What is open.</param>
    /// <param name="editor">Makes the changes.</param>
    /// <param name="documents">Makes new levels.</param>
    /// <param name="triangulator">For the faces in the 3D view.</param>
    /// <param name="tools">Asked for on every frame, because tools can be added and replaced while the program runs.</param>
    /// <param name="keys">Which keys do what, or null for the defaults.</param>
    /// <param name="prefabs">Notices when the files of prefabs change. Null when no loaded module does.</param>
    /// <param name="texts">The translations, or null for English.</param>
    /// <param name="rounder">Knows how round edges can be. Null when no loaded module does.</param>
    /// <param name="materials">Notices when the files of materials change. Null when no loaded module does.</param>
    public MapController(LevelWorkspace workspace, ILevelEditor editor, ILevelDocuments documents,
        ISolidTriangulator triangulator, Func<IEnumerable<IMapTool>> tools, MapKeys? keys = null, IPrefabs? prefabs = null,
        ILocalizationManager? texts = null, IMaterials? materials = null, IMaterialImages? images = null, IMaterialScripts? scripts = null, ISolidRounder? rounder = null)
    {
        _navigation = new Navigation(this);
        _workspace = workspace;
        _tools = tools;
        _prefabs = prefabs;
        _materials = materials;
        _images = images;
        _scripts = scripts;
        Keys = keys ?? new MapKeys();
        Editor = editor;
        Documents = documents;
        Scene = new MapScene(triangulator)
        {
            FormOf = name => FormOf(name), HasImage = images == null && scripts == null ? null
                : material => material.Length > 0 && (materials?.Find(material)?.Script != null || images?.Find(material) != null)
        };
        Actions = new MapActions(this);
        Texts = texts;
        Edit = new EditMode(this, texts);
        Inside = new InsideGroup(this, texts);
        Walk = new Walking.WalkMode(this, texts);
        Followed = new Following.FollowMode(this, texts);
        Transform = new KeyTransform(texts);
        Others = new OthersHere(this, texts);
        Drafts = new Drafts(this, prefabs);
        Follows = new FollowActions(this, texts, rounder);
        MaterialMenu = new MaterialMenu(this, texts);
        View = new MapView(LevelView.Top, new LevelCamera(Vector3.Zero, Vector3.Zero, 0.02f), new Vector2(1, 1));
        EnsureLevel();
    }

    public MapScene Scene
    {
        get;
    }

    /// <summary>The materials that have a file, or null when no loaded module knows them.</summary>
    public IMaterials? Materials => _materials;

    /// <summary>The images of materials, or null when no loaded module reads them.</summary>
    public IMaterialImages? Images => _images;

    public MapActions Actions
    {
        get;
    }

    /// <summary>How the views draw the level. Set by the window; without one there is nothing to choose.</summary>
    public LookChoice? Looks
    {
        get;
        set;
    }

    /// <summary>The planes that cut views open. Set by the window.</summary>
    public SectionChoice? Section
    {
        get;
        set;
    }

    /// <summary>Gives a view another direction or look quickly. Set by the window; null where nobody can change the views.</summary>
    public ViewSwitch? Switch
    {
        get;
        set;
    }

    /// <summary>The buttons in the corner of every view. Set by the window.</summary>
    public ViewCorner? Corner
    {
        get;
        set;
    }

    /// <summary>
    ///     The operations of all modules. Set by the window, which works them out only when a module has changed. Without it they are worked out again and again, which
    ///     costs more with every operation there is.
    /// </summary>
    public Func<IReadOnlyList<OperationInfo>>? KnownOperations
    {
        get;
        set;
    }

    /// <summary>What modules show in the views whatever tool is active. Asked for on every frame, like the tools. Set by the window.</summary>
    public Func<IReadOnlyList<IMapOverlay>>? Overlays
    {
        get;
        set;
    }

    /// <summary>Going through the 3D view with the keys, in the air or on foot.</summary>
    public Walking.WalkMode Walk
    {
        get;
    }

    /// <summary>A view goes along with something while the level runs.</summary>
    public Following.FollowMode Followed
    {
        get;
    }

    /// <summary>Working inside of one block.</summary>
    public EditMode Edit
    {
        get;
    }

    /// <summary>Working inside of a group.</summary>
    public InsideGroup Inside
    {
        get;
    }

    /// <summary>The piece of something living that was clicked inside of it or with Alt, while that object is selected.</summary>
    public (StableId Thing, string Name)? Piece
    {
        get => field is { } piece && Session.Selection.Objects is [var only] && only == piece.Thing ? field : null;
        set;
    }

    /// <summary>The same as a piece that has grown, with the living object it is a part of. Null when it is what is selected anyway.</summary>
    public (StableId Thing, PieceName Name)? ChosenPiece
    {
        get
        {
            if (Piece is not { } piece || !Document.Registry.TryGetEntity(piece.Thing, out var entity))
            {
                return null;
            }

            var isChanged = Document.Registry.TryGet<ByHand>(entity, out var by);
            var thing = isChanged && Document.GroupOf(entity) is { } whole ? Document.IdOf(whole) : piece.Thing;
            return Document.Growths.Of(thing).PieceOf(piece.Name) is { } name && !(isChanged && name == by.Piece) ? (thing, name) : null;
        }
    }

    /// <summary>What follows the mouse after G, R, S and the like.</summary>
    public KeyTransform Transform
    {
        get;
    }

    /// <summary>Who else works in the level, and how the views show that.</summary>
    public OthersHere Others
    {
        get;
    }

    /// <summary>The materials to choose from, in a menu at the mouse.</summary>
    public MaterialMenu MaterialMenu
    {
        get;
    }

    /// <summary>What others are still writing.</summary>
    internal Drafts Drafts
    {
        get;
    }

    /// <summary>What modules offer on the wheel. Asked for on every frame, like the tools. Set by the window.</summary>
    public Func<IReadOnlyList<IMapSlices>>? Slices
    {
        get;
        set;
    }

    private bool _hasWaited;

    /// <summary>What the wheel offers over a view, or null when there is no wheel now. The editor's own come first.</summary>
    public WheelOffer? WheelOf(string view)
    {
        // Something that is under way has to end first, and in a view where the mouse was not, nothing would be where it should. Whoever drives needs their keys.
        if ((Transform.IsRunning ? !Transform.LeavesView : IsDragging && !IsToolWaiting) || view != State.ActiveView || Keys.IsDriving)
        {
            return null;
        }

        OpenedAt ??= Pointer;
        if (Transform.IsRunning)
        {
            return With(Texts.Text("wheel.of.follow", "Follows mouse"), [.. Transform.WheelOf(this)], view, Texts.Text("wheel.view.not_now", "The view can turn again when nothing follows the mouse."));
        }

        var sources = (Slices?.Invoke() ?? []).OrderBy(slices => slices is EditSlices ? 0 : 1).ThenBy(slices => slices.GetType().FullName, StringComparer.Ordinal).ToList();
        var all = new List<WheelSlice>();
        var (wheel, title) = WheelNow(sources, all);
        foreach (var slices in sources)
        {
            Safely(slices, () => slices.Of(this, wheel), all.AddRange);
        }

        return With(title, all, view);
    }

    /// <summary>What the keys do that somebody has for themselves now, before all others: an open row in the corner of a view, what follows the mouse, or the tool in the hand.</summary>
    /// <returns>And whether the keys of nobody else work meanwhile.</returns>
    internal (IReadOnlyList<PanelAction> Actions, bool IsAll) OwnActions()
    {
        if (Transform.IsRunning)
        {
            return (Transform.ActionsOf(this), true);
        }

        if (Corner?.ActionsNow() is { } row)
        {
            return (row, true);
        }

        var all = new List<PanelAction>();
        if (_activeTool is { } tool)
        {
            Safely(tool, () => tool.ActionsOf(this), all.AddRange);
        }

        return (all, IsDragging);
    }

    // Which way the view looks, and how, has nothing to do with what fits now, and neither have the keys. So they are always there.
    private WheelOffer? With(string title, List<WheelSlice> all, string view, string? problem = null)
    {
        all.AddRange(Switch?.Slices(view, problem) ?? []);
        if (ShowKeys is { } show)
        {
            all.Add(new WheelSlice("keys", Texts.Text("wheel.keys", "Keys"), Key.Slash, show) { IsAside = true, Place = WheelPlace.Down, Action = MapKeys.KeyMap });
        }

        return all.Count == 0 ? null : new WheelOffer(title, all);
    }

    // What it is for. What a tool in the hand has comes first in the list.
    private (MapWheel Wheel, string Title) WheelNow(List<IMapSlices> sources, List<WheelSlice> all)
    {
        if (_activeTool is { } tool && !IsFinished(State.ActiveView))
        {
            Safely(tool, () => tool.WheelOf(this), all.AddRange);
            if (all.Count > 0)
            {
                all.Add(new WheelSlice("put_away", Texts.Text("wheel.put_away", "Put away"), Key.Z, PutAway) { Place = WheelPlace.UpLeft, Action = MapKeys.ToolAction(Edit.IsOn ? ElementTool.ToolId : SelectTool.ToolId) });
                return (new MapWheel(MapWheelKind.Tool, tool.Id), Texts.Text("wheel.of.tool", "{0} tool", tool.Title));
            }
        }

        if (Edit.IsOn)
        {
            var count = Session.Selection.Picked.Count();
            return (new MapWheel(MapWheelKind.Elements), count == 0 ? Texts.Text("wheel.of.no_elements", "Nothing picked") : Texts.Text("wheel.of.elements", "{0} picked", Texts.Count(Edit.Kind, count)));
        }

        if (Document.Motion.State != MotionState.Stopped)
        {
            return (new MapWheel(MapWheelKind.Playing), Document.Motion.State == MotionState.Playing ? Texts.Text("wheel.of.playing", "Level plays") : Texts.Text("wheel.of.paused", "Level paused"));
        }

        foreach (var slices in sources)
        {
            string? title = null;
            Safely(slices, () => slices.TitleOf(this), name => title = name);
            if (title != null)
            {
                return (new MapWheel(MapWheelKind.Own, Owner: slices), title);
            }
        }

        return Actions.HasSelection || BoundsOfGuides() != null
            ? (new MapWheel(MapWheelKind.Objects), Session.Selection.Objects is [var only] ? Texts.Text("wheel.of.one", "{0} selected", WhatIs(only)) : Texts.Text("wheel.of.several", "{0} selected", Session.Selection.Objects.Length))
            : (new MapWheel(MapWheelKind.Nothing), !Walk.IsOnNow ? Texts.Text("wheel.of.nothing", "Nothing selected") : Walk.IsOnFootNow ? Texts.Text("wheel.of.on_foot", "On foot") : Texts.Text("wheel.of.flying", "Flying"));
    }

    private string WhatIs(StableId id)
    {
        return Scene.Find(id) switch
        {
            { Class: LevelLighting.LampClass } => Texts.Text("wheel.what.light", "Light"),
            { Kind: LevelObjectKind.Solid } => Texts.Text("wheel.what.block", "Block"),
            { Kind: LevelObjectKind.Group } => Texts.Text("wheel.what.group", "Group"),
            { Kind: LevelObjectKind.Copy } => Texts.Text("wheel.what.prefab", "Prefab"),
            { Kind: LevelObjectKind.Repeat } => Texts.Text("wheel.what.repeat", "Repeat"),
            { Kind: LevelObjectKind.Surface } => Texts.Text("wheel.what.surface", "Surface"),
            _ => Texts.Text("wheel.what.object", "Object")
        };
    }

    internal void PutAway()
    {
        (State.Tool, State.ElementTool) = Edit.IsOn ? (State.Tool, ElementTool.ToolId) : (SelectTool.ToolId, State.ElementTool);
    }

    // The code of a module. What fails there is left out, and the others stay on the wheel.
    private void Safely<T>(object whose, Func<T> ask, Action<T> take)
    {
        try
        {
            take(ask());
        }
        catch (Exception exception) when (whose is not EditSlices)
        {
            Say($"{whose.GetType().Name} failed: {exception.Message}", true);
        }
    }

    /// <summary>What can be made to follow the mouse, for keys and menu.</summary>
    public FollowActions Follows
    {
        get;
    }

    /// <summary>The translations, or null for English.</summary>
    internal ILocalizationManager? Texts
    {
        get;
    }

    /// <summary>Which keys do what.</summary>
    public MapKeys Keys
    {
        get;
    }

    /// <summary>The last thing to tell the person, and whether something went wrong.</summary>
    public (string Text, bool IsProblem, double Age) Message
    {
        get;
        private set;
    } = ("", false, double.PositiveInfinity);

    /// <summary>Where the mouse is in the world, or null when it is over no flat view.</summary>
    public Vector3? Cursor
    {
        get;
        private set;
    }

    public bool IsFlying => _navigation.IsBusy;

    /// <summary>Whether a drag is under way. Undo, delete and the like have to wait for its end.</summary>
    public bool IsDragging => Session.History.Transaction != null;

    /// <summary>Whether the open transaction is that of a tool that shows something and waits, see <see cref="IMapTool.LeavesView" />.</summary>
    internal bool IsToolWaiting => IsDragging && !Transform.IsRunning && Ask(tool => tool.LeavesView(this) ? "yes" : "") == "yes";

    public MapState State => _workspace.Map;

    public LevelDocument Document => _document!;

    public LevelSession Session => State.SessionIn(Document);

    public ILevelEditor Editor
    {
        get;
    }

    /// <summary>Reads the text on the clipboard. Without it, as in a program without a window, nothing can be pasted.</summary>
    public Func<string>? ReadClipboard
    {
        get;
        set;
    }

    /// <summary>Puts text on the clipboard.</summary>
    public Action<string>? WriteClipboard
    {
        get;
        set;
    }

    public ILevelDocuments Documents
    {
        get;
    }

    public IReadOnlyList<OperationInfo> Operations
    {
        get
        {
            if (KnownOperations != null)
            {
                return KnownOperations();
            }

            if (_operations.Count == 0)
            {
                _operations = Editor.GetOperations();
            }

            return _operations;
        }
    }

    /// <summary>The view in which the menu of the selection opens in this frame, because of a right click, or null.</summary>
    public string? MenuView
    {
        get;
        private set;
    }

    /// <summary>Lets what is under the mouse fill the space of all views, or brings them all back. Set by the window, which knows what is there.</summary>
    public Action? Fill
    {
        get;
        set;
    }

    /// <summary>Shows what every key does now, or no more. Set by the window, and null when no module can draw that.</summary>
    public Action? ShowKeys
    {
        get;
        set;
    }

    /// <summary>Where the camera of a view was when this person had the level open the last time, or null. Asked for once per level. Set by the window.</summary>
    public Func<string, LevelCamera?>? Remembered
    {
        get;
        set;
    }

    /// <summary>The view in which the menu with the looks opens in this frame, because of a click on the words in its corner, or null.</summary>
    public string? LookMenuView
    {
        get;
        private set;
    }

    /// <summary>
    ///     Whether something over the editor has the mouse and the keyboard. The tools hear nothing meanwhile, so what they are in the
    ///     middle of is neither finished nor given up. Set by the window.
    /// </summary>
    public bool IsWaiting
    {
        get;
        set;
    }

    /// <summary>What a class of entities has, or null when nobody has described it.</summary>
    public Func<string, EntityForm?> FormOf
    {
        get;
        internal set;
    } = _ => null;

    /// <summary>Opens a file of the project for the person, with the question about unsaved changes when there has to be one. Set by the window.</summary>
    public Action<string>? OpenFile
    {
        get;
        set;
    }

    public MapView View
    {
        get;
        private set;
    }

    /// <summary>Where the mouse is in <see cref="View" />, also when it is outside.</summary>
    public Vector2 Pointer
    {
        get;
        private set;
    }

    /// <summary>What can be done right now, for the line at the bottom.</summary>
    public string Hint => Transform.IsRunning ? Transform.Hint(this) : PointedView is { } view && IsFinished(view) ? "" : Ask(tool => tool.Hint(this)) ?? "";

    public Vector2? OpenedAt
    {
        get;
        private set;
    }

    public bool HasPointer
    {
        get;
        private set;
    }

    /// <summary>The view the mouse is in, or null. Also when it is a finished picture, where tools do not have it.</summary>
    public string? PointedView
    {
        get;
        private set;
    }

    public float GridStep
    {
        get;
        private set;
    }

    public int Scroll
    {
        get;
        private set;
    }

    public StableId Hovered
    {
        get;
        set;
    }

    public IReadOnlyList<SolidElement> HoveredElements
    {
        get;
        set;
    } = [];

    public LevelBounds? SelectionBounds
    {
        get
        {
            // Asked for several times per frame, also in the middle of a drag, so the scene is brought up to date first.
            Scene.Update(Document);
            var now = (Scene.Changes, (LevelSelection?)Session.Selection);
            if (!ReferenceEquals(now.Item2, _selectionBoundsOf.Item2) || now.Changes != _selectionBoundsOf.Item1)
            {
                _selectionBoundsOf = now;
                _selectionBounds = Edit.IsOn ? Edit.Bounds : Scene.BoundsOf(Session.Selection.Objects);
            }

            return _selectionBounds ?? (Edit.IsOn ? null : BoundsOfGuides());
        }
    }

    // A guide has no size and is not in the scene, but can be moved and turned like anything else: around the point where it is.
    private LevelBounds? BoundsOfGuides()
    {
        LevelBounds? all = null;
        foreach (var id in Session.Selection.Objects)
        {
            if (Document.Registry.TryGetEntity(id, out var entity) && Document.Registry.Has<Guide>(entity))
            {
                var at = Document.PoseOf(entity).Position;
                all = LevelBounds.Union(all, new LevelBounds(at, at));
            }
        }

        return all;
    }

    /// <summary>The tools there are now, in the order of the menu. Edit mode has its own.</summary>
    public IReadOnlyList<IMapTool> Tools
    {
        get;
        private set;
    } = [];

    public IMapTool? ActiveTool => _activeTool;

    /// <summary>Whether something was selected here last, or in another panel.</summary>
    internal SelectionDesk Desk => _workspace.Selection;

    public StableId RootOf(StableId id)
    {
        return Scene.Find(id)?.Root ?? id;
    }

    public IReadOnlyList<MapHit> Pick(Vector2 point)
    {
        Scene.Update(Document);
        return ScenePicker.At(Scene, View, point);
    }

    public MapHit PickSurface(Vector2 point, Func<StableId, bool>? counts = null)
    {
        Scene.Update(Document);
        return ScenePicker.Surface(Scene, View, point, counts);
    }

    public MapHit? PickMover(Vector2 point)
    {
        Scene.Update(Document);
        return ScenePicker.Mover(Scene, View, point);
    }

    public IReadOnlyList<StableId> PickInside(Vector2 from, Vector2 to, bool whole)
    {
        Scene.Update(Document);
        return ScenePicker.Inside(Scene, View, from, to, whole);
    }

    public IReadOnlyList<ElementHit> PickElements(Vector2 point, ElementKind kind)
    {
        Scene.Update(Document);
        return Edit.Pick(point, kind);
    }

    public IReadOnlyList<SolidElement> PickElementsInside(Vector2 from, Vector2 to, ElementKind kind, bool whole)
    {
        Scene.Update(Document);
        return Edit.PickInside(from, to, kind, whole);
    }

    public void BeginDrag(Vector2 from, Vector3 at, int? axis = null)
    {
        Transform.Begin(this, MapGizmo.Move, from, at, axis);
    }

    public void BeginAmount(MapAmount amount, Vector2 from)
    {
        Transform.Begin(this, amount, from);
    }

    /// <summary>Makes a tool the active one, from the next frame on.</summary>
    public void Choose(IMapTool tool)
    {
        if (tool.IsForElements)
        {
            State.ElementTool = tool.Id;
        }
        else
        {
            State.Tool = tool.Id;
        }
    }

    public EditResult? Execute(object request)
    {
        return Run(() => Editor.Execute(Session, request));
    }

    public EditResult? ExecuteJson(string json, string? label = null)
    {
        return Run(() => Editor.ExecuteJson(Session, json, label));
    }

    public void Say(string message, bool isProblem = false)
    {
        Message = (message, isProblem, message.Length == 0 ? double.PositiveInfinity : 0);
    }

    /// <summary>The person has seen the message, so it goes.</summary>
    public void Dismiss()
    {
        Message = Message with { Age = double.PositiveInfinity };
    }

    private void SayMaterialProblem(IMaterials materials)
    {
        List<string> problems = [.. materials.ProblemsIn(Document), .. _images?.ProblemsIn(Document) ?? [], .. _scripts?.ProblemsIn(Document) ?? []];
        var problem = problems.Count == 0 ? null : problems[0] + (problems.Count > 1 ? $" ({problems.Count - 1} more like this: level-check lists them.)" : "");
        if (problem != null && problem != _materialProblem)
        {
            Say(problem, true);
        }
        else if (problem == null && _materialProblem != null && Message.Text == _materialProblem)
        {
            Message = ("", false, double.PositiveInfinity);
        }

        _materialProblem = problem;
    }

    // Whoever deletes something that others grow on should hear about it at once, and not find it out later.
    private void SayWhatIsGone()
    {
        if (ReferenceEquals(_goneOf.Document, Document) && _goneOf.Revision == Document.Revision)
        {
            return;
        }

        var texts = new List<string>();
        foreach (var row in Document.Registry.View<GrownOnGone>())
        {
            if (Document.Growths.GoneText(row.Entity) is { } text)
            {
                texts.Add(text);
            }
        }

        if (ReferenceEquals(_goneOf.Document, Document) && texts.Except(_goneOf.Texts).ToList() is { Count: > 0 } added)
        {
            Say(added.Count == 1 ? added[0] : $"{added[0]} {added.Count - 1} more like this.", true);
        }

        _goneOf = (Document, Document.Revision, texts);
    }

    // Somebody else removed or broke a file, so nothing the person just did explains the placeholders.
    private void SayPrefabProblem()
    {
        var problems = Document.PrefabProblems().Select(item => item.Problem)
            .Concat(Document.Objects().Where(Document.Registry.Has<Grown>).Select(Document.Growths.LostText).OfType<string>()).Distinct().ToList();
        if (problems.Count > 0)
        {
            Say(problems.Count == 1 ? problems[0] : $"{problems[0]} {problems.Count - 1} more problems like this.", true);
            _prefabProblem = Message.Text;
        }
        else if (_prefabProblem != null)
        {
            // The files are back, so the message would be wrong now. Another message stays.
            if (Message.Text == _prefabProblem)
            {
                Message = ("", false, double.PositiveInfinity);
            }

            _prefabProblem = null;
        }
    }

    /// <summary>Runs something that may be refused, and shows the reason if it is.</summary>
    public EditResult? Run(Func<EditResult> edit)
    {
        // The numbers were snapped by whoever calculated them, or the person holds the key that switches snapping off.
        var session = Session;
        var grid = session.Grid;
        session.Grid = grid with { Snap = false };
        try
        {
            var result = edit();
            if (result.Ok)
            {
                return result;
            }

            Refuse(result.Error!);
        }
        catch (LevelEditException exception)
        {
            Refuse(LevelError.From(exception));
        }
        finally
        {
            session.Grid = grid;
        }

        return null;

        void Refuse(LevelError error)
        {
            Say(Edit.Explain(error) ?? (error.Hint == null ? error.Message : $"{error.Message} {error.Hint}"), true);
        }
    }

    public bool IsFinished(string view)
    {
        return Looks?.IsFinished(view) == true;
    }

    public bool HasClearMarks(string view)
    {
        return Looks?.HasClearMarks(view) == true;
    }

    /// <summary>Whether somebody can work in the view that was used last. If not, the person is told, because they have just tried it.</summary>
    internal bool CanWork()
    {
        if (WhyNotWork() is not { } problem)
        {
            return true;
        }

        Say(problem);
        return false;
    }

    /// <summary>Why nobody can work in the view that was used last, or null when they can.</summary>
    internal string? WhyNotWork()
    {
        return IsFinished(State.ActiveView) ? Looks!.OnlyShows(State.ActiveView) : null;
    }

    /// <summary>Draws the marks of whoever has the input over one view. Over a finished picture there is only what an <see cref="IMapOverlay" /> has for it.</summary>
    public void Draw(IMapPainter painter)
    {
        if (Looks is { } looks && looks.IsFinished(painter.View.Id))
        {
            ForOverlays(overlay =>
            {
                if (overlay.IsForFinished)
                {
                    overlay.Draw(this, painter);
                }
            });
            Section?.Draw(painter, true);
            _navigation.Draw(painter);
            Walk.Draw(painter);
            Followed.Draw(painter);
            return;
        }

        Others.Draw(painter); // First, so that it is behind everything the person can grab.
        Edit.Draw(painter);
        ForOverlays(overlay => overlay.Draw(this, painter));
        Section?.Draw(painter, false);
        if (Transform.IsRunning)
        {
            Transform.Draw(this, painter);
        }
        else
        {
            Ask(tool => { tool.Draw(this, painter); return ""; });
        }

        if (Caught is { } caught)
        {
            CatchMark.Draw(painter, caught, painter.View.Id == View.Id, Texts);
        }


        _navigation.Draw(painter);
        Walk.Draw(painter);
        Followed.Draw(painter);
        Inside.Draw(painter); // Last, so that no arrow or handle covers it.
    }

    /// <summary>One view as it is now, or null when it is not shown.</summary>
    public MapView? ViewOf(string id)
    {
        return State.Panes.TryGetValue(id, out var pane) ? ViewOf(id, pane.Size) : null;
    }

    /// <summary>One frame: takes over what others did to the level, then hands out the input.</summary>
    /// <param name="input">Mouse and keyboard; the mouse in window points.</param>
    /// <param name="time">Seconds since the last frame.</param>
    /// <param name="over">The view the mouse is over, or null when it is over something else, such as a list or a menu.</param>
    /// <param name="keyboard">False while a text field has the keyboard.</param>
    /// <param name="fingers">What happened on the touchpad.</param>
    public void Update(IInputManager input, double time, string? over, bool keyboard, GestureSnapshot fingers = default)
    {
        Message = Message with { Age = Message.Age + time };
        if (KnownOperations == null && _frame++ % OperationsRefresh == 0)
        {
            _operations = Editor.GetOperations();
        }

        EnsureLevel();
        FollowSharing();
        if (_prefabs?.Update(Document) == true)
        {
            SayPrefabProblem();
        }

        if (_materials != null && (_materials.Version, Document) != (_materialVersion, _materialDocument))
        {
            (_materialVersion, _materialDocument) = (_materials.Version, Document);
            Scene.NoticeMaterials();
            _imageVersion = -1;
        }

        // A script is ready, or shows something else: its materials are other ones now, not only their images.
        if (_materials != null && _scripts?.Version is { } made && made != _scriptVersion)
        {
            _scriptVersion = made;
            Scene.NoticeMaterials();
            _imageVersion = -1;
        }

        if (_materials != null && (_images?.Version ?? 0) is var images && images != _imageVersion)
        {
            _imageVersion = images;
            SayMaterialProblem(_materials);
        }

        ForOverlays(overlay => overlay.Update(this));
        Scene.Update(Document);
        Others.Update(LevelWork.Now, time);
        Drafts.Update(Others.All);
        if (!IsDragging)
        {
            Edit.Check();
            Inside.Check();
            SayWhatIsGone();
        }

        ChooseTool();
        NoticePicking();

        if (Transform.IsRunning && !State.Panes.ContainsKey(Transform.View))
        {
            Transform.Cancel(this); // A command shows other views.
        }

        // While something in the level has the keyboard, only Cmd and Ctrl leave it to the editor.
        keyboard &= !Followed.Update(input, keyboard && !IsWaiting, _held != null, time) || input.IsCommandHeld();
        Walk.Hold(input, IsWaiting || !keyboard ? null : over, time);
        if (IsWaiting)
        {
            (_captured, PointedView, HasPointer, Cursor, Hovered, HoveredElements, MenuView) = (null, null, false, null, StableId.None, [], null);
            Caught = null;
            OpenedAt ??= Pointer;
            _hasWaited = true;
            // Whoever is waited for may begin something at the mouse, such as a move from the wheel.
            Pointer = State.Panes.TryGetValue(State.ActiveView, out var last) ? input.MouseLocation - last.Position : Pointer;
            return;
        }

        OpenedAt = null;
        if (_hasWaited)
        {
            _hasWaited = false;
            Transform.GoOn();
        }

        var pointer = input.MouseLocation;
        var isHeld = input.IsMouseButtonHeld(MouseButton.Left) || input.IsMouseButtonHeld(MouseButton.Right)
                                                               || input.IsMouseButtonHeld(MouseButton.Middle);
        var isPressed = input.IsMouseButtonJustPressed(MouseButton.Left) || input.IsMouseButtonJustPressed(MouseButton.Right)
                                                                        || input.IsMouseButtonJustPressed(MouseButton.Middle);

        // A drag belongs to the view where the button went down, even when the mouse leaves it.
        // The tab above a view belongs to the panel but not to the view.
        var under = over is { } view && State.Panes.TryGetValue(view, out var place) && place.Contains(pointer) ? over : null;
        if (!isHeld && !JustReleased(input))
        {
            _captured = null;
        }
        else if (isPressed && _captured == null)
        {
            _captured = under;
        }

        // Pressed somewhere else, on a list or a border: the views do not react until all buttons are up.
        // What follows the mouse without a button stays in the view where it began.
        var kind = Transform.IsRunning ? Transform.View : _captured ?? (isHeld ? null : under);
        PointedView = kind != null && State.Panes.ContainsKey(kind) ? kind : null;
        // What follows the mouse goes on, also when its view becomes a finished picture meanwhile.
        var isFinished = PointedView != null && !Transform.IsRunning && IsFinished(PointedView);
        HasPointer = PointedView != null && !isFinished;
        if (PointedView != null)
        {
            State.ActiveView = PointedView;
        }
        else if (State.Panes.Count > 0 && !State.Panes.ContainsKey(State.ActiveView))
        {
            State.ActiveView = State.Panes.Keys.First();
        }

        var pane = State.Panes.GetValueOrDefault(State.ActiveView, new MapPane(Vector2.Zero, new Vector2(800, 600)));
        View = ViewOf(State.ActiveView, pane.Size);
        Pointer = pointer - pane.Position;
        var frame = new InputFrame(input, Pointer, time, PointedView != null, keyboard);
        GridStep = Session.Grid.Snap && !(keyboard && input.IsCommandHeld()) ? Session.Grid.Size : 0;
        Catches = State.CatchesObjects && !(keyboard && input.IsCommandHeld());
        Caught = null;
        Hovered = StableId.None;
        HoveredElements = [];
        (MenuView, LookMenuView) = (null, null);

        Switch?.Follow();
        Walk.Notice(input, fingers);

        // With Command, scrolling always zooms. While flying, the wheel sets the speed.
        var canTake = HasPointer && under == View.Id && keyboard && !input.IsCommandHeld() && !_navigation.IsBusy;
        var scrolled = canTake && !Transform.IsRunning ? OverlayThatScrolls() : null;
        var takesScroll = canTake && (Transform.IsRunning || scrolled != null || Ask(tool => tool.TakesScroll(this) ? "yes" : "") == "yes");
        Scroll = _scroll.Update(takesScroll, frame, fingers);
        if (scrolled != null)
        {
            if (Scroll != 0)
            {
                var steps = Scroll;
                ForOverlays(overlay =>
                {
                    if (overlay == scrolled)
                    {
                        overlay.Scroll(this, Pointer, steps);
                    }
                });
            }

            Scroll = 0; // Nothing of it is for the tool.
        }

        if (_scroll.IsTaken)
        {
            fingers = fingers with { PanDelta = Vector2.Zero, GlideDelta = Vector2.Zero, IsTouchpadScroll = false, IsScrollInverted = false };
            fingers = fingers == new GestureSnapshot { HasBegun = true, WheelNotches = fingers.WheelNotches } ? default : fingers;
        }

        // What follows the mouse with no button held leaves the buttons to the view.
        if (!IsDragging || (Transform.IsRunning ? Transform.LeavesView : IsToolWaiting))
        {
            var isIn = PointedView != null && (!Transform.IsRunning || under == View.Id);
            Walk.Update(View, frame);
            View = ViewOf(State.ActiveView, pane.Size);
            _navigation.Update(View, isIn, frame, fingers.IsTouchpadScroll);
            Follow(fingers, input, time, under, pointer, isHeld);
            View = ViewOf(State.ActiveView, pane.Size);
            if (_navigation.WasClicked && Transform.IsRunning)
            {
                Transform.Cancel(this);
                frame.ConsumeAll();
            }
            else if (_navigation.WasClicked && HasPointer && Corner?.IsAt(View.Id, Pointer) == true)
            {
                Corner.Close();
                LookMenuView = View.Id;
            }
            else if (_navigation.WasClicked && HasPointer && Ask(tool => tool.GiveUp(this) ? "yes" : "") != "yes")
            {
                MenuView = View.Id;
                Actions.SelectForMenu(SelectTool.Choices(this, Pick(Pointer), input.IsAltHeld()).FirstOrDefault());
            }
        }

        Cursor = HasPointer && View.IsFlat ? View.ToWorld(frame.Pointer) : null;
        if (Transform.IsRunning)
        {
            Transform.Update(this, frame);
            return;
        }

        if (Walk.IsOnNow || Keys.IsDriving)
        {
            Corner?.Close();
        }

        var hasRow = Corner?.Type(frame) == true;
        // The path at the top of a view is over the level. A drag that ends there belongs to the tool.
        var isClicked = input.IsMouseButtonJustPressed(MouseButton.Left);
        var isFree = PointedView != null && (isClicked || (!isHeld && !JustReleased(input)));
        if (_held is { } held)
        {
            frame.ConsumeMouse();
            var isDown = input.IsMouseButtonHeld(MouseButton.Left);
            var isCancelled = isDown && Keys.IsPressed(frame, MapKeys.Cancel, true);
            ForOverlays(overlay =>
            {
                if (overlay == held && isCancelled && overlay.GiveUp(this))
                {
                    isDown = false; // The rest of the drag is for nobody.
                    frame.ConsumeKeyboard();
                }
                else if (overlay == held && isDown)
                {
                    overlay.Drag(this, Pointer);
                }
                else if (overlay == held)
                {
                    overlay.Release(this, Pointer);
                }
            });
            _held = isDown ? _held : null;
        }
        else if (Section is { IsDragging: true } plane)
        {
            frame.ConsumeMouse();
            if (Keys.IsPressed(input, MapKeys.Cancel))
            {
                plane.GiveUp();
            }
            else if (input.IsMouseButtonHeld(MouseButton.Left))
            {
                plane.Drag(View, Pointer);
            }
            else if (plane.Release())
            {
                LookMenuView = View.Id;
            }
        }
        else if (isFree && !isFinished && Inside.StepAt(View.Id, Pointer) is { } step)
        {
            frame.ConsumeMouse();
            if (isClicked)
            {
                Inside.GoTo(step);
            }
        }
        else if (isFree && (Corner?.IsAt(View.Id, Pointer) == true || (hasRow && isClicked)))
        {
            // With an open row, a click anywhere else only closes it.
            frame.ConsumeMouse();
            LookMenuView = isClicked && Corner!.Click(View.Id, Pointer) ? View.Id : null;
        }
        else if (isFree && !isFinished && Switch != null && ViewAxes.Under(View, View.Size, Pointer) is { } axes)
        {
            frame.ConsumeMouse();
            if (isClicked && axes.Axis is { } axis)
            {
                Switch.Along(View.Id, axis);
            }
            else if (isClicked)
            {
                Switch.Choose(View.Id, LevelView.Perspective);
            }
        }
        else if (isFree && Section?.IsAt(View, Pointer) == true)
        {
            frame.ConsumeMouse();
            if (isClicked)
            {
                Section.Click(View, Pointer);
            }
        }
        else if (isFree && IsForOverlay(isFinished, isClicked))
        {
            frame.ConsumeMouse();
        }
        else if (isFinished)
        {
            frame.ConsumeMouse();
            if (isClicked && _toldThatItOnlyShows != View.Id)
            {
                _toldThatItOnlyShows = View.Id;
                Say(Looks!.OnlyShows(View.Id));
            }
        }
        else if (HasPointer)
        {
            _toldThatItOnlyShows = null; // Whoever has worked since then may have forgotten it.
        }

        Ask(tool => { tool.Update(this, frame); return ""; });
        if (!IsDragging && !isHeld && !_navigation.IsBusy)
        {
            Actions.Shortcuts(frame);
        }
    }

    /// <summary>Stops whatever is under way. Call it before the editor goes away.</summary>
    public void Close()
    {
        ForOverlays(overlay =>
        {
            if (overlay == _held)
            {
                overlay.Release(this, Pointer);
            }
        });
        _held = null;
        Transform.Cancel(this);
        _activeTool?.Cancel(this);
        _activeTool = null;
        Walk.Close();
        Keys.IsDriving = false;
        State.Panes.Clear();
    }

    // Like a drag, a gesture belongs to the view where it began. That matters most for the inertia after a swipe, during
    // which the mouse is often on its way to somewhere else.
    private void Follow(GestureSnapshot fingers, IInputManager input, double time, string? under, Vector2 pointer, bool isHeld)
    {
        _sinceTouch += time;
        var isNew = fingers.HasBegun || _sinceTouch > TouchPause;
        if (isHeld)
        {
            _touched = null; // A click stops the inertia.
        }

        if (fingers.IsEmpty)
        {
            return;
        }

        if (isNew)
        {
            _touched = isHeld ? null : under;
        }

        _sinceTouch = 0;
        if (_touched is not { } kind || !State.Panes.TryGetValue(kind, out var pane))
        {
            return;
        }

        var view = ViewOf(kind, pane.Size);
        _navigation.Follow(view, pointer - pane.Position, fingers, input, isNew);
        if (fingers.IsDoubleTap)
        {
            Actions.Frame();
        }
    }

    private static bool JustReleased(IInputManager input)
    {
        return input.IsMouseButtonJustReleased(MouseButton.Left) || input.IsMouseButtonJustReleased(MouseButton.Right)
                                                                 || input.IsMouseButtonJustReleased(MouseButton.Middle);
    }

    private MapView ViewOf(string id, Vector2 size)
    {
        if (!Session.Cameras.ContainsKey(id) && Remembered?.Invoke(id) is { } before)
        {
            Session.Cameras[id] = before;
        }

        var view = MapView.Of(Session, id, State.DirectionOf(id), size, State.Views.GetValueOrDefault(id)?.Section);
        // Kept, so that a new level does not zoom out by itself with every block that is added.
        Session.Cameras[id] = view.Camera;
        return view;
    }

    private void EnsureLevel()
    {
        if (_workspace.Current is not { } current)
        {
            current = Documents.Create();
            _workspace.Documents.Add(current);
            _workspace.Current = current;
        }

        current = State.Stage ?? current;
        if (ReferenceEquals(current, _document))
        {
            return;
        }

        if (_document != null)
        {
            Transform.Cancel(this);
            _activeTool?.Cancel(this);
        }

        _document = current;

        // Left over from an editor module that was replaced in the middle of a drag.
        if (Session.History.Transaction != null)
        {
            Editor.Rollback(Session);
        }
    }

    // In a shared level a change can be refused a moment after it was made. It then disappears, so say why.
    private void FollowSharing()
    {
        if (!ReferenceEquals(Document.Sharing, _sharing))
        {
            (_sharing, _sharingVersion, _lastNotice) = (Document.Sharing, -1, 0);
        }

        if (_sharing == null || _sharing.Version == _sharingVersion)
        {
            return;
        }

        _sharingVersion = _sharing.Version;
        foreach (var notice in _sharing.Notices.Where(notice => notice.Number > _lastNotice))
        {
            _lastNotice = notice.Number;
            if (notice.Session == null || notice.Session == Session)
            {
                Say(notice.Text, true);
            }
        }
    }

    /// <summary>Who selects something in the level, or takes a tool, wants to see that in the Details, whatever they show now.</summary>
    private void NoticePicking()
    {
        var now = (Session, Session.Selection, _activeTool);
        if (_pickedBefore is { } before && before != now)
        {
            Desk.Show(SelectionDesk.Level);
        }

        _pickedBefore = now;
    }

    // Looked up by name on every frame: a command may have chosen another one, or a module may have replaced it.
    private void ChooseTool()
    {
        Tools = [.. _tools().Where(tool => tool.IsForElements == Edit.IsOn).OrderBy(tool => tool.Order).ThenBy(tool => tool.Id, StringComparer.Ordinal)];
        Keys.DefineTools(Tools);
        var (chosen, usual) = Edit.IsOn ? (State.ElementTool, ElementTool.ToolId) : (State.Tool, SelectTool.ToolId);
        var wanted = Tools.FirstOrDefault(tool => tool.Id == chosen) ?? Tools.FirstOrDefault(tool => tool.Id == usual) ?? Tools.FirstOrDefault();
        if (ReferenceEquals(wanted, _activeTool))
        {
            return;
        }

        StopTool();
        _activeTool = wanted;
        if (wanted != null)
        {
            Choose(wanted);
            if (wanted.Group is { } group)
            {
                State.LastTools[group.Id] = wanted.Id;
            }
        }
    }

    private IMapOverlay? OverlayThatScrolls()
    {
        IMapOverlay? found = null;
        ForOverlays(overlay => found ??= overlay.TakesScroll(this, Pointer) ? overlay : null);
        return found;
    }

    // The first one that wants a click gets it. In a finished picture only those that have something for it are asked.
    private bool IsForOverlay(bool isFinished, bool isClicked)
    {
        var isTaken = false;
        ForOverlays(overlay =>
        {
            if (isTaken || (isFinished && !overlay.IsForFinished) || !overlay.TakesClick(this, Pointer))
            {
                return;
            }

            isTaken = true;
            if (isClicked)
            {
                _held = overlay;
                overlay.Click(this, Pointer);
            }
        });
        return isTaken;
    }

    // One that fails is left out until its module is replaced. The others and the tools go on.
    private void ForOverlays(Action<IMapOverlay> use)
    {
        foreach (var overlay in Overlays?.Invoke() ?? [])
        {
            if (_brokenOverlays.TryGetValue(overlay, out _))
            {
                continue;
            }

            try
            {
                use(overlay);
            }
            catch (Exception exception)
            {
                _brokenOverlays.Add(overlay, exception.Message); // Only the text: an exception would hold a replaced module in memory.
                Say($"{overlay.GetType().Name} failed: {exception.Message}", true);
            }
        }
    }

    // A tool of another module may fail. That ends the tool and not the editor. Our own two have nothing to fall back to.
    private string? Ask(Func<IMapTool, string> use)
    {
        if (_activeTool is not { } tool)
        {
            return null;
        }

        try
        {
            return use(tool);
        }
        catch (Exception exception) when (tool is not (SelectTool or ElementTool))
        {
            StopTool();
            _activeTool = null;
            (State.Tool, State.ElementTool) = tool.IsForElements ? (State.Tool, ElementTool.ToolId) : (SelectTool.ToolId, State.ElementTool);
            Say($"The tool \"{tool.Id}\" failed: {exception.Message}", true);
            return null;
        }
    }

    // The tool may be one of a module that is gone already, and it may have been in the middle of a drag.
    private void StopTool()
    {
        Transform.Cancel(this); // It may be doing something for the tool.
        try
        {
            _activeTool?.Cancel(this);
        }
        catch (Exception exception)
        {
            Say(exception.Message, true);
        }

        if (IsDragging)
        {
            Editor.Rollback(Session);
        }
    }
}
