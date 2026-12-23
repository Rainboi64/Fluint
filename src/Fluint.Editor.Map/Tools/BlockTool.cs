//
// BlockTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Tools;

/// <summary>Draws new blocks: a rectangle in one flat view, and the block is there. Its handles then give it the rest of its shape.</summary>
/// <remarks>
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
public sealed class BlockTool : IMapTool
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

    public Key Shortcut => Key.B;

    public int Order => 10;

    public string Hint(IMapContext context)
    {
        var shape = Shapes.TitleOf(context.State.Shape).ToLowerInvariant();
        var keys = MapKeys.Of(context);
        return Adjusted(context) != null
                ? $"Drag its handles in any view, or change it in the panel   {MapKeys.Command}: no snapping   {keys.NameOf(MapKeys.Build)}: done   {keys.NameOf(MapKeys.Undo)}: take it away"
            : context.State.PendingBlock != null
                ? $"Not built yet. Drag its handles or change it in the panel   {keys.NameOf(MapKeys.Cancel)}: throw it away"
                : $"Drag a rectangle in the top, front or side view to build a {shape}";
    }

    public void Update(IMapContext context, InputFrame input)
    {
        Watch(context);
        var state = context.State;
        var keys = MapKeys.Of(context);
        if (_drag == Drag.None)
        {
            Hover(context, input);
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

        var step = context.GridStep;
        if (_drag == Drag.Draw)
        {
            DrawRectangle(context, context.View.ToWorld(input.Pointer), step);
        }
        else if (PointAt(context, input.Pointer) is { } point)
        {
            var by = point - _startPoint;
            var box = _drag == Drag.Move ? Moved(_startBounds, Snapping.SnapMove(_startBounds, by, step))
                : _part is { } part ? Snapping.MoveSide(_startBounds, part.Axis, part.Sign, by[part.Axis], step)
                : BoxHandles.Drag(context.View, _startBounds, _handle!.Value, by, step);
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
            _drag = Drag.None;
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
        if (BoxOf(context) is not { } box)
        {
            return;
        }

        // What is built is in the picture already. Its handles look like those of the selection, which it is.
        var preview = context.State.PendingBlock == null ? null : Preview(context, box);
        var color = preview == null ? MapColor.Accent : preview.Problem == null ? MapColor.Pending : MapColor.Problem;
        foreach (var (from, to) in preview?.Lines ?? [])
        {
            painter.Line(from, to, color, 2);
        }

        var isHere = painter.View.Kind == context.View.Kind;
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
    }

    public void Cancel(IMapContext context)
    {
        if (_drag != Drag.None)
        {
            PutBack(context);
        }

        Finish(context);
    }

    /// <summary>What a box would become. The panel shows its problem, if there is one.</summary>
    public ShapePreview Preview(IMapContext context, LevelBounds box)
    {
        var request = Request(context, box);
        if (_preview == null || request != _previewOf)
        {
            _previewOf = request ?? "";
            _preview = request == null
                ? new ShapePreview([], $"There is no shape \"{context.State.Shape}\".")
                : ShapePreview.Of(context.Documents, context.Editor, request);
        }

        return _preview;
    }

    /// <summary>The box that has the handles: of the block that can be adjusted, or of one that is not built. Null when there is none.</summary>
    public LevelBounds? BoxOf(IMapContext context)
    {
        return context.State.PendingBlock ?? Current(context)?.Box;
    }

    /// <summary>The name of the block that can be adjusted, or null.</summary>
    public string? Adjusted(IMapContext context)
    {
        return Current(context)?.Name;
    }

    /// <summary>For the panel: the person has chosen another box, shape or option there.</summary>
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
        if ((before == null ? context.ExecuteJson(request) : Amend(context, request)) == null)
        {
            // The status bar says why. A new box stays, to be corrected; one that is built stays as it is.
            if (before != null)
            {
                Finish(context);
            }

            return;
        }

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
        if (before == null)
        {
            context.Say($"Built {name}. Adjust it, or drag again for the next one.");
        }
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
            context.State.PendingBlock = null;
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
    }

    private void SayProblem(IMapContext context)
    {
        if (context.State.PendingBlock is { } box && Preview(context, box).Problem is { } problem)
        {
            context.Say(problem, true);
        }
    }

    private static string? Request(IMapContext context, LevelBounds box)
    {
        var shape = Shapes.Of(context.Operations).FirstOrDefault(shape => shape.Name == context.State.Shape);
        return shape == null ? null : Shapes.Request(context.State, shape, box);
    }

    private void Hover(IMapContext context, InputFrame input)
    {
        (_hotHandle, _hotPart) = (null, null);
        if (context.HasPointer && BoxOf(context) is { } box && input.MouseAvailable)
        {
            _hotHandle = context.View.IsFlat ? BoxHandles.At(context.View, box, input.Pointer) : null;
            _hotPart = context.View.IsFlat ? null : SpatialGizmo.At(context.View, box, MapGizmo.Resize, input.Pointer);
        }
    }

    private void Press(IMapContext context, Vector2 pointer)
    {
        (_handle, _part) = (_hotHandle, _hotPart);
        if (BoxOf(context) is { } box)
        {
            _startBounds = box;
            var isInside = context.View.IsFlat && BoxHandles.IsInside(context.View, box, pointer);
            if ((_handle != null || _part != null || isInside) && PointAt(context, pointer) is { } grabbed)
            {
                _startPoint = grabbed;
                _drag = _handle != null || _part != null ? Drag.Stretch : Drag.Move;
                return;
            }
        }

        if (context.View.IsFlat)
        {
            _startPoint = context.View.ToWorld(pointer);
            _drag = Drag.Draw;
        }
        else if (BoxOf(context) == null)
        {
            context.Say("Draw blocks in the top, front or side view.");
        }
    }

    private void DrawRectangle(IMapContext context, Vector3 corner, float step)
    {
        // Nothing happens until the rectangle has an area, so that a click does not end the adjusting of the last block.
        var depth = (int)context.View.Depth;
        var (from, to) = (Snapping.Snap(_startPoint, step), Snapping.Snap(corner, step));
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
        (_built, _asked) = (null, "");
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

    private static void DrawFrame(IMapPainter painter, LevelBounds box, MapColor color)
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
