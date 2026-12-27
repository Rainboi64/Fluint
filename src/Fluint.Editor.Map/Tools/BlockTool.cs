//
// BlockTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Editor.Map.Panels;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>
///     Draws new blocks. A drag makes a rectangle, clicks make the corners of any other outline. What was drawn is then pulled up, or
///     into the block it was drawn on, which cuts a hole. Only beside everything in a flat view the new block is there at once.
/// </summary>
/// <remarks>
///     <para>
///         This file has the box and its handles, <c>BlockTool.Sketch.cs</c> the lines and the pulling,
///         <c>BlockTool.Counts.cs</c> how many corners it has.
///     </para>
///     <para>
///         The block is built when the mouse is released. Until something ends that, the same block can still be adjusted, with
///         its handles and in the panel: every adjustment builds it again in place of the first time
///         (<see cref="ILevelEditor.Amend" />). So there is one undo step, and no transaction stays open while the person thinks.
///     </para>
///     <para>
///         <see cref="MapState.PendingBlock" /> is a box that is not built: the one under the mouse, or one that is too small
///         for its shape.
///     </para>
/// </remarks>
public sealed partial class BlockTool(ILocalizationManager? texts = null) : IMapTool, IShapeBuilder
{
    public const string ToolId = "block";

    // The request that was built or refused last. Only another one is worth trying.
    private string _asked = "";
    private Built? _built;
    private Drag _drag;
    private BoxHandle? _handle;
    private BoxHandle? _hotHandle;
    private GizmoPart? _hotPart;
    private GizmoPart? _part;
    private ShapePreview? _preview;
    private string _previewOf = "";
    private long _revision;
    private LevelBounds _startBounds;
    private Vector3 _startPoint;

    private enum Drag
    {
        None,
        Draw,
        Move,
        Stretch
    }

    /// <summary>The block that can still be adjusted.</summary>
    /// <param name="Step">Its undo step. As long as that is the newest one, the person has done nothing else.</param>
    /// <param name="Box">The box it was built in.</param>
    /// <param name="Name">What it is called.</param>
    /// <param name="Selection">The selection it was given.</param>
    private sealed record Built(LevelUndoStep Step, LevelBounds Box, string Name, LevelSelection Selection);

    public string Id => ToolId;

    public string Title => "Block";

    public PanelIcon Icon => Icons.Block;

    public Key Shortcut => Key.B;

    public int Order => 10;

    public string Hint(IMapContext context)
    {
        var shape = Shapes.TitleOf(context.State.Shape).ToLowerInvariant();
        var keys = MapKeys.Of(context);
        return _sketch != null ? SketchHint(context)
            : _drag == Drag.Draw && !_isClick && CanCount(context) ? CountHint(context)
            : _isOverBlock && context.HasPointer && _counting == Counted.Nothing
                ? texts.Text("block.hint.on", "Drag, or click the corners: draw on this block. Then scroll down or type a minus to cut into it, up to build on it")
                  + (context.View.IsFlat ? "" : "   " + texts.Text("block.hint.face", "Double click: pull the face"))
            : Adjusted(context) != null
                ? $"{(CanScrollDepth(context) && _counting == Counted.Nothing ? texts.Text("block.hint.depth", "Scroll or digits: how deep it is, - for the other way") + "   " : "")}{(CanCount(context) ? CountHint(context) + "   " : "")}Drag its handles in any view, or change it in the panel   {MapKeys.Command}: no snapping   {keys.NameOf(MapKeys.Build)}: done   {keys.NameOf(MapKeys.Undo)}: take it away"
            : context.State.PendingBlock != null
                ? $"Not built yet. Drag its handles or change it in the panel   {keys.NameOf(MapKeys.Cancel)}: throw it away"
                : context.View.IsFlat ? texts.Text("block.hint.flat", "Drag: a {0}   Click the corners: any other shape", shape)
                    : texts.Text("block.hint.3d", "Drag: a {0}   Click the corners: any other shape, on the ground or on a block   Double click a face: pull it", shape);
    }

    public string? OtherWords => texts.Text("tool.block.words", "box cube draw build");

