//
// IMapTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Layer.Levels.Map;

/// <summary>
///     Something the mouse does in the views of the map editor: select, draw a block. Every class that implements this is
///     found by the module scan and gets a button in the tool bar.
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
///         <b>State.</b> A tool may remember a drag in fields: when its module is replaced in the middle of one, the open
///         transaction is rolled back and the drag is over. What should outlive that belongs in <see cref="MapState" /> or
///         the <see cref="LevelSession" />.
///     </para>
///     <para>
///         <b>Edit mode</b>, working on the faces and corners of one solid, will be a tool like these: its selection is
///         already in <see cref="LevelSelection" />, its operations exist, and the Tab key is kept free for it.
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

    /// <summary>For the tool bar.</summary>
    string Title
    {
        get;
    }

    /// <summary>For the tool bar. Without one, the first letter of the title stands for it.</summary>
    PanelIcon? Icon => null;

    /// <summary>
    ///     The key that chooses it, until the person sets another one: the key binding is called <c>map.tool.</c> and then
    ///     <see cref="Id" />.
    /// </summary>
    Key Shortcut
    {
        get;
    }

    /// <summary>Its place in the tool bar, smallest first.</summary>
    int Order
    {
        get;
    }

    /// <summary>What can be done right now, for the status bar.</summary>
    string Hint(IMapContext context);

    /// <summary>Reacts to one frame of input.</summary>
    void Update(IMapContext context, InputFrame input);

    /// <summary>Draws over one view. Called for every visible view; <see cref="IMapPainter.View" /> says which.</summary>
    void Draw(IMapContext context, IMapPainter painter);

    /// <summary>Stops what it is doing, because another tool was chosen or another level is shown.</summary>
    void Cancel(IMapContext context);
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

    /// <summary>The distance between two places the mouse can put something, in metres; 0 while snapping is off.</summary>
    float GridStep
    {
        get;
    }

    /// <summary>The box around the selected objects, or null.</summary>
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

    /// <summary>The outermost group an object is in, or the object itself.</summary>
    StableId RootOf(StableId id);

    /// <summary>
    ///     The visible objects under a point of <see cref="View" />, the most likely one first. In a flat view that is one
    ///     whose line is there, then the smallest one around the point; in 3D the nearest.
    /// </summary>
    IReadOnlyList<MapHit> Pick(Vector2 point);

    /// <summary>The visible objects in a rectangle of <see cref="View" />.</summary>
    /// <param name="from">One corner.</param>
    /// <param name="to">The opposite corner.</param>
    /// <param name="whole">True: only what is completely inside. False: also what the rectangle touches.</param>
    IReadOnlyList<StableId> PickInside(Vector2 from, Vector2 to, bool whole);

    /// <summary>
    ///     Runs a request for the person at the screen. The numbers are taken as they are, because the tool has snapped
    ///     them already. Null when it cannot be done; the reason is then shown in the status bar.
    /// </summary>
    EditResult? Execute(object request);

    /// <summary>Like <see cref="Execute" />, for operations written as JSON.</summary>
    EditResult? ExecuteJson(string json);

    /// <summary>Shows a sentence in the status bar for a few seconds.</summary>
    void Say(string message, bool isProblem = false);
}

/// <summary>An object under the mouse.</summary>
/// <param name="Id">The object itself, not the group it is in.</param>
/// <param name="Point">Where, in the world. In a flat view its depth means nothing.</param>
/// <param name="OnLine">Whether one of its lines is there, and not only the area between them.</param>
public readonly record struct MapHit(StableId Id, Vector3 Point, bool OnLine);
