//
// IMapTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Layer.Levels.Map;

/// <summary>
///     Something the mouse does in the views of the map editor: select, draw a block. Every class that implements this is
///     found by the module scan and gets a place in the menu Tools.
/// </summary>
/// <remarks>
///     <para>
///         <b>One active tool, one consumer.</b> Only the active tool is updated, and only with input nobody before it
///         used: panels come first, then moving the camera, then shortcuts, then the tool.
///     </para>
///     <para>
///         <b>One drag, one undo step.</b> Call <see cref="ILevelEditor.Begin" /> when a drag starts,
///         <see cref="ILevelEditor.Rollback" /> with <c>keepOpen</c> and the operation again on every move, and
///         <see cref="ILevelEditor.Commit" /> at the end.
///     </para>
///     <para>
///         <b>Scrolling.</b> The wheel and two fingers on the touchpad move the view, unless the tool says with
///         <see cref="TakesScroll" /> that it is in the middle of something they can change. Then it reads
///         <see cref="IMapContext.Scroll" />. Dragging the view with the other mouse buttons and pinching always work.
///     </para>
///     <para>
///         <b>State.</b> A tool may remember a drag in fields: when its module is replaced in the middle of one, the open
///         transaction is rolled back and the drag is over. What should outlive that belongs in <see cref="MapState" /> or
///         the <see cref="LevelSession" />.
///     </para>
///     <para>
///         <b>Edit mode</b>, working on the corners, edges and faces of one block, has tools of its own: those where
///         <see cref="IsForElements" /> is true. There <see cref="LevelSelection.Picked" /> is what they work on,
///         <see cref="IMapContext.PickElements" /> says what is under the mouse, and
///         <see cref="IMapContext.SelectionBounds" /> is the box around what is picked. The editor draws the block and what
///         is picked in it, whichever tool is active.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IMapTool : IModule
{
    /// <summary>What <see cref="MapState.Tool" /> and the <c>map-tool</c> command call it: lowercase and unique.</summary>
    string Id
    {
        get;
    }

    /// <summary>For the menu.</summary>
    string Title
    {
        get;
    }

    /// <summary>For the menu. Without one, the first letter of the title stands for it.</summary>
    PanelIcon? Icon => null;

    /// <summary>
    ///     The key that chooses it, until the person sets another one: the key binding is called <c>map.tool.</c> and then
    ///     <see cref="Id" />. <see cref="Key.Unknown" /> for none.
    /// </summary>
    Key Shortcut
    {
        get;
    }

    /// <summary>The tools it belongs to, or null when it stands alone. Tools of one group are together in a menu of their own.</summary>
    ToolGroup? Group => null;

    /// <summary>What it does, in one or two short sentences, for whoever sees it the first time. Null when <see cref="Hint" /> says enough.</summary>
    string? About => null;

    /// <summary>Its place in the menu Tools, smallest first.</summary>
    int Order
    {
        get;
    }

    /// <summary>
    ///     Whether it belongs to Edit mode: it is in the menu Tools, and its key works, only there. All others are there
    ///     only outside of it.
    /// </summary>
    bool IsForElements => false;

    /// <summary>What can be done right now, for the line at the bottom.</summary>
    string Hint(IMapContext context);

    /// <summary>Reacts to one frame of input.</summary>
    void Update(IMapContext context, InputFrame input);

    /// <summary>Draws over one view. Called for every visible view that is no finished picture; <see cref="IMapPainter.View" /> says which.</summary>
    void Draw(IMapContext context, IMapPainter painter);

    /// <summary>Stops what it is doing, because another tool was chosen or another level is shown.</summary>
    void Cancel(IMapContext context);

    /// <summary>
    ///     Whether scrolling changes what the tool is making right now, and so does not move the view. Asked on every frame before
    ///     <see cref="Update" />. A tool that is only waiting should say no, or nobody can zoom.
    /// </summary>
    bool TakesScroll(IMapContext context) => false;

    /// <summary>
    ///     The one object that the mouse is moving right now, or null. A person can take it out of the view to a panel that wants it, such as a script. Then the
    ///     tool gets <see cref="Cancel" />, so the object is where it was.
    /// </summary>
    StableId? Carried(IMapContext context) => null;

    /// <summary>
    ///     Whether the view can be moved although a transaction is open: the tool shows something and waits for a click, with no
    ///     button held. The panel "Details" then shows its <see cref="IToolSettings" /> and lets a person change them.
    /// </summary>
    bool LeavesView(IMapContext context) => false;

    /// <summary>
    ///     Whether something may be said to the person beside a part while this tool is active, see <see cref="IMapContext.RoomForNotes" />. A tool that draws says no:
    ///     nothing should come up under the hand of somebody who draws.
    /// </summary>
    bool LeavesNotes(IMapContext context) => false;

    /// <summary>
    ///     The right mouse button was clicked in the view: gives up what the tool is making. False when there is nothing to
    ///     give up; the menu of the selection then opens.
    /// </summary>
    bool GiveUp(IMapContext context) => false;

    /// <summary>
    ///     What it has on the <see cref="IWheel" /> while it is in the hand: what its keys, scrolling and the panel "Details" can do now. The editor adds a slice that puts
    ///     the tool away. When it is empty, the wheel is for what is selected, as without a tool.
    /// </summary>
    /// <remarks>Called often while the wheel is open, so it is quick and changes nothing. The tool gets no input until the wheel has closed.</remarks>
    IReadOnlyList<WheelSlice> WheelOf(IMapContext context) => [];

    /// <summary>What else somebody might call it, for the search: a few words with spaces between, in the language of the person.</summary>
    string? OtherWords => null;
}