    public IReadOnlyList<PanelAction> ActionsOf(IMapContext context)
    {
        var all = new List<PanelAction>();
        if (_sketch != null)
        {
            all.Add(ToolKeys.GiveUp(context, texts, texts.Text("now.lines.give_up", "Give the lines up")));
            all.Add(LineDrawing.Back(context, texts, _length));
            all.Add(ToolKeys.Done(context, texts, texts.Text("now.lines.close", "Close the shape")));
            all.AddRange(_length.Actions(texts, texts.Text("now.length", "Exact length of this line"), texts.Text("now.length.short", "Length"), true));
            return all;
        }

        if (_drag != Drag.None)
        {
            return [ToolKeys.GiveUp(context, texts, texts.Text("now.escape.doing", "Put it back"))];
        }

        if (CanCount(context))
        {
            all.Add(ToolKeys.Counts(context, texts));
        }

        all.AddRange(CountActions(context));
        if (Adjusted(context) != null || context.State.PendingBlock != null)
        {
            all.Add(ToolKeys.Done(context, texts));
        }

        return all;
    }

    private IEnumerable<PanelAction> CountActions(IMapContext context)
    {
        return _counting == Counted.Nothing ? []
            : _count.Actions(texts, texts.Text("now.number", "How many of them"), texts.Text("now.number.short", "Number"), true)
                .Concat(_counting == Counted.Parts ? ToolKeys.Along(context, texts) : []);
    }

    public IReadOnlyList<WheelSlice> WheelOf(IMapContext context)
    {
        if (context is not MapController map)
        {
            return [];
        }

        const string more = "create_stairs", grid = "grid";
        var shapes = Shapes.Of(map.Operations);
        var slices = new List<WheelSlice?>
        {
            Shape(Box, texts.Text("wheel.box", "Box"), Key.B, WheelPlace.Up), Shape("create_room", texts.Text("wheel.room", "Room"), Key.R, WheelPlace.UpRight),
            Shape("create_cylinder", texts.Text("wheel.cylinder", "Cylinder"), Key.C, WheelPlace.Right), Shape(more, texts.Text("wheel.stairs", "Stairs"), Key.S, WheelPlace.DownRight),
            Shape("create_arch", texts.Text("wheel.arch", "Arch"), Key.A) is { } arch ? arch with { Behind = "create_room" } : null,
            Shape(EditSlices.Roof, texts.Text("wheel.roof", "Roof"), Key.O) is { } roof ? roof with { Behind = "create_room" } : null,
            Shape(EditSlices.Door, texts.Text("wheel.door", "Door"), Key.D) is { } door ? door with { Behind = "create_room" } : null,
            Shape(EditSlices.Opening, texts.Text("wheel.window", "Window"), Key.W) is { } window ? window with { Behind = "create_room" } : null
        };
        // Whatever else a module can build, in the order of the panel.
        var others = shapes.Where(shape => slices.All(slice => slice?.Id != shape.Name)).ToList();
        var letters = WheelChoices.LettersOf(others.Select(shape => TitleOf(shape.Name)), Key.S);
        slices.AddRange(others.Select((shape, index) => Shape(shape.Name, TitleOf(shape.Name), letters[index]) is { } slice ? slice with { Behind = more } : null));
        slices.AddRange(map.MaterialMenu.Slices(WheelPlace.Down, name =>
        {
            context.State.Material = name;
            Rebuild(context);
        }, name => name == context.State.Material));
        if (CanCountCorners(context))
        {
            var isOwn = OwnCount(context) != null;
            var problem = isOwn || CanCount(context) ? null : texts.Text("wheel.corners.first", "Draw a block first. Then it can have any number of corners.");
            var (now, least, most) = CountNow(context);
            int[] numbers = isOwn ? [3, 4, 6, 8, 12, 16, 24, 32] : [3, 4, 5, 6, 8, 12, 32];
            slices.Add(WheelWords.Count(texts, WhatIsCounted(context) is var what ? char.ToUpper(what[0], CultureInfo.CurrentCulture) + what[1..] : null, problem) with { Action = MapKeys.Counts });
            slices.AddRange(WheelChoices.Of(WheelWords.CountId, [.. numbers.Where(number => number >= least && number <= most)], now, count => SetCount(context, count)));
        }

        slices.Add(new WheelSlice(grid, texts.Text("wheel.grid", "Grid"), Key.G, null) { Place = WheelPlace.Left });
        slices.AddRange(WheelChoices.Of(grid, new (float Size, Key Letter)[] { (0.05f, Key.D5), (0.1f, Key.D1), (0.25f, Key.D2), (0.5f, Key.D3), (1, Key.D0), (2, Key.D4) }
            .Select(one => (Snapping.Number(one.Size), Snapping.Metres(one.Size), one.Letter, one.Size)), size => Math.Abs(size - context.Session.Grid.Size) < 1e-4f, map.Actions.SetGrid));
        return [.. slices.OfType<WheelSlice>()];

        string TitleOf(string name)
        {
            return texts.Text($"shape.{name}", Shapes.TitleOf(name));
        }

        WheelSlice? Shape(string name, string title, Key letter, WheelPlace? place = null)
        {
            return shapes.Concat(Shapes.OnWalls(map.Operations)).All(shape => shape.Name != name) ? null : new WheelSlice(name, title, letter, () =>
            {
                // What is built already is done. Whoever wants to change its shape has Details for that.
                if (Adjusted(context) != null && context.State.Shape != name)
                {
                    Finish(context);
                }

                context.State.Shape = name;
                Rebuild(context);
            }) { Place = place, IsSet = context.State.Shape == name };
        }
    }

