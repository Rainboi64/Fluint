//
// BlockTool.Counts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Tools;

// How many corners the shape in the rectangle has. A key gives scrolling and digits to that: while the rectangle is drawn, while it
// is pulled, and while the block can still be adjusted. The mouse goes on doing what it did.
public sealed partial class BlockTool
{
    private const string Box = "create_box";

    // Closer together on the screen than this, in points, the marks of corners would only be a line.
    private const float LeastBetweenDots = 7;

    private readonly TypedNumber _count = new();

    // Of the block that can be adjusted, or that is pulled. And of the one that is drawn at the moment: until it is there, the other can still be adjusted.
    private BlockCounts _counts = BlockCounts.Plain;
    private BlockCounts _drawn = BlockCounts.Plain;

    // The same list as long as nothing has changed, so that whoever has calculated something with it knows that.
    private (IReadOnlyList<Vector3> Rectangle, int Corners, IReadOnlyList<Vector3> Points)? _even;

    // The plane the block was drawn on, which says where its corners are.
    private SketchPlane? _frame;
    private bool _isCounting;

    // Its outline was drawn with lines, so it has the corners it has.
    private bool _isFree;
    private (string Request, IReadOnlyList<Vector3>? Points)? _own;

    public BlockCounts? CountsOf(IMapContext context)
    {
        return _drag == Drag.None && _pull == null && BoxOf(context) != null && HasCorners(context) ? _counts : null;
    }