/// <summary>What a tool works with.</summary>
public interface IMapContext
{
    MapState State
    {
        get;
    }

    LevelDocument Document
    {
        get;
    }

    /// <summary>The session of the person at the screen.</summary>
    LevelSession Session
    {
        get;
    }

    ILevelEditor Editor
    {
        get;
    }

    ILevelDocuments Documents
    {
        get;
    }

    /// <summary>The operations there are at the moment. Read it again when needed: modules come and go.</summary>
    IReadOnlyList<OperationInfo> Operations
    {
        get;
    }

    /// <summary>
    ///     The view the mouse is in. While a mouse button is held it stays the one where the button went down, wherever the
    ///     mouse goes.
    /// </summary>
    MapView View
    {
        get;
    }

    /// <summary>Whether the mouse is in <see cref="View" />, or was when the held button went down.</summary>
    bool HasPointer
    {
        get;
    }

    /// <summary>
    ///     Whether a view shows a finished picture, see <see cref="Looks.ViewLookAttribute.IsFinished" />. Nothing is drawn over it and nothing in it
    ///     can be clicked or dragged. The editor asks this before it calls a tool, so only somebody who draws into other views than the one with
    ///     the mouse has to ask as well.
    /// </summary>
    bool IsFinished(string view);

    /// <summary>Whether marks for what has no shape of its own, such as joints, should stand out in a view. See <see cref="Looks.ViewLookAttribute.HasClearMarks" />.</summary>
    bool HasClearMarks(string view);

    /// <summary>Whether a note may stand in the views that nobody has asked for. Whoever wants to show one asks for every picture.</summary>
    NoteRoom RoomForNotes => NoteRoom.None;

    /// <summary>The distance between two places the mouse can put something, in metres; 0 while snapping is off.</summary>
    float GridStep
    {
        get;
    }

    /// <summary>
    ///     What there is to catch near a point of <see cref="View" />: corners, the middles of edges, centres, crossings, edges, and lines along
    ///     and square to them. In 3D only what can be seen. It comes before the grid. Null when nothing is near, and while the person holds
    ///     the key for no snapping. Whoever uses it says so with <see cref="Caught" />.
    /// </summary>
    MapCatch? Catch(Vector2 point, CatchOptions? options = null) => null;