    public void Update(IMapContext context, InputFrame input)
    {
        _sinceClick += input.Time;
        if (_pull != null)
        {
            AfterPull(context); // The tool gets no input until the pulling is over, so now it is.
        }

        Watch(context);
        var state = context.State;
        var keys = MapKeys.Of(context);
        if (_sketch != null)
        {
            UpdateSketch(context, input);
            return;
        }

        if (_drag == Drag.None)
        {
            Hover(context, input);
            if (!Count(context, input) && CanScrollDepth(context))
            {
                ChangeDepth(context, input);
            }

            if (keys.IsPressed(input, MapKeys.Build, true))
            {
                if (Adjusted(context) != null)
                {
                    Finish(context);
                }
                else if (state.PendingBlock is { } box)
                {
                    _asked = "";
                    Adjust(context, box);
                    SayProblem(context);
                }

                input.ConsumeKeyboard();
            }
            else if (keys.IsPressed(input, MapKeys.Cancel, true))
            {
                // The second Esc leaves the tool.
                if (BoxOf(context) == null)
                {
                    state.Tool = SelectTool.ToolId;
                }

                Finish(context);
                input.ConsumeKeyboard();
            }

            if (context.HasPointer && input.IsMouseButtonJustPressed(MouseButton.Left))
            {
                Press(context, input.Pointer);
                input.ConsumeMouse();
            }

            return;
        }

        if (keys.IsPressed(input, MapKeys.Cancel, true))
        {
            PutBack(context);
            input.ConsumeAll();
            return;
        }

        // Until the hand has moved it may be a click, which sets the first point of a line.
        _isClick &= Vector2.Distance(input.Pointer, _pressed) < SelectTool.DragThreshold;
        var step = context.GridStep;
        if (_isClick)
        {
            if (!input.Raw.IsMouseButtonHeld(MouseButton.Left))
            {
                (_drag, _handle, _part) = (Drag.None, null, null);
                BeginSketch(context); // Also on a handle: a corner of the block is a good place to begin at.
            }

            input.ConsumeMouse();
            return;
        }

        if (_drag == Drag.Draw)
        {
            Count(context, input);
            DrawOnPlane(context, input);
        }

        if (_drag == Drag.Draw && !IsPulled(context))
        {
            if (context.Scroll != 0 && _counting == Counted.Nothing)
            {
                state.LastBlock = Deeper(context, state.LastBlock, input);
            }

            DrawRectangle(context, input.Pointer, step);
        }
        else if (_drag != Drag.Draw && PointAt(context, input.Pointer) is { } point)
        {
            var by = point - _startPoint;
            var except = new CatchOptions { Except = Current(context)?.Selection.Objects.ToHashSet() };
            var box = _drag == Drag.Move ? Moved(_startBounds, Snapping.SnapMove(_startBounds, by, step))
                : _part is { } part ? BoxHandles.Pull(context, _startBounds, part.Axis, part.Sign, by[part.Axis], input.Pointer, _pressed, except)
                : BoxHandles.Drag(context, _startBounds, _handle!.Value, by, input.Pointer, _pressed, except);
            if (Adjusted(context) != null)
            {
                Adjust(context, box);
            }
            else
            {
                state.PendingBlock = box;
            }
        }

        if (!input.Raw.IsMouseButtonHeld(MouseButton.Left))
        {
            var isPulled = _drag == Drag.Draw && IsPulled(context);
            _drag = Drag.None;
            if (isPulled)
            {
                PullRectangle(context, input.Pointer);
                input.ConsumeMouse();
                return;
            }

            (_plane, _rectangle) = (null, null);
            if (state.PendingBlock is { } box)
            {
                Adjust(context, box);
                SayProblem(context);
            }
        }

        input.ConsumeMouse();
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        DrawSketch(context, painter);
        if (BoxOf(context) is not { } box)
        {
            return;
        }

        // What is built is in the picture already. Its handles look like those of the selection, which it is.
        var preview = context.State.PendingBlock == null ? null : Preview(context, box);
        var color = preview == null ? ThemeColor.Accent : preview.Problem == null ? ThemeColor.Pending : ThemeColor.Problem;
        foreach (var (from, to) in preview?.Lines ?? [])
        {
            painter.Line(from, to, color, 2);
        }

        var isHere = painter.View.Id == context.View.Id;
        if (painter.View.IsFlat)
        {
            var (min, max) = BoxHandles.Rectangle(painter.View, box);
            painter.Rectangle(min, max, color, true);
            BoxHandles.Draw(painter, box, isHere ? _handle ?? _hotHandle : null, color);
        }
        else
        {
            if (preview?.Problem != null)
            {
                DrawFrame(painter, box, color);
            }

            SpatialGizmo.Draw(painter, box, MapGizmo.Resize, isHere ? _part ?? _hotPart : null);
        }

        Dimensions.Draw(painter, box, color);
        DrawCounts(context, painter, box);
        DrawDepth(context, painter, box);
    }

