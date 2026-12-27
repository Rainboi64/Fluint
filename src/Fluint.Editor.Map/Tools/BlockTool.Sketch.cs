//
// BlockTool.Sketch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Tools;

// Lines that close to a shape, and pulling what was drawn. Nothing of it is in the level before it is pulled: the
// lines are only here, and give nothing to undo.
public sealed partial class BlockTool
{
    // A press this many seconds after the click before it, and no further away than this, is a double click.
    private const double DoubleClick = 0.4;
    private const float DoubleClickReach = 8;

    // A hole that goes right through ends this far behind the block, so that no thin skin is left by rounding.
    private const float Behind = 0.01f;

    // A length of a line, or the depth of a block that was just drawn in a flat view.
    private readonly TypedNumber _length = new();

    // The block goes away from the viewer from this plane, not towards them.
    private (int Axis, float At)? _behind;
    private Vector3? _dot;
    private LevelAxis? _drawnAlong;
    private bool _isClick;
    private bool _isOverBlock;
    private LevelBounds _lastBlock;

    // How far something was last pulled in a flat view. The next one begins like that. Negative: into a block, infinitely: right through.
    private float? _lastPull;
    private Outline? _outline;
    private SketchPlane? _plane;
    private Vector2 _pointer;
    private Vector2 _pressed;
    private Pull? _pull;
    private (Vector2 From, Vector2 To)? _rectangle;
    private double _sinceClick = double.MaxValue;
    private Sketch? _sketch;
    private LevelAxis? _towards;

    /// <summary>A block that was drawn with lines.</summary>
    /// <param name="Points">The corners, in the world.</param>
    /// <param name="By">How far it was pulled.</param>
    /// <param name="Shape">What was chosen in the panel then.</param>
    private sealed record Outline(ImmutableArray<Vector3> Points, Vector3 By, string Shape)
    {
        public LevelBounds Box { get; } = LevelBounds.Around([.. Points, .. Points.Select(point => point + By)])!.Value;

        /// <summary>The operation that builds it so that it fills a box.</summary>
        /// <param name="context">Knows the material.</param>
        /// <param name="box">To fill.</param>
        /// <param name="corners">When the points are a rectangle: how many corners the outline in it has.</param>
        /// <param name="up">Away from the side of the rectangle that a side of the outline lies on.</param>
        public string Request(IMapContext context, LevelBounds box, int? corners = null, Vector3 up = default)
        {
            var (points, by) = In(box);
            var material = context.State.Material;
            return corners is null or EvenOutline.Rectangle
                ? LevelJson.Serialize(new { op = "create_prism", points, by, material })
                : LevelJson.Serialize(new { op = "create_prism", points = FromBelow(points, up), by, corners, material });
        }

        /// <summary>The same outline when it fills another box.</summary>
        public (IReadOnlyList<Vector3> Points, Vector3 By) In(LevelBounds box)
        {
            var (size, scale) = (Box.Size, Vector3.One);
            for (var axis = 0; axis < 3; axis++)
            {
                // Exactly 1 when nothing was changed, so that no point moves by rounding.
                scale[axis] = box.Size[axis] == size[axis] ? 1 : box.Size[axis] / size[axis];
            }

            return ([.. Points.Select(point => box.Min + (point - Box.Min) * scale)], By * scale);
        }
    }

    /// <summary>What is being pulled with <see cref="IMapContext.BeginAmount" />.</summary>
    /// <param name="Before">The newest undo step then. When it still is afterwards, nothing has come of it.</param>
    /// <param name="Block">The block it is drawn on.</param>
    /// <param name="Built">For a height: the box and the outline of what is built. Null when only <paramref name="Block" /> is changed.</param>
    private sealed record Pull(LevelUndoStep? Before, StableId Block, Func<float, (LevelBounds Box, Outline? Outline)?> Built)
    {
        /// <summary>In a flat view: this deep it is right through the block. Null when the view shows the depth.</summary>
        public float? Through
        {
            get;
            set;
        }

        /// <summary>The way it is pulled.</summary>
        public Vector3 Normal
        {
            get;
            init;
        }

        public float Amount
        {
            get;
            set;
        }
    }

    public bool TakesScroll(IMapContext context)
    {
        return _sketch != null ? context.View.Id == _sketch.View : _drag == Drag.Draw ? _counting != Counted.Nothing || !IsPulled(context)
            : _drag == Drag.None && ((_counting != Counted.Nothing && context.HasPointer && BoxOf(context) != null) || CanScrollDepth(context));
    }