    /// <summary>What the tool has caught and used in this frame. The editor marks it and writes a word beside it. The tool sets it on every update.</summary>
    MapCatch? Caught
    {
        get => null;
        set
        {
        }
    }

    /// <summary>
    ///     How many steps were scrolled in this frame for the tool that asked for it with <see cref="IMapTool.TakesScroll" />;
    ///     0 for all others. Positive is more: the wheel or the fingers went away from the hand. One notch of a wheel is one step, and
    ///     small movements on a touchpad are collected until they are one.
    /// </summary>
    int Scroll
    {
        get;
    }

    /// <summary>The box around the selected objects, or in Edit mode around what is picked. Null when there is nothing.</summary>
    LevelBounds? SelectionBounds
    {
        get;
    }

    /// <summary>What a click would select, so that it can be shown brighter. The tool sets it on every update.</summary>
    StableId Hovered
    {
        get;
        set;
    }

    /// <summary>In Edit mode: what a click would pick. The tool sets it on every update.</summary>
    IReadOnlyList<SolidElement> HoveredElements
    {
        get;
        set;
    }

    /// <summary>The outermost group an object is in, or the object itself.</summary>
    StableId RootOf(StableId id);

    /// <summary>
    ///     The visible objects under a point of <see cref="View" />, the most likely one first. In a flat view that is one
    ///     whose line is there, then the smallest one around the point; in 3D the nearest.
    /// </summary>
    IReadOnlyList<MapHit> Pick(Vector2 point);

    /// <summary>
    ///     The surface that somebody looks at under a point of <see cref="View" />, for putting something on it. Also a flat view
    ///     then has a depth. Where there is nothing, it is the ground, and in the front and side view the plane through the middle of
    ///     what is looked at; <see cref="MapHit.Id" /> is then <see cref="StableId.None" />.
    /// </summary>
    /// <param name="point">In the view.</param>
    /// <param name="counts">Which objects count. One looks through all others.</param>
    MapHit PickSurface(Vector2 point, Func<StableId, bool>? counts = null);

    /// <summary>
    ///     What a hand can take under a point of <see cref="View" /> while the level runs, or null: <see cref="MapHit.Mover" /> says what it is. Also what only a script has
    ///     made. In 3D it has to be what one sees there; in a flat view it is the nearest one that moves.
    /// </summary>
    MapHit? PickMover(Vector2 point);

    /// <summary>The visible objects in a rectangle of <see cref="View" />.</summary>
    /// <param name="from">One corner.</param>
    /// <param name="to">The opposite corner.</param>
    /// <param name="whole">True: only what is completely inside. False: also what the rectangle touches.</param>
    IReadOnlyList<StableId> PickInside(Vector2 from, Vector2 to, bool whole);

    /// <summary>
    ///     In Edit mode: what a click on a point of <see cref="View" /> can mean in the edited block, the most likely first.
    ///     In 3D that is only what can be seen. In a flat view things lie on top of each other: first all corners or edges
    ///     that are exactly there together, then each by itself, the one closest to the viewer first.
    /// </summary>
    IReadOnlyList<ElementHit> PickElements(Vector2 point, ElementKind kind);

    /// <summary>
    ///     Where the mouse was in <see cref="View" /> when something was opened over it, such as the wheel. What is chosen there is about what was
    ///     under the mouse then. Null when nothing is open.
    /// </summary>
    Vector2? OpenedAt => null;

    /// <summary>In Edit mode: what is in a rectangle of <see cref="View" />. In 3D only what can be seen, in a flat view at any depth.</summary>
    /// <param name="from">One corner.</param>
    /// <param name="to">The opposite corner.</param>
    /// <param name="kind">What to look for.</param>
    /// <param name="whole">True: only what is completely inside. False: also what has a line that the rectangle touches.</param>
    IReadOnlyList<SolidElement> PickElementsInside(Vector2 from, Vector2 to, ElementKind kind, bool whole);