    public void Cancel(IMapContext context)
    {
        if (_drag != Drag.None)
        {
            PutBack(context);
        }

        (_sketch, _pull) = (null, null);
        Finish(context);
    }

    /// <summary>What a box would become.</summary>
    public ShapePreview Preview(IMapContext context, LevelBounds box)
    {
        var request = Whole(context, box); // Dividing it changes nothing about its shape.
        if (_preview == null || request != _previewOf)
        {
            _previewOf = request ?? "";
            _preview = request == null
                ? new ShapePreview([], OnWall(context) != null ? DrawOnWall : $"There is no shape \"{context.State.Shape}\".")
                : ShapePreview.Of(context.Documents, context.Editor, request);
        }

        return _preview;
    }

    /// <summary>The box that has the handles.</summary>
    public LevelBounds? BoxOf(IMapContext context)
    {
        return context.State.PendingBlock ?? Current(context)?.Box;
    }

    public string? Adjusted(IMapContext context)
    {
        return Current(context)?.Name;
    }

    public string? ProblemOf(IMapContext context)
    {
        return context.State.PendingBlock is { } box ? Preview(context, box).Problem : null;
    }

    public void Change(IMapContext context, LevelBounds box)
    {
        if (_drag == Drag.None)
        {
            Adjust(context, box);
        }
    }

    private Built? Current(IMapContext context)
    {
        return _built != null && ReferenceEquals(context.Session.History.Undo.LastOrDefault(), _built.Step) ? _built : null;
    }

    /// <summary>
    ///     Builds the box, or builds the block that is there again so that it fills the box. When that cannot be done, the box
    ///     stays as <see cref="MapState.PendingBlock" /> and the block as it was.
    /// </summary>
    private void Adjust(IMapContext context, LevelBounds box)
    {
        var state = context.State;
        var request = Request(context, box) ?? "";
        if (request == _asked)
        {
            return;
        }

        _asked = request;
        state.PendingBlock = box;
        if (Preview(context, box).Problem != null)
        {
            return;
        }

        var session = context.Session;
        var before = Current(context);
        if ((before == null ? Execute(context, request) : Amend(context, request)) == null)
        {
            // The line at the bottom says why. A new box stays, to be corrected; one that is built stays as it is.
            if (before != null)
            {
                Finish(context);
            }

            return;
        }

        Remember(context, box, before);
        if (before == null)
        {
            context.Say($"Built {_built!.Name}. Adjust it, or draw the next one.");
        }
    }

    /// <summary>What the newest undo step has built can now be adjusted.</summary>
    /// <param name="before">What it was before, when it was built again.</param>
    private void Remember(IMapContext context, LevelBounds box, Built? before)
    {
        var (session, state) = (context.Session, context.State);
        state.LastBlock = box;
        state.PendingBlock = null;
        var step = session.History.Undo[^1];
        var made = SelectTool.Outermost(context, step.Changes.Where(change => change.Kind == ChangeKind.EntityCreated).Select(change => change.EntityId));
        var isSelected = before == null || ReferenceEquals(session.Selection, before.Selection); // Or the person chose something else.
        if (isSelected)
        {
            session.Selection = made;
        }

        var name = made.Objects.Select(id => context.Document.Registry.TryGetEntity(id, out var entity) ? context.Document.NameOf(entity) : null)
            .FirstOrDefault() ?? Shapes.TitleOf(state.Shape);
        _built = new Built(step, box, name, isSelected ? made : before!.Selection);
        _revision = context.Document.Revision;
    }