    public bool GiveUp(IMapContext context)
    {
        if (_sketch == null)
        {
            return false;
        }

        _sketch = null;
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------
    // The lines
    // ---------------------------------------------------------------------------------------------------------

    private string SketchHint(IMapContext context)
    {
        var keys = MapKeys.Of(context);
        return _sketch is { Closes: true }
            ? texts.Text("block.hint.close", "Click: close the shape   Scroll: bend the last line   {0}: give up", keys.NameOf(MapKeys.Cancel))
            : texts.Text("block.hint.lines", "Click: next point   Scroll: bend the line   Digits: exact length   {0}: close   Backspace: one point back   {1}: no snapping   {2}: give up",
                keys.NameOf(MapKeys.Build), MapKeys.Command, keys.NameOf(MapKeys.Cancel));
    }

    private void BeginSketch(IMapContext context)
    {
        var plane = _plane ?? SketchPlane.Under(context, _pressed);
        var first = plane.FirstPoint(context, _pressed);
        Finish(context);
        if (first is not { } start)
        {
            return; // Above the horizon.
        }

        _sketch = new Sketch(plane, start, context.View.Id);
        _sinceClick = 0;
        _length.Clear();
        context.Session.Selection = LevelSelection.Empty; // Its marks would lie on top of the lines.
        context.Say(""); // So that the line at the bottom shows the keys.
    }

    private void UpdateSketch(IMapContext context, InputFrame input)
    {
        var (sketch, keys) = (_sketch!, MapKeys.Of(context));
        if (keys.IsPressed(input, MapKeys.Cancel, true))
        {
            _sketch = null;
            input.ConsumeAll();
            return;
        }

        if (keys.IsPressed(input, MapKeys.Undo) || (_length.Text.Length == 0 && input.IsKeyJustPressed(Key.Backspace)))
        {
            _length.Clear();
            if (!sketch.Back())
            {
                _sketch = null;
            }

            input.ConsumeAll();
            return;
        }

        if (_length.Take(input, true))
        {
            input.ConsumeKeyboard();
        }

        if (!context.State.Views.ContainsKey(sketch.View) && context.HasPointer)
        {
            sketch.View = context.View.Id;
        }

        var isHere = context.HasPointer && context.View.Id == sketch.View;
        if (isHere)
        {
            _pointer = input.Pointer;
            context.Caught = sketch.Follow(context.View, input.Pointer, context.GridStep, input.Raw.IsCommandHeld(), _length.Value, sketch.Plane.Catch(context, input.Pointer, sketch.Last));
            sketch.Bend += context.Scroll * Snapping.ScrollStep(context, input.Raw.IsShiftHeld()) / 2;
        }

        if (keys.IsPressed(input, MapKeys.Build, true))
        {
            input.ConsumeKeyboard();
            if (_length.Text.Length > 0 && !sketch.Closes)
            {
                AddPoint(context, sketch);
            }
            else
            {
                Close(context, sketch, sketch.Closes, input.Pointer);
            }
        }
        else if (context.HasPointer && input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            input.ConsumeMouse();
            if (!isHere)
            {
                context.Say(texts.Text("block.other_view", "The lines go on in the view where you began. {0} gives them up.", keys.NameOf(MapKeys.Cancel)));
            }
            else if (sketch.Closes)
            {
                Close(context, sketch, true, input.Pointer);
            }
            else if (sketch.Lines == 0 && _sinceClick <= DoubleClick && Vector2.Distance(_pressed, input.Pointer) <= DoubleClickReach && !context.View.IsFlat && sketch.Plane.Block != StableId.None)
            {
                _sketch = null;
                PullFace(context, sketch.Plane, input.Pointer);
            }
            else
            {
                AddPoint(context, sketch);
            }
        }
    }

    private void AddPoint(IMapContext context, Sketch sketch)
    {
        if (sketch.Add())
        {
            context.Say("");
        }

        _length.Clear();
    }

    private void Close(IMapContext context, Sketch sketch, bool bends, Vector2 pointer)
    {
        var points = sketch.Outline(bends).Select(sketch.Plane.ToWorld).ToImmutableArray();
        if (points.Length < 3)
        {
            context.Say(texts.Text("block.too_few", "A shape needs at least three points, or a line that is bent."), true);
            return;
        }

        // The operation knows best what it can build, and says so in words.
        var normal = sketch.Plane.Normal;
        if (ShapePreview.Of(context.Documents, context.Editor, new Outline(points, normal, "").Request(context, new Outline(points, normal, "").Box)).Problem is { } problem)
        {
            context.Say(problem, true);
            return;
        }

        _sketch = null;
        var plane = context.View.IsFlat ? sketch.Plane.Below(context, sketch.Outline(bends)) : sketch.Plane;
        if (IsPulled(context, plane))
        {
            Finish(context);
            (_isFree, _frame) = (true, plane);
            PullOutline(context, plane, [.. sketch.Outline(bends).Select(plane.ToWorld)], pointer);
            return;
        }

        var depth = (int)context.View.Depth;
        var by = ((LevelAxis)depth).ToVector() * context.State.LastBlock.Size[depth];
        Finish(context);
        (_outline, _drawnAlong, _isFree) = (new Outline(points, by, context.State.Shape), context.View.Depth, true);
        Adjust(context, _outline.Box);
        SayProblem(context);
    }

    // ---------------------------------------------------------------------------------------------------------
    // How deep it is, in a flat view
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Whether the block was just drawn in a flat view, and the mouse is in one that does not show its depth either.</summary>
    private bool CanScrollDepth(IMapContext context)
    {
        return context.HasPointer && context.View.IsFlat && context.View.Depth == _drawnAlong && BoxOf(context) != null;
    }

    /// <summary>Scrolling goes step by step, digits say it exactly. Past the plane it was drawn on it goes on at the other side.</summary>
    private void ChangeDepth(IMapContext context, InputFrame input)
    {
        var box = BoxOf(context)!.Value;
        if (context.Scroll != 0)
        {
            _length.Clear();
            Adjust(context, Deeper(context, box, input));
        }
        else if (_length.Take(input))
        {
            input.ConsumeKeyboard();
            if (_length.Value is { } typed && Math.Abs(typed) > 1e-4f) // "-" and "0." are on the way to a number.
            {
                Adjust(context, WithDepth(context, box, typed));
            }
        }
    }

    private LevelBounds Deeper(IMapContext context, LevelBounds box, InputFrame input)
    {
        var step = Snapping.ScrollStep(context, input.Raw.IsShiftHeld());
        var (from, depth) = DepthOf(context, box);
        var to = Snapping.Next(from + depth, 0, step, context.Scroll) - from;
        return WithDepth(context, box, Math.Abs(to) < 1e-4f ? MathF.Sign(context.Scroll) * step : to);
    }

    /// <summary>Where the plane is that a box was drawn on, and how far the box goes from there. Both count towards the viewer.</summary>
    private (float From, float Depth) DepthOf(IMapContext context, LevelBounds box)
    {
        var axis = (int)context.View.Depth;
        var (near, far) = context.View.Forward[axis] < 0 ? (box.Max[axis], box.Min[axis]) : (-box.Min[axis], -box.Max[axis]);
        return _behind is var (behind, at) && behind == axis && Math.Abs(at - near) < 1e-4f ? (near, far - near) : (far, near - far);
    }

    private LevelBounds WithDepth(IMapContext context, LevelBounds box, float depth)
    {
        var axis = (int)context.View.Depth;
        var from = DepthOf(context, box).From;
        _behind = depth < 0 ? (axis, from) : null;
        var (low, high) = (Math.Min(from, from + depth), Math.Max(from, from + depth));
        var (min, max) = (box.Min, box.Max);
        (min[axis], max[axis]) = context.View.Forward[axis] < 0 ? (low, high) : (0 - high, 0 - low);
        return new LevelBounds(min, max);
    }

    private void DrawDepth(IMapContext context, IMapPainter painter, LevelBounds box)
    {
        if (painter.View.Id == context.View.Id && (CanScrollDepth(context) || (_drag == Drag.Draw && context.View.IsFlat)))
        {
            var depth = DepthOf(context, box).Depth;
            var length = Snapping.Metres(Math.Abs(depth));
            painter.Label(BoxHandles.Rectangle(painter.View, box).Max + new Vector2(0, 42), painter.View.Depth == LevelAxis.Y
                ? depth < 0 == (painter.View.Direction == LevelView.Top) ? Down(length) : texts.Text("block.up", "{0} up", length)
                : depth < 0 ? texts.Text("block.back", "{0} to the back", length) : texts.Text("block.front", "{0} to the front", length), ThemeColor.Accent);
        }
    }

    private string Down(string length)
    {
        return texts.Text("block.down", "{0} down", length);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Pulling
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Whether what is drawn is pulled out of the plane or into it. Beside everything in a flat view it is there at once.</summary>
    private bool IsPulled(IMapContext context, SketchPlane? plane = null)
    {
        return !context.View.IsFlat || (plane ?? _plane) is { } on && on.Thing != StableId.None;
    }

    private void DrawOnPlane(IMapContext context, InputFrame input)
    {
        if (_plane!.FirstPoint(context, _pressed) is not { } from || _plane!.At(context.View, input.Pointer) is not { } at)
        {
            return;
        }

        context.Caught = _plane.Catch(context, input.Pointer);
        var to = context.Caught is { } caught ? _plane.ToPlane(caught.Point) : SketchPlane.Snap(at, context.GridStep);
        var least = context.GridStep > 0 ? context.GridStep * 0.5f : 0.01f;
        _pointer = input.Pointer;
        _rectangle = Math.Abs(to.X - from.X) < least || Math.Abs(to.Y - from.Y) < least ? null : (from, to);
        if (!context.View.IsFlat || _rectangle == null)
        {
            return;
        }

        _plane = _plane!.Below(context, [from, new Vector2(to.X, from.Y), to, new Vector2(from.X, to.Y)]);
        if (IsPulled(context))
        {
            context.State.PendingBlock = null;
        }
        else
        {
            _rectangle = null; // The box is shown instead.
        }
    }

    private string DrawOnWall => texts.Text("block.on_wall", "Draw it on a wall.");

    private static OperationInfo? OnWall(IMapContext context)
    {
        return Shapes.OnWalls(context.Operations).FirstOrDefault(shape => shape.Name == context.State.Shape);
    }

    // There is nothing to pull: how deep it is, the wall says.
    private void PutOnWall(IMapContext context, OperationInfo shape, SketchPlane plane, LevelBounds drawn)
    {
        if (Math.Abs(plane.Normal.Y) > 0.1f || !context.Document.Registry.TryGetEntity(plane.Block, out var wall) || context.Document.BoundsOf(wall) is not { } bounds)
        {
            context.Say(DrawOnWall, true);
            return;
        }

        // The rectangle is on the grid already. Its middle need not be.
        var session = context.Session;
        var grid = session.Grid;
        session.Grid = grid with { Snap = false };
        var requests = ((bool[])[true, false]).Select(isOnFloor => Shapes.RequestOnWall(context.State, shape, plane.Block.ToString(), bounds, drawn, isOnFloor)).Distinct().ToList();
        // The foot of the wall can be below the floor, and then it is as it was drawn.
        if (context.Editor.ExecuteJson(session, requests[0]) is { Ok: false })
        {
            context.ExecuteJson(requests[^1]);
        }

        session.Grid = grid;
        session.Selection = LevelSelection.Empty;
    }

    private void PullRectangle(IMapContext context, Vector2 pointer)
    {
        var (plane, rectangle) = (_plane!, _rectangle);
        (_plane, _rectangle) = (null, null);
        if (rectangle is not var (from, to))
        {
            return;
        }

        var (counts, counting) = (_drawn, _counting);
        ImmutableArray<Vector3> corners = [.. ((Vector2[])[from, new Vector2(to.X, from.Y), to, new Vector2(from.X, to.Y)]).Select(plane.ToWorld)];
        var state = context.State;
        if (OnWall(context) is { } onWall)
        {
            Finish(context);
            PutOnWall(context, onWall, plane, LevelBounds.Around(corners)!.Value);
            return;
        }

        if (plane.Axis is not { } axis)
        {
            if (state.Shape == Box)
            {
                Finish(context);
                (_counts, _counting, _frame) = (counts, counting, plane);
                PullOutline(context, plane, corners, pointer);
            }
            else
            {
                context.Say(texts.Text("block.not_on_slope", "Only a box, or a shape that is drawn with lines, can be built on a slope. Everything else stands straight."), true);
            }

            return;
        }

        Finish(context);
        (_counts, _counting, _frame) = (counts, counting, plane);
        IReadOnlyList<Vector3> drawn = corners; // One list, which only is another one when something has changed.
        _towards = axis == (int)LevelAxis.Y ? null : (LevelAxis)axis;
        if (Preview(context, Around(1)).Problem is { } problem && Whole(context, Around(1)) == null)
        {
            context.Say(problem, true);
            return;
        }

        Begin(context, plane, drawn, () => state.Shape == Box ? Even(drawn, plane.Up)
            : plane.Block != StableId.None && Whole(context, Around(-1)) is { } request ? OwnOutline(context, request, plane.Normal) : null, height => Request(context, Around(height))!, height => (Around(height), null), pointer);
        return;

        LevelBounds Around(float height)
        {
            return LevelBounds.Around([.. corners, .. corners.Select(corner => corner + plane.Normal * height)])!.Value;
        }
    }

    private void PullOutline(IMapContext context, SketchPlane plane, ImmutableArray<Vector3> points, Vector2 pointer)
    {
        var shape = context.State.Shape;
        IReadOnlyList<Vector3> drawn = points;
        Begin(context, plane, drawn, () => _isFree ? drawn : Even(drawn, plane.Up), height => Divided(At(height).Request(context, At(height).Box, _isFree ? null : _counts.Corners, plane.Up), At(height).Box, At(height)), height => (At(height).Box, At(height)), pointer);

        Outline At(float height)
        {
            return new Outline(points, plane.Normal * height, shape);
        }
    }

    /// <summary>Lets what was drawn follow the mouse: out of the surface as a new block, into it as a hole.</summary>
    /// <param name="drawn">What was drawn, for showing it.</param>
    /// <param name="hole">The outline of the hole, or null when there can be none. The same list as long as it has not changed.</param>
    /// <param name="build">The operation for a height.</param>
    /// <param name="built">What that builds.</param>
    private void Begin(IMapContext context, SketchPlane plane, IReadOnlyList<Vector3> drawn, Func<IReadOnlyList<Vector3>?> hole,
        Func<float, string> build, Func<float, (LevelBounds, Outline?)?> built, Vector2 pointer)
    {
        var (session, block) = (context.Session, plane.Block);
        var outline = hole();
        var refusal = WhyNoHole(context, plane, outline);
        var isInto = refusal == null && block != StableId.None && context.Document.Registry.TryGetEntity(block, out _);
        var under = new Under(context, plane); // As it is now: later it can have the hole in it.
        var depth = isInto ? DepthBelow(context, plane, under, outline!) : default;
        var isFlat = context.View.IsFlat;
        session.Selection = LevelSelection.Empty; // It has nothing to do with it, and would be held for as long as this takes.
        var pull = _pull = new Pull(session.History.Undo.LastOrDefault(), block, height => height < 0 && isInto ? null : built(height)) { Through = isFlat ? depth.Through : null, Normal = plane.Normal };
        var counts = CanCount(context) ? new Counting(this, drawn, plane) { IsRectangle = HasCorners(context) } : null;
        context.BeginAmount(new MapAmount
        {
            Label = "sketch",
            Along = plane.Normal,
            Origin = drawn.Aggregate(Vector3.Zero, (sum, point) => sum + point) / drawn.Count,
            Start = isFlat ? FirstAmount(context, isInto, depth.Through, depth.Most) : null,
            Least = isInto ? () => -Depth().Most : refusal != null ? () => -Snapping.ScrollStep(context, false) : null,
            Counts = counts,
            Lines = counts is { IsRectangle: true } ? [] : [.. drawn.Select((point, i) => (point, drawn[(i + 1) % drawn.Count]))],
            Text = height => height >= 0 ? Snapping.Metres(height)
                : isInto ? Deep(-height, Depth().Through)
                : refusal != null ? texts.Text("block.no_cut", "cannot be cut")
                : Down(Snapping.Metres(-height)),
            Hint = refusal != null ? texts.Text("block.hint.refused", "Up, or a number: build on it. It cannot be cut")
                : isInto ? isFlat ? texts.Text("block.hint.into.flat", "Scroll down or type a minus: cut into the block   Scroll up: build on it")
                    : texts.Text("block.hint.into", "Down, or type a minus: cut into the block   Up: build on it   Scroll: in steps")
                : texts.Text("block.hint.ground", "Up: how high   Down, or type a minus: below the ground   Scroll: in steps"),
            Request = height =>
            {
                pull.Amount = height;
                if (height >= 0 || refusal == null)
                {
                    return height < 0 && isInto ? Hole(plane, outline!, -height, Depth().Through) : build(height);
                }

                // Never a block that nobody asked for instead.
                context.Say(refusal, true);
                return null;
            }
        }, pointer);
        return;

        // Another number of corners is another hole. The block itself stays as it was all the time.
        (float Breaks, float Through, float Most) Depth()
        {
            if (hole() is { } now && !ReferenceEquals(now, outline))
            {
                outline = now;
                depth = DepthBelow(context, plane, under, outline);
                pull.Through = isFlat ? depth.Through : null;
            }

            return depth;
        }
    }

    /// <summary>Why nothing can be cut out of what a plane is on, or null when it can, or when there is nothing.</summary>
    private string? WhyNoHole(IMapContext context, SketchPlane plane, IReadOnlyList<Vector3>? hole)
    {
        var document = context.Document;
        if (!document.Registry.TryGetEntity(plane.Thing, out var entity))
        {
            return null;
        }

        if (plane.Block != StableId.None)
        {
            return hole != null ? null : texts.Text("block.no_hole", "No hole can have the shape \"{0}\". Choose a box, or draw the hole with lines.", Shapes.TitleOf(context.State.Shape));
        }

        return document.Registry.TryGet<PrefabLink>(entity, out var link)
            ? texts.Text("block.no_hole.copy", "{0} is a copy of the prefab \"{1}\", so nothing can be cut out of it here. Open the prefab to cut all copies of it.", document.NameOf(entity), link.Path)
            : texts.Text("block.no_hole.other", "{0} is no block, so nothing can be cut out of it.", document.NameOf(entity));
    }

    /// <summary>
    ///     Where a flat view begins, which cannot show the depth: like the last time, and the first time one step into the block, but never
    ///     right through it unasked.
    /// </summary>
    private float FirstAmount(IMapContext context, bool isInto, float through, float most)
    {
        if (!isInto || most < through || _lastPull > 0)
        {
            return _lastPull is > 0 and var up ? up : context.State.LastBlock.Size[(int)context.View.Depth];
        }

        var deep = -_lastPull ?? Snapping.ScrollStep(context, false);
        return float.IsInfinity(deep) ? -most : deep < through ? -deep : -through / 2;
    }

    /// <summary>Pulls a face of a block out, or pushes it in.</summary>
    private void PullFace(IMapContext context, SketchPlane plane, Vector2 pointer)
    {
        if (!context.Document.Registry.TryGetEntity(plane.Block, out var entity) || !context.Document.TryGetSolid(entity, out var solid)
            || !solid.TryGetFace(plane.Face!.Value, out var face))
        {
            return;
        }

        // Where all sides go straight on, the face simply moves. Otherwise it gets new sides.
        var normal = solid.Normal(face);
        var around = solid.Topology.Around(face.Id).Select(edge => solid.Topology.FaceAcross(edge)).Distinct().ToList();
        var isStraight = around.All(other => other is { } id && (id == face.Id || Math.Abs(Double3.Dot(solid.Normal(solid.Face(id)), normal)) < 1e-4));
        var pose = context.Document.PoseOf(entity);
        IReadOnlyList<Vector3> corners = [.. solid.Loops(face)[0].Select(id => pose.ToWorld(solid.Position(id)).ToVector3())];
        var depth = DepthBelow(context, plane, new Under(context, plane), corners);
        var name = plane.Block.ToString();
        context.Session.Selection = LevelSelection.Of(plane.Block); // Then nobody else can take it meanwhile.
        var pull = _pull = new Pull(context.Session.History.Undo.LastOrDefault(), plane.Block, _ => null);
        context.BeginAmount(new MapAmount
        {
            Label = "pull face",
            Along = plane.Normal,
            Origin = corners.Aggregate(Vector3.Zero, (sum, point) => sum + point) / corners.Count,
            Least = () => -depth.Most,
            Lines = [.. corners.Select((point, i) => (point, corners[(i + 1) % corners.Count]))],
            Text = by => by < 0 ? Deep(-by, depth.Through) : Snapping.Metres(by),
            Hint = texts.Text("block.hint.push", "Down, or type a minus: push it into the block   Up: pull it out   Scroll: in steps"),
            Request = by =>
            {
                pull.Amount = by;
                return isStraight && -by < depth.Breaks ? new MoveElementsRequest { Object = name, Faces = FaceSelector.Of(face.Id), By = plane.Normal * by }
                    : by > 0 ? new ExtrudeFacesRequest { Object = name, Faces = FaceSelector.Of(face.Id), Distance = by }
                    : Hole(plane, corners, -by, depth.Through);
            }
        }, pointer);
    }

    private string Deep(float depth, float through)
    {
        return depth >= through ? texts.Text("block.through", "right through") : texts.Text("block.deep", "{0} deep", Snapping.Metres(depth));
    }

    private static string Hole(SketchPlane plane, IReadOnlyList<Vector3> outline, float depth, float through)
    {
        // Seen from the front, nothing of a slope may stay in the way.
        var points = plane.Above > 0 ? [.. outline.Select(point => point + plane.Normal * plane.Above)] : outline;
        var by = -plane.Normal * (plane.Above + (depth >= through ? depth + Behind : depth));
        return LevelJson.Serialize(new { op = "subtract", objects = (string[])[plane.Block.ToString()], points, by });
    }

    /// <summary>The block that something is drawn on: its corners in the world, none when it is not there, and what the views show of it.</summary>
    private sealed class Under
    {
        public Under(IMapContext context, SketchPlane plane)
        {
            if (context.Document.Registry.TryGetEntity(plane.Block, out var entity) && context.Document.TryGetSolid(entity, out var solid))
            {
                var pose = context.Document.PoseOf(entity);
                Points = [.. solid.Vertices.Select(vertex => pose.ToWorld(vertex.Position).ToVector3())];
                (Corners, Faces) = (context as MapController)?.Scene.Find(plane.Block) is { } shown ? (shown.Points, shown.Faces) : ([], []);
            }
        }

        public IReadOnlyList<Vector3> Points { get; } = [];

        /// <summary>Those that the faces refer to.</summary>
        public IReadOnlyList<Vector3> Corners { get; } = [];

        public IReadOnlyList<SceneFace> Faces { get; } = [];
    }

    /// <summary>How deep the block is under an outline on it.</summary>
    /// <returns>
    ///     Breaks: here a hole comes out on the other side at the first place. Through: here it does so everywhere. Most: how deep one
    ///     can go at all, which is less than that when nothing would be left of the block.
    /// </returns>
    private static (float Breaks, float Through, float Most) DepthBelow(IMapContext context, SketchPlane plane, Under under, IReadOnlyList<Vector3> outline)
    {
        var points = under.Points;
        if (points.Count == 0)
        {
            return (0, 0, 0);
        }

        // On whole millimetres, like the number that follows the mouse.
        var all = MathF.Ceiling(points.Max(point => Vector3.Dot(plane.Origin - point, plane.Normal)) * 1000 - 0.1f) / 1000;
        var flat = outline.Select(plane.ToPlane).ToArray();
        var takesAll = points.All(point => IsInside(flat, plane.ToPlane(point)) && Vector3.Dot(point - plane.Origin, plane.Normal) < plane.Above + 1e-3f);
        if (!takesAll)
        {
            var (breaks, through) = Exit(under, plane, flat, all);
            return (breaks, through, all);
        }

        var step = Snapping.ScrollStep(context, false);
        return (all, all, all > step ? all - step : all / 2);
    }

    // How far it is to the other side of the block, looked for from many places inside of the outline.
    private static (float Breaks, float Through) Exit(Under under, SketchPlane plane, Vector2[] outline, float all)
    {
        if (under.Faces.Count == 0)
        {
            return (all, all);
        }

        List<Vector3> places = [];
        foreach (var face in under.Faces)
        {
            // The middles of the triangles of the face, and the corners of the outline.
            var isOwn = face.Skin.Solid?.Faces[face.Skin.Face].Id == plane.Face;
            for (var i = 0; isOwn && i < face.Triangles.Length; i += 3)
            {
                places.Add((under.Corners[face.Corners[face.Triangles[i]]] + under.Corners[face.Corners[face.Triangles[i + 1]]] + under.Corners[face.Corners[face.Triangles[i + 2]]]) / 3);
            }
        }

        var middle = outline.Aggregate(Vector2.Zero, (sum, point) => sum + point) / outline.Length;
        places.AddRange(outline.Select(point => plane.ToWorld(point + (middle - point) * 1e-3f)).Append(plane.ToWorld(middle)));
        var (first, last) = (all, 0f);
        foreach (var place in places.Where(place => IsInside(outline, plane.ToPlane(place))))
        {
            var ray = new MapRay(place - plane.Normal * 1e-3f, -plane.Normal);
            var nearest = float.PositiveInfinity;
            foreach (var face in under.Faces.Where(face => Vector3.Dot(face.Normal, ray.Direction) > 1e-4f))
            {
                for (var i = 0; i < face.Triangles.Length; i += 3)
                {
                    nearest = Math.Min(nearest, ScenePicker.Distance(ray, under.Corners[face.Corners[face.Triangles[i]]], under.Corners[face.Corners[face.Triangles[i + 1]]],
                        under.Corners[face.Corners[face.Triangles[i + 2]]]));
                }
            }

            if (float.IsFinite(nearest))
            {
                nearest = MathF.Round(nearest + 1e-3f, 3);
                (first, last) = (Math.Min(first, nearest), Math.Max(last, nearest));
            }
        }

        return (first, last > 0 ? Math.Min(last, all) : all);
    }

    private static bool IsInside(Vector2[] outline, Vector2 point)
    {
        return PolygonMath.Contains([.. outline.Select(corner => new Double2(corner.X, corner.Y))], new Double2(point.X, point.Y))
               || Enumerable.Range(0, outline.Length).Any(i => ScenePicker.Distance(point, outline[i], outline[(i + 1) % outline.Length]) < 1e-3f);
    }

    /// <summary>The pulling is over, one way or another.</summary>
    private void AfterPull(IMapContext context)
    {
        var (pull, session, towards) = (_pull!, context.Session, _towards);
        (_pull, _counting) = (null, Counted.Nothing);
        if (session.History.Undo.LastOrDefault() is not { } step || ReferenceEquals(step, pull.Before))
        {
            Finish(context);
            return;
        }

        if (pull.Through is { } through)
        {
            _lastPull = pull.Amount < 0 && pull.Amount <= -through ? float.NegativeInfinity : pull.Amount;
        }

        if (pull.Built(pull.Amount) is var (box, outline))
        {
            (_outline, _towards) = (outline, towards);
            if (pull.Amount < 0)
            {
                _behind = ((int)LevelAxis.Y, box.Max.Y); // Only the ground can be gone below. The next block begins there too, not at the bottom.
            }

            _asked = Request(context, box) ?? "";
            Remember(context, box, null);
        }
        else
        {
            Finish(context);
            session.Selection = context.Document.Registry.TryGetEntity(pull.Block, out _) ? LevelSelection.Of(pull.Block) : LevelSelection.Empty;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The picture
    // ---------------------------------------------------------------------------------------------------------

    private void DrawSketch(IMapContext context, IMapPainter painter)
    {
        if (_dot is { } dot && painter.View.Id == context.View.Id)
        {
            Dot(painter, dot, 2.5f, ThemeColor.Pending);
        }

        if (_plane is { } plane && _rectangle is var (from, to))
        {
            Vector2[] corners = [from, new(to.X, from.Y), to, new(from.X, to.Y)];
            DrawOutline(context, painter, [.. corners.Select(plane.ToWorld)], plane, Vector3.Zero, ThemeColor.Pending);
            if (_counting == Counted.Nothing && painter.View.Id == context.View.Id)
            {
                var size = to - from;
                painter.Label(_pointer + new Vector2(0, 34), $"{Snapping.Number(Math.Abs(size.X))} × {Snapping.Metres(Math.Abs(size.Y))}", ThemeColor.Pending);
            }
        }

        if (_sketch is not { } sketch)
        {
            return;
        }

        var on = sketch.Plane;
        foreach (var guide in sketch.Guides)
        {
            painter.Line(on.ToWorld(guide), on.ToWorld(sketch.Aim), ThemeColor.Muted, 1);
        }

        var drawn = sketch.Drawn();
        for (var i = 0; i + 1 < drawn.Count; i++)
        {
            painter.Line(on.ToWorld(drawn[i]), on.ToWorld(drawn[i + 1]), ThemeColor.Pending, 2);
        }

        var last = sketch.Last;
        foreach (var next in sketch.Next())
        {
            painter.Line(on.ToWorld(last), on.ToWorld(next), ThemeColor.Accent, 2);
            last = next;
        }

        foreach (var point in sketch.Points)
        {
            Dot(painter, on.ToWorld(point), 2.5f, ThemeColor.Pending);
        }

        Dot(painter, on.ToWorld(sketch.Aim), sketch.Closes ? 5 : 2.5f, ThemeColor.Accent);
        if (painter.View.Id != sketch.View || (Vector2.Distance(sketch.Last, sketch.Aim) < 1e-4f && _length.Text.Length == 0))
        {
            return;
        }

        var length = _length.Text.Length > 0 && !sketch.Closes ? $"{_length.Text} m" : Snapping.Metres(Vector2.Distance(sketch.Last, sketch.Aim));
        var bend = MathF.Round(Math.Abs(sketch.Bend), 3);
        painter.Label(_pointer + new Vector2(0, 34), bend == 0 ? length : $"{length}   {texts.Text("block.bend", "bend {0}", Snapping.Metres(bend))}", ThemeColor.Accent);
    }

    private static void Dot(IMapPainter painter, Vector3 at, float half, ThemeColor color)
    {
        if (painter.View.TryToScreen(at, out var screen))
        {
            painter.Fill(screen - new Vector2(half, half), screen + new Vector2(half, half), color);
        }
    }
}