    /// <summary>
    ///     Lets the selection, or what is picked in Edit mode, follow the mouse until the button is released. It is what the
    ///     Move key does, with the same axis keys, typed numbers and snapping, and it is one undo step. Call it when a press
    ///     has become a drag. The tool gets no input until it is over.
    /// </summary>
    /// <param name="from">Where the button went down, in the view.</param>
    /// <param name="at">What was grabbed there. In 3D it moves along the ground at this height.</param>
    /// <param name="axis">0, 1 or 2 to move only along x, y or z.</param>
    void BeginDrag(Vector2 from, Vector3 at, int? axis = null);

    /// <summary>
    ///     Lets one number of an operation follow the mouse, with no button held, until a click or Enter: how far a face is
    ///     pulled out, how wide a rim is. Numbers can be typed, scrolling goes one grid step at a time, it snaps to the grid, Esc or a right click takes all of it back,
    ///     and it is one undo step. When the number is 0 in the end, nothing has happened. The tool gets no input until it is over.
    /// </summary>
    /// <param name="amount">The operation, and how the mouse counts.</param>
    /// <param name="from">Where the mouse is now, in the view.</param>
    void BeginAmount(MapAmount amount, Vector2 from);

    /// <summary>
    ///     Runs a request for the person at the screen. The numbers are taken as they are, because the tool has snapped
    ///     them already. Null when it cannot be done; the reason is then shown in the line at the bottom.
    /// </summary>
    EditResult? Execute(object request);

    /// <summary>Like <see cref="Execute" />, for operations written as JSON.</summary>
    /// <param name="json">One operation or a list, see <see cref="ILevelEditor" />.</param>
    /// <param name="label">What the undo step is called. The name of the operation when it is left out.</param>
    EditResult? ExecuteJson(string json, string? label = null);

    /// <summary>Shows a sentence in the line at the bottom for a few seconds.</summary>
    void Say(string message, bool isProblem = false);
}

/// <summary>An object under the mouse.</summary>
/// <param name="Id">The object itself, not the group it is in.</param>
/// <param name="Point">Where, in the world. In a flat view its depth means nothing.</param>
/// <param name="OnLine">Whether one of its lines is there, and not only the area between them.</param>
/// <summary>Whether there is room for a note that nobody has asked for.</summary>
public enum NoteRoom
{
    /// <summary>No: somebody draws, moves something, drives, or works inside of a block.</summary>
    None,

    /// <summary>The one that is there can stay, but no other may come up: a button is held, or the camera moves.</summary>
    Same,

    /// <summary>Yes.</summary>
    New
}

public readonly record struct MapHit(StableId Id, Vector3 Point, bool OnLine)
{
    /// <summary>For something that has grown: the name of the <see cref="Levels.Piece" /> there. Null for everything else.</summary>
    public string? Piece
    {
        get;
        init;
    }

    /// <summary>What it moves with, when a hand can move it. Only known from <see cref="IMapContext.PickMover" />.</summary>
    public MotionId? Mover
    {
        get;
        init;
    }

    /// <summary>Away from the surface there, with length 1. Only known in 3D and from <see cref="IMapContext.PickSurface" />.</summary>
    public Vector3 Direction
    {
        get;
        init;
    }

    /// <summary>The id of the face there in the block's <see cref="Geometry.Solid" />. Only known where <see cref="Direction" /> is, and only for blocks.</summary>
    public int? Face
    {
        get;
        init;
    }
}

/// <summary>What one click can pick in Edit mode.</summary>
/// <param name="Elements">Usually one. Several when they lie exactly on top of each other in a flat view.</param>
/// <param name="Point">Where, in the world. In a flat view its depth means nothing.</param>
/// <param name="OnLine">Whether it is a corner or a line there, and not the area of a face. Only then may a drag pick it by itself.</param>
public readonly record struct ElementHit(IReadOnlyList<SolidElement> Elements, Vector3 Point, bool OnLine);