    // A list of steps has no name of its own in the history.
    private static EditResult? Execute(IMapContext context, string request)
    {
        return context.ExecuteJson(request, request[0] == '[' ? context.State.Shape : null);
    }

    private static EditResult? Amend(IMapContext context, string request)
    {
        // The numbers are snapped already, or the person holds the key that switches it off.
        var session = context.Session;
        var grid = session.Grid;
        session.Grid = grid with { Snap = false };
        var result = context.Editor.Amend(session, request);
        session.Grid = grid;
        if (result.Ok)
        {
            return result;
        }

        context.Say($"{result.Error!.Message} {result.Error.Hint}".TrimEnd(), true);
        return null;
    }

    /// <summary>Notices what ends the adjusting although the person did nothing here.</summary>
    private void Watch(IMapContext context)
    {
        if (_built == null)
        {
            // A command has chosen another shape. That alone builds nothing.
            _asked = _drag == Drag.None && context.State.PendingBlock is { } pending ? Request(context, pending) ?? "" : _asked;
            return;
        }

        if (Current(context) == null || Request(context, BoxOf(context)!.Value) != _asked)
        {
            Finish(context); // Undone, or something else was done to the level. Or a command has chosen another shape.
            return;
        }

        var document = context.Document;
        if (document.Revision == _revision)
        {
            return;
        }

        _revision = document.Revision;
        var changes = _built.Step.Changes;
        foreach (var id in changes.Where(change => change.Kind == ChangeKind.EntityCreated).Select(change => change.EntityId))
        {
            var isThere = document.Registry.TryGetEntity(id, out var entity);
            var left = changes.Where(change => change.EntityId == id && change.TypeName != null).ToDictionary(change => change.TypeName!, change => change.NewValue!);
            var now = isThere ? document.Registry.GetComponents(entity) : [];
            if (!isThere || now.Count != left.Count || now.Any(component => !left.TryGetValue(component.TypeName, out var value) || !value.Equals(component.Value)))
            {
                context.Say($"Somebody else {(isThere ? "changed" : "deleted")} {(isThere ? document.NameOf(entity) : _built.Name)}, so it is no longer adjusted here.");
                Finish(context);
                return;
            }
        }
    }

    /// <summary>The end of a drag that is not wanted.</summary>
    private void PutBack(IMapContext context)
    {
        var drag = _drag;
        _drag = Drag.None;
        if (drag == Drag.Draw)
        {
            (context.State.PendingBlock, context.State.LastBlock) = (null, _lastBlock);
            (_plane, _rectangle, _counting) = (null, null, Counted.Nothing);
            _counts = _built == null ? BlockCounts.Plain : _counts;
        }
        else if (Current(context) != null)
        {
            Adjust(context, _startBounds);
        }
        else
        {
            context.State.PendingBlock = _startBounds;
        }
    }

    /// <summary>The block stays as it is built, and what is not built is thrown away.</summary>
    private void Finish(IMapContext context)
    {
        context.State.PendingBlock = null;
        _built = null;
        _asked = "";
        _drag = Drag.None;
        (_handle, _part, _hotHandle, _hotPart) = (null, null, null, null);
        (_outline, _towards, _drawnAlong, _plane, _rectangle) = (null, null, null, null, null);
        (_counts, _frame, _isFree, _counting) = (BlockCounts.Plain, null, false, Counted.Nothing);
        _length.Clear();
    }

    private void SayProblem(IMapContext context)
    {
        if (ProblemOf(context) is { } problem)
        {
            context.Say(problem, true);
        }
    }

    /// <summary>What builds the block into a box.</summary>
    private string? Request(IMapContext context, LevelBounds box)
    {
        return Whole(context, box) is { } request ? Divided(request, box, _outline) : null;
    }

    /// <summary>The same before it is divided.</summary>
    private string? Whole(IMapContext context, LevelBounds box)
    {
        // Another shape from the panel takes the place of what was drawn with lines.
        if (_outline is { } drawn && drawn.Shape == context.State.Shape)
        {
            return drawn.Request(context, box, _isFree ? null : _counts.Corners, _frame?.Up ?? Vector3.UnitY);
        }

        if (context.State.Shape == Box && _counts.Corners is not (null or EvenOutline.Rectangle))
        {
            return Rectangle(_frame ?? SketchPlane.Through(Vector3.Zero, Vector3.UnitY), box, context.State.Shape).Request(context, box, _counts.Corners, _frame?.Up ?? -Vector3.UnitZ);
        }

        var shape = Shapes.Of(context.Operations).FirstOrDefault(shape => shape.Name == context.State.Shape);
        return shape == null ? null : Shapes.Request(context.State, shape, box, _towards);
    }

