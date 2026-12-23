//
// BlockTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Tools;

/// <summary>Draws new blocks: a rectangle in one flat view, its depth in another, Enter to build.</summary>
/// <remarks>
///     The box that is being drawn is <see cref="MapState.PendingBlock" />. It is no part of the level until Enter, so
///     there is nothing to undo when it is thrown away.
/// </remarks>
public sealed class BlockTool : IMapTool
{
    public const string ToolId = "block";

    private Drag _drag;
    private BoxHandle? _handle;
    private BoxHandle? _hotHandle;
    private GizmoPart? _hotPart;
    private GizmoPart? _part;
    private ShapePreview? _preview;
    private string _previewOf = "";
    private LevelBounds _startBounds;
    private Vector3 _startPoint;

    private enum Drag
    {
        None,
        Draw,
        Move,
        Stretch
    }

    public string Id => ToolId;

    public string Title => "Block";

    public Key Shortcut => Key.B;

    public int Order => 10;

    public string Hint(IMapContext context)
    {
        var shape = Shapes.TitleOf(context.State.Shape).ToLowerInvariant();
        var keys = MapKeys.Of(context);
        return context.State.PendingBlock == null
            ? $"Drag a rectangle in the top, front or side view to draw a {shape}"
            : $"{keys.NameOf(MapKeys.Build)}: build the {shape}   Drag its handles in another view for the depth   {MapKeys.Command}: no snapping   {keys.NameOf(MapKeys.Cancel)}: throw it away";
    }

    public void Update(IMapContext context, InputFrame input)
    {
        var state = context.State;
        var keys = MapKeys.Of(context);
        if (_drag == Drag.None)
        {
            Hover(context, input);
            if (keys.IsPressed(input, MapKeys.Build, true))
            {
                Build(context);
                input.ConsumeKeyboard();
            }
            else if (keys.IsPressed(input, MapKeys.Cancel, true))
            {
                // The second Esc leaves the tool.
                if (state.PendingBlock == null)
                {
                    state.Tool = SelectTool.ToolId;
                }

                state.PendingBlock = null;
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
            state.PendingBlock = _drag == Drag.Draw ? null : _startBounds;
            _drag = Drag.None;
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
            state.PendingBlock = _drag == Drag.Move ? Moved(_startBounds, Snapping.SnapMove(_startBounds, by, step))
                : _part is { } part ? Snapping.MoveSide(_startBounds, part.Axis, part.Sign, by[part.Axis], step)
                : BoxHandles.Drag(context.View, _startBounds, _handle!.Value, by, step);
        }

        if (!input.Raw.IsMouseButtonHeld(MouseButton.Left))
        {
            _drag = Drag.None;
        }

        input.ConsumeMouse();
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (context.State.PendingBlock is not { } box)
        {
            return;
        }

        var preview = Preview(context, box);
        var color = preview.Problem == null ? MapColor.Pending : MapColor.Problem;
        foreach (var (from, to) in preview.Lines)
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
            if (preview.Problem != null)
            {
                DrawFrame(painter, box, color);
            }

            SpatialGizmo.Draw(painter, box, MapGizmo.Resize, isHere ? _part ?? _hotPart : null);
        }

        Dimensions.Draw(painter, box, color);
    }

    public void Cancel(IMapContext context)
    {
        context.State.PendingBlock = null;
        _drag = Drag.None;
    }

    /// <summary>What the pending box would become. The panel shows its problem, if there is one.</summary>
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

    /// <summary>Builds the pending box and selects the result.</summary>
    public static void Build(IMapContext context)
    {
        if (context.State.PendingBlock is not { } box || Request(context, box) is not { } request)
        {
            return;
        }

        if (context.ExecuteJson(request) is not { } result)
        {
            return; // The status bar says why. The box stays, to be corrected.
        }

        context.State.LastBlock = box;
        context.State.PendingBlock = null;
        context.Session.Selection = SelectTool.Outermost(context, result);
        var name = result.Created.FirstOrDefault(info => context.Session.Selection.Objects.Contains(info.Id))?.Name;
        context.Say($"Built {name}. Drag again for the next one, or press {MapKeys.Of(context).NameOf(MapKeys.ToolAction(SelectTool.ToolId))} to select.");
    }

    private static string? Request(IMapContext context, LevelBounds box)
    {
        var shape = Shapes.Of(context.Operations).FirstOrDefault(shape => shape.Name == context.State.Shape);
        return shape == null ? null : Shapes.Request(context.State, shape, box);
    }

    private void Hover(IMapContext context, InputFrame input)
    {
        (_hotHandle, _hotPart) = (null, null);
        if (context is { HasPointer: true, State.PendingBlock: { } box } && input.MouseAvailable)
        {
            _hotHandle = context.View.IsFlat ? BoxHandles.At(context.View, box, input.Pointer) : null;
            _hotPart = context.View.IsFlat ? null : SpatialGizmo.At(context.View, box, MapGizmo.Resize, input.Pointer);
        }
    }

    private void Press(IMapContext context, Vector2 pointer)
    {
        (_handle, _part) = (_hotHandle, _hotPart);
        if (context.State.PendingBlock is { } box)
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
        else if (context.State.PendingBlock == null)
        {
            context.Say("Draw blocks in the top, front or side view.");
        }
    }

    private void DrawRectangle(IMapContext context, Vector3 corner, float step)
    {
        // Nothing happens until the rectangle has an area, so that a click does not throw away what is pending.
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