    public void Change(IMapContext context, BlockCounts counts)
    {
        if (_drag == Drag.None && BoxOf(context) is { } box)
        {
            _counts = new BlockCounts(Math.Clamp(counts.Corners ?? EvenOutline.Rectangle, 1, EvenOutline.Most));
            Adjust(context, box);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // What can be counted
    // ---------------------------------------------------------------------------------------------------------

    private bool IsFree(IMapContext context)
    {
        // Another shape from the panel takes the place of the lines.
        return _drag != Drag.Draw && _isFree && (_outline == null || _outline.Shape == context.State.Shape);
    }

    private bool HasCorners(IMapContext context)
    {
        return context.State.Shape == Box && !IsFree(context);
    }

    /// <summary>What a shape calls its own count, such as the sides of a cylinder. Null when it has none.</summary>
    private (OperationInfo Shape, OperationParameter Option)? OwnCount(IMapContext context)
    {
        return !IsFree(context) && context.Operations.FirstOrDefault(operation => operation.Name == context.State.Shape) is { } shape
            && shape.Parameters.FirstOrDefault(parameter => parameter.Count != null) is { } option ? (shape, option) : null;
    }

    private bool CanCount(IMapContext context)
    {
        return (_drag == Drag.Draw || _pull != null || BoxOf(context) != null) && (HasCorners(context) || OwnCount(context) != null);
    }

    private (int Now, int Least, int Most) CountNow(IMapContext context)
    {
        if (OwnCount(context) is not var (shape, option))
        {
            return ((_drag == Drag.Draw ? _drawn : _counts).Corners ?? EvenOutline.Rectangle, 1, EvenOutline.Most);
        }

        var (least, most) = option.Count!.Value;
        var box = BoxOf(context) ?? context.State.LastBlock;
        // One that the operation chooses by itself begins where a shape would that has to be told.
        var value = Shapes.ValueOf(context.State, shape, option, box) ?? Shapes.ValueOf(context.State, shape, option with { Required = true }, box);
        return (Math.Clamp(int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var now) ? now : least, least, most), least, most);
    }

    private void SetCount(IMapContext context, int count)
    {
        var (now, least, most) = CountNow(context);
        count = Math.Clamp(count, least, most);
        if (count == now)
        {
            return;
        }

        if (OwnCount(context) is var (shape, option))
        {
            if (_drag == Drag.Draw)
            {
                (_built, _asked, _outline) = (null, "", null); // The last block stays as it is.
            }

            context.State.ShapeOptions[shape.Name] = context.State.ShapeOptions.GetValueOrDefault(shape.Name, PropertyMap.Empty).WithNumber(option.Name, count);
        }
        else if (_drag == Drag.Draw)
        {
            _drawn = new BlockCounts(count);
        }
        else
        {
            _counts = new BlockCounts(count);
        }

        if (_drag == Drag.None && _pull == null && BoxOf(context) is { } box)
        {
            Adjust(context, box);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The key, scrolling and digits
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>One frame. True when scrolling and digits are for this.</summary>
    private bool Count(IMapContext context, InputFrame input)
    {
        if (!CanCount(context))
        {
            _isCounting = false;
            return false;
        }

        if (MapKeys.Of(context).IsPressed(input, MapKeys.Counts))
        {
            _isCounting = !_isCounting;
            _count.Clear();
            context.Say(""); // So that the line at the bottom shows what it does now.
            input.ConsumeKeyboard();
        }

        if (!_isCounting)
        {
            return false;
        }

        _pointer = input.Pointer;
        if (context.Scroll != 0)
        {
            _count.Clear();
            SetCount(context, CountNow(context).Now + context.Scroll);
        }
        else if (_count.Take(input, true))
        {
            input.ConsumeKeyboard();
            if (_count.Value is >= 1 and var typed) // Anything less is on the way to a number.
            {
                SetCount(context, (int)Math.Min(typed, 1000));
            }
        }

        return true;
    }

    private string CountHint(IMapContext context)
    {
        var key = MapKeys.Of(context).NameOf(MapKeys.Counts);
        var what = OwnCount(context) is var (_, option) ? texts.Text($"option.{option.Name}", option.Name.Replace('_', ' ')).ToLowerInvariant() : texts.Text("block.corners", "corners");
        return _isCounting
            ? texts.Text("block.hint.counting", "Scroll or digits: how many {0}   {1}: back", what, key)
            : texts.Text("block.hint.count", "{1}: how many {0}", what, key);
    }

    private string CountText(IMapContext context)
    {
        var count = CountNow(context).Now;
        return OwnCount(context) is var (_, option) ? $"{count} {texts.Text($"option.{option.Name}", option.Name.Replace('_', ' ')).ToLowerInvariant()}"
            : count switch
            {
                1 => texts.Text("block.one_side", "1 side, round"),
                2 => texts.Text("block.two_sides", "2 sides, round"),
                _ => texts.Text("edit.some_corners", "{0} corners", count)
            };
    }

    // ---------------------------------------------------------------------------------------------------------
    // The outline
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The rectangle that a box covers on a plane that is straight in the world, and how far it goes up from there.</summary>
    private static Outline Rectangle(SketchPlane on, LevelBounds box, string shape)
    {
        return new Outline([At(-1, -1), At(1, -1), At(1, 1), At(-1, 1)], on.Normal * Math.Abs(Vector3.Dot(box.Size, on.Normal)), shape);

        Vector3 At(int across, int up)
        {
            var way = on.Right * across + on.Up * up - on.Normal;
            return new Vector3(way.X > 0 ? box.Max.X : box.Min.X, way.Y > 0 ? box.Max.Y : box.Min.Y, way.Z > 0 ? box.Max.Z : box.Min.Z);
        }
    }

    /// <summary>The corners of a rectangle, beginning with its lowest side. One can draw it from any corner.</summary>
    private static IReadOnlyList<Vector3> FromBelow(IReadOnlyList<Vector3> rectangle, Vector3 up)
    {
        var lowest = Enumerable.Range(0, 4).MinBy(i => Vector3.Dot(rectangle[i] + rectangle[(i + 1) % 4], up));
        return [.. Enumerable.Range(lowest, 4).Select(i => rectangle[i % 4])];
    }

    /// <summary>The outline in a rectangle with as many corners as are chosen.</summary>
    private IReadOnlyList<Vector3> Even(IReadOnlyList<Vector3> rectangle, Vector3 up)
    {
        var corners = (_drag == Drag.Draw ? _drawn : _counts).Corners ?? EvenOutline.Rectangle;
        if (corners == EvenOutline.Rectangle)
        {
            return rectangle;
        }

        if (_even is not { } known || known.Corners != corners || !known.Rectangle.SequenceEqual(rectangle))
        {
            known = (rectangle, corners, [.. EvenOutline.In([.. FromBelow(rectangle, up).Select(corner => (Double3)corner)], corners).Select(point => point.ToVector3())]);
            _even = known;
        }

        return known.Points;
    }

    /// <summary>The outline of a shape such as a cylinder, see <see cref="ShapePreview.OutlineOf" />.</summary>
    private IReadOnlyList<Vector3>? OwnOutline(IMapContext context, string request, Vector3 direction)
    {
        if (_own?.Request != request)
        {
            _own = (request, ShapePreview.OutlineOf(context.Documents, context.Editor, request, direction));
        }

        return _own!.Value.Points;
    }

    // ---------------------------------------------------------------------------------------------------------
    // The picture
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The outline in a rectangle, and while it is counted the corners.</summary>
    /// <param name="by">From the rectangle to where the corners are shown.</param>
    private void DrawOutline(IMapContext context, IMapPainter painter, IReadOnlyList<Vector3> rectangle, SketchPlane plane, Vector3 by, ThemeColor color)
    {
        var points = rectangle;
        if (HasCorners(context))
        {
            points = Even(rectangle, plane.Up);
        }
        else if (_isCounting && _drag == Drag.Draw && plane.Axis != null)
        {
            // Nothing is built yet, so this is all there is to see of the number.
            var was = _towards;
            _towards = plane.Axis == (int)LevelAxis.Y ? null : (LevelAxis)plane.Axis;
            var box = LevelBounds.Around([.. rectangle, .. rectangle.Select(corner => corner + plane.Normal)])!.Value;
            var shape = context.Operations.First(operation => operation.Name == context.State.Shape);
            points = OwnOutline(context, Shapes.Request(context.State, shape, box, _towards), -plane.Normal) ?? rectangle;
            _towards = was;
        }

        if (!ReferenceEquals(points, rectangle))
        {
            Around(painter, rectangle, ThemeColor.Faint, 1);
        }

        Around(painter, points, color, 2);
        if (_isCounting)
        {
            DrawCorners(painter, [.. points.Select(point => point + by)], HasCorners(context) ? CountNow(context).Now : points.Count);
        }
    }

    private static void Around(IMapPainter painter, IReadOnlyList<Vector3> points, ThemeColor color, float width)
    {
        for (var i = 0; i < points.Count; i++)
        {
            painter.Line(points[i], points[(i + 1) % points.Count], color, width);
        }
    }

    /// <summary>Marks the corners, but not the points in the middle of a round side.</summary>
    private static void DrawCorners(IMapPainter painter, IReadOnlyList<Vector3> points, int corners)
    {
        if (corners == 1 || Vector2.Distance(painter.View.ToScreen(points[0]), painter.View.ToScreen(points[1])) < LeastBetweenDots && corners != 2)
        {
            return;
        }

        for (var i = 0; i < points.Count; i += corners == 2 ? points.Count / 2 : 1)
        {
            Dot(painter, points[i], 2.5f, ThemeColor.Text);
        }
    }

    /// <summary>For a block that is there, or that is drawn in a flat view beside everything.</summary>
    private void DrawCounts(IMapContext context, IMapPainter painter, LevelBounds box)
    {
        if (!_isCounting || _rectangle != null)
        {
            return;
        }

        if (HasCorners(context))
        {
            var plane = _frame ?? SketchPlane.Through(Vector3.Zero, Vector3.UnitY);
            var (rectangle, by) = (_outline ?? Rectangle(plane, box, Box)).In(box);
            DrawCorners(painter, [.. Even(rectangle, plane.Up).Select(point => point + by)], CountNow(context).Now);
        }

        if (context.HasPointer && painter.View.Id == context.View.Id)
        {
            painter.Label(_pointer + new Vector2(0, 34), CountText(context), ThemeColor.Accent);
        }
    }

    /// <summary>What can be counted while something is pulled.</summary>
    /// <param name="tool">Whose block it is.</param>
    /// <param name="rectangle">What was drawn.</param>
    /// <param name="plane">Where.</param>
    private sealed class Counting(BlockTool tool, IReadOnlyList<Vector3> rectangle, SketchPlane plane) : IMapCounts
    {
        // Written down in Update, because a text is asked for without the editor.
        private string _text = "";

        /// <summary>Whether it draws the outline itself, because it can become another one.</summary>
        public bool IsRectangle
        {
            get;
            init;
        }

        public bool IsOn => tool._isCounting;

        public string Text => _text;

        public string Hint(IMapContext context)
        {
            return tool.CountHint(context);
        }

        public void Update(IMapContext context, InputFrame input)
        {
            tool.Count(context, input);
            _text = tool.CountText(context);
        }

        public void Draw(IMapContext context, IMapPainter painter)
        {
            if (IsRectangle && tool._pull is { } pull)
            {
                tool.DrawOutline(context, painter, rectangle, plane, pull.Normal * Math.Max(pull.Amount, 0), ThemeColor.Accent);
            }
        }
    }
}