    private void Hover(IMapContext context, InputFrame input)
    {
        (_hotHandle, _hotPart, _dot, _isOverBlock) = (null, null, null, false);
        if (context.HasPointer && BoxOf(context) is { } box && input.MouseAvailable)
        {
            _hotHandle = context.View.IsFlat ? BoxHandles.At(context.View, box, input.Pointer) : null;
            _hotPart = context.View.IsFlat ? null : SpatialGizmo.At(context.View, box, MapGizmo.Resize, input.Pointer);
        }

        if (context.HasPointer && input.MouseAvailable && _hotHandle == null && _hotPart == null && SketchPlane.Under(context, input.Pointer) is var plane)
        {
            _dot = plane.FirstPoint(context, input.Pointer, true) is { } first ? plane.ToWorld(first) : null;
            _isOverBlock = plane.Block != StableId.None;
        }
    }

    private void Press(IMapContext context, Vector2 pointer)
    {
        (_handle, _part) = (_hotHandle, _hotPart);
        (_pressed, _isClick, _dot, _lastBlock) = (pointer, true, null, context.State.LastBlock);
        if (BoxOf(context) is { } box)
        {
            _startBounds = box;
            // On what is built one can draw. What is not built yet has no surface, so there is nothing to do with it but move it.
            var isInside = context.View.IsFlat && context.State.PendingBlock != null && BoxHandles.IsInside(context.View, box, pointer);
            if ((_handle != null || _part != null || isInside) && PointAt(context, pointer) is { } grabbed)
            {
                _startPoint = grabbed;
                _drag = _handle != null || _part != null ? Drag.Stretch : Drag.Move;
                return;
            }
        }

        _drag = Drag.Draw;
        (_drawn, _counting) = (BlockCounts.Plain, Counted.Nothing);
        _startPoint = context.View.ToWorld(pointer);
        _plane = SketchPlane.Under(context, pointer);
    }

    private void DrawRectangle(IMapContext context, Vector2 pointer, float step)
    {
        // Nothing happens until the rectangle has an area, so that a click does not end the adjusting of the last block.
        var depth = (int)context.View.Depth;
        var from = context.Catch(_pressed)?.Point ?? Snapping.Snap(_startPoint, step);
        context.Caught = context.Catch(pointer);
        var to = context.Caught?.Point ?? Snapping.Snap(context.View.ToWorld(pointer), step);
        var size = to - from;
        var least = step > 0 ? step * 0.5f : 0.01f;
        if (Math.Abs(size[(int)context.View.Across]) < least || Math.Abs(size[(int)context.View.Along]) < least)
        {
            return;
        }

        var (min, max) = (Vector3.Min(from, to), Vector3.Max(from, to));
        min[depth] = context.State.LastBlock.Min[depth];
        max[depth] = context.State.LastBlock.Max[depth];
        context.State.PendingBlock = new LevelBounds(min, max);
        (_built, _asked, _outline, _towards, _drawnAlong) = (null, "", null, null, context.View.Depth);
        (_counts, _frame, _isFree) = (_drawn, _plane, false);
    }

    private Vector3? PointAt(IMapContext context, Vector2 pointer)
    {
        return context.View.IsFlat ? context.View.ToWorld(pointer)
            : _part is { } part && SpatialGizmo.AlongAxis(context.View.RayAt(pointer), _startBounds.Center, part.Axis) is { } distance
                ? _startBounds.Center + ((LevelAxis)part.Axis).ToVector() * distance
                : null;
    }

    private static LevelBounds Moved(LevelBounds box, Vector3 by)
    {
        return new LevelBounds(box.Min + by, box.Max + by);
    }

    private static void DrawFrame(IMapPainter painter, LevelBounds box, ThemeColor color)
    {
        var corners = box.Corners();
        for (var i = 0; i < 8; i++)
        {
            for (var bit = 1; bit < 8; bit <<= 1)
            {
                if ((i & bit) == 0)
                {
                    painter.Line(corners[i], corners[i | bit], color);
                }
            }
        }
    }
}
