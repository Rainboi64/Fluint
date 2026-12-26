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
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

// How many corners the shape in the rectangle has, and into how many parts its surface is divided. A key gives scrolling and digits
// to the one, then to the other, then back: while the rectangle is drawn, while it is pulled, and while the block can still be
// adjusted. The mouse goes on doing what it did.
public sealed partial class BlockTool
{
    private const string Box = "create_box";

    private static readonly string[] Created = ["@created"];

    // Closer together on the screen than this, in points, the marks of corners would only be a line.
    private const float LeastBetweenDots = 7;

    // Thinner parts than this, in metres, cannot be told apart. A block that is only being pulled up begins with fewer.
    private const float Thinnest = 0.002f;

    private readonly TypedNumber _count = new();

    // Of the block that can be adjusted, or that is pulled. And of the one that is drawn at the moment: until it is there, the other can still be adjusted.
    private BlockCounts _counts = BlockCounts.Plain;
    private BlockCounts _drawn = BlockCounts.Plain;

    // The same list as long as nothing has changed, so that whoever has calculated something with it knows that.
    private (IReadOnlyList<Vector3> Rectangle, int Corners, IReadOnlyList<Vector3> Points)? _even;

    // The plane the block was drawn on, which says where its corners are.
    private SketchPlane? _frame;
    private Counted _counting;

    // The one direction whose parts are counted, or null for all.
    private int? _countedAxis;

    // Its outline was drawn with lines, so it has the corners it has.
    private bool _isFree;
    private (string Request, IReadOnlyList<Vector3>? Points)? _own;
    private PartGrid? _grid;

    /// <summary>What scrolling and digits are for.</summary>
    private enum Counted
    {
        Nothing,
        Corners,
        Parts
    }

    public BlockCounts? CountsOf(IMapContext context)
    {
        return _drag == Drag.None && _pull == null && BoxOf(context) != null ? HasCorners(context) ? _counts : _counts with { Corners = null } : null;
    }

    public void Change(IMapContext context, BlockCounts counts)
    {
        if (_drag == Drag.None && BoxOf(context) is { } box)
        {
            _counts = new BlockCounts(Math.Clamp(counts.Corners ?? _counts.Corners ?? EvenOutline.Rectangle, 1, EvenOutline.Most),
                InLimits(counts.PartsX), InLimits(counts.PartsY), InLimits(counts.PartsZ));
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
        return _drag == Drag.Draw || _pull != null || BoxOf(context) != null;
    }

    private bool CanCountCorners(IMapContext context)
    {
        return HasCorners(context) || OwnCount(context) != null;
    }

    // A hole has no surface of its own to divide.
    private bool CanCountParts()
    {
        return _pull is not { Amount: < 0 } pull || pull.Built(pull.Amount) != null;
    }

    private Counted Next(IMapContext context)
    {
        return _counting == Counted.Nothing && CanCountCorners(context) ? Counted.Corners
            : _counting != Counted.Parts && CanCountParts() ? Counted.Parts
            : Counted.Nothing;
    }

    private BlockCounts Now => _drag == Drag.Draw ? _drawn : _counts;

    private static int InLimits(int parts)
    {
        return Math.Clamp(parts, 1, BlockCounts.MostParts);
    }

    private static int[] PartsOf(BlockCounts counts)
    {
        return [counts.PartsX, counts.PartsY, counts.PartsZ];
    }

    private (int Now, int Least, int Most) CountNow(IMapContext context)
    {
        if (OwnCount(context) is not var (shape, option))
        {
            return (Now.Corners ?? EvenOutline.Rectangle, 1, EvenOutline.Most);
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
            _drawn = _drawn with { Corners = count };
        }
        else
        {
            _counts = _counts with { Corners = count };
        }

        Rebuild(context);
    }

    /// <summary>Changes the parts of the direction that is counted, or of all.</summary>
    private void SetParts(IMapContext context, Func<int, int> change)
    {
        var parts = PartsOf(Now);
        for (var axis = 0; axis < 3; axis++)
        {
            parts[axis] = _countedAxis is null || _countedAxis == axis ? InLimits(change(parts[axis])) : parts[axis];
        }

        var counts = Now with { PartsX = parts[0], PartsY = parts[1], PartsZ = parts[2] };
        if (counts == Now)
        {
            return;
        }

        (_drawn, _counts) = _drag == Drag.Draw ? (counts, _counts) : (_drawn, counts);
        Rebuild(context);
    }

    private void Rebuild(IMapContext context)
    {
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
        var keys = MapKeys.Of(context);
        if (!CanCount(context) || _counting == Counted.Corners && !CanCountCorners(context) || _counting == Counted.Parts && !CanCountParts())
        {
            _counting = Counted.Nothing;
        }

        if (CanCount(context) && keys.IsPressed(input, MapKeys.Counts))
        {
            (_counting, _countedAxis) = (Next(context), null);
            _count.Clear();
            context.Say(""); // So that the line at the bottom shows what it does now.
            input.ConsumeKeyboard();
        }

        if (_counting == Counted.Nothing)
        {
            return false;
        }

        if (_counting == Counted.Parts)
        {
            foreach (var (action, axis) in ((string, int)[])[(MapKeys.AxisX, 0), (MapKeys.AxisY, 1), (MapKeys.AxisZ, 2)])
            {
                if (keys.IsPressed(input, action))
                {
                    _countedAxis = _countedAxis == axis ? null : axis;
                    _count.Clear();
                    input.ConsumeKeyboard();
                }
            }
        }

        if (context.Scroll != 0)
        {
            _count.Clear();
            Set(now => now + context.Scroll);
        }
        else if (_count.Take(input, true))
        {
            input.ConsumeKeyboard();
            if (_count.Value is >= 1 and var typed) // Anything less is on the way to a number.
            {
                Set(_ => (int)Math.Min(typed, 1000));
            }
        }

        return true;

        void Set(Func<int, int> change)
        {
            if (_counting == Counted.Parts)
            {
                SetParts(context, change);
            }
            else
            {
                SetCount(context, change(CountNow(context).Now));
            }
        }
    }

    private string CountHint(IMapContext context)
    {
        var keys = MapKeys.Of(context);
        var next = keys.NameOf(MapKeys.Counts) + ": " + Next(context) switch
        {
            Counted.Corners => texts.Text("block.hint.count", "how many {0}", WhatIsCounted(context)),
            Counted.Parts => texts.Text("block.hint.parts", "how many parts"),
            _ => texts.Text("block.hint.back", "back")
        };
        return _counting switch
        {
            Counted.Corners => texts.Text("block.hint.counting", "Scroll or digits: how many {0}", WhatIsCounted(context)) + "   " + next,
            Counted.Parts => texts.Text("block.hint.dividing", "Scroll or digits: into how many parts   {0}, {1}, {2}: one direction",
                keys.NameOf(MapKeys.AxisX), keys.NameOf(MapKeys.AxisY), keys.NameOf(MapKeys.AxisZ)) + "   " + next,
            _ => next
        };
    }

    private string WhatIsCounted(IMapContext context)
    {
        return OwnCount(context) is var (_, option) ? texts.Text($"option.{option.Name}", option.Name.Replace('_', ' ')).ToLowerInvariant() : texts.Text("block.corners", "corners");
    }

    private string CountText(IMapContext context)
    {
        if (_counting == Counted.Parts)
        {
            var parts = PartsOf(Now);
            var text = string.Join(" × ", parts);
            // Nothing is built in the middle of a drag. For a plain box one knows it anyway.
            int? points = _drag != Drag.Draw ? GridOf(context)?.Points
                : HasCorners(context) && Now.Corners == EvenOutline.Rectangle ? (parts[0] + 1) * (parts[1] + 1) * (parts[2] + 1) - (parts[0] - 1) * (parts[1] - 1) * (parts[2] - 1) : null;
            return points is { } known ? $"{text} · {texts.Text("block.points", "{0} points", known)}" : text;
        }

        var count = CountNow(context).Now;
        return OwnCount(context) != null ? $"{count} {WhatIsCounted(context)}"
            : count switch
            {
                1 => texts.Text("block.one_side", "1 side, round"),
                2 => texts.Text("block.two_sides", "2 sides, round"),
                _ => texts.Text("edit.some_corners", "{0} corners", count)
            };
    }

    // ---------------------------------------------------------------------------------------------------------
    // The parts
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Adds what divides the block, when it is divided at all.</summary>
    /// <param name="request">What builds it in one piece.</param>
    /// <param name="box">What it fills.</param>
    /// <param name="outline">What was pulled, for a block that was not drawn as a box.</param>
    private string Divided(string request, LevelBounds box, Outline? outline)
    {
        var parts = PartsOf(_counts);
        if (parts.All(count => count == 1))
        {
            return request;
        }

        var size = box.Size;
        Vector3[]? along = null;
        if (_frame is { Axis: null } plane && outline != null)
        {
            // Stretched with its handles it leans, and the planes lean with it: each goes through two of its directions.
            var (points, by) = outline.In(box);
            var stretch = new Vector3(Of(0), Of(1), Of(2));
            var (right, up) = (plane.Right * stretch, plane.Up * stretch);
            Vector3[] ways = [Vector3.Normalize(Vector3.Cross(up, by)), Vector3.Normalize(Vector3.Cross(by, right)), Vector3.Normalize(Vector3.Cross(right, up))];
            var order = OrderOf(plane);
            along = [ways[order[0]], ways[order[1]], ways[order[2]]];
            for (var axis = 0; axis < 3; axis++)
            {
                var heights = points.Concat(points.Select(point => point + by)).Select(point => Vector3.Dot(point, along[axis])).ToList();
                size[axis] = heights.Max() - heights.Min();
            }
        }

        for (var axis = 0; axis < 3; axis++)
        {
            parts[axis] = Math.Clamp((int)(size[axis] / Thinnest), 1, parts[axis]);
        }

        var divide = along == null ? LevelJson.Serialize(new { op = "divide", objects = Created, parts }) : LevelJson.Serialize(new { op = "divide", objects = Created, parts, along });
        return $"[{request},{divide}]";

        float Of(int axis)
        {
            return outline.Box.Size[axis] > 0 ? box.Size[axis] / outline.Box.Size[axis] : 1;
        }
    }

    /// <summary>Which direction of a plane is nearest to X, to Y and to Z: 0 is right, 1 up, 2 away from it.</summary>
    private static int[] OrderOf(SketchPlane plane)
    {
        Vector3[] ways = [plane.Right, plane.Up, plane.Normal];
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        return orders.MaxBy(order => Enumerable.Range(0, 3).Sum(axis => Math.Abs(ways[order[axis]][axis])))!;
    }

    /// <summary>The corners and lines of what is built, or of what is just pulled.</summary>
    private PartGrid? GridOf(IMapContext context)
    {
        IEnumerable<Change>? changes = _pull != null ? context.Session.History.Transaction?.Changes : Current(context)?.Step.Changes;
        if (changes == null)
        {
            return null;
        }

        List<(Solid Solid, Pose Pose)> solids = [];
        foreach (var change in changes)
        {
            if (change.Kind == ChangeKind.EntityCreated && context.Document.Registry.TryGetEntity(change.EntityId, out var entity) && context.Document.TryGetSolid(entity, out var solid))
            {
                solids.Add((solid, context.Document.PoseOf(entity)));
            }
        }

        if (_grid == null || !_grid.IsOf(solids))
        {
            var ways = _frame is { Axis: null } plane ? OrderOf(plane).Select(way => way == 0 ? plane.Right : way == 1 ? plane.Up : plane.Normal).ToArray() : [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];
            _grid = new PartGrid(solids, ways);
        }

        return _grid;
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
        var corners = Now.Corners ?? EvenOutline.Rectangle;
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
        else if (_counting != Counted.Nothing && _drag == Drag.Draw && plane.Axis != null)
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
        if (_counting == Counted.Corners)
        {
            DrawCorners(painter, [.. points.Select(point => point + by)], HasCorners(context) ? CountNow(context).Now : points.Count);
        }
        else if (_counting == Counted.Parts && _drag == Drag.Draw)
        {
            DrawLines(painter, plane, points);
        }

        DrawCountText(context, painter, [.. rectangle, .. rectangle.Select(corner => corner + by)]);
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
        if (_counting == Counted.Nothing || _rectangle != null)
        {
            return;
        }

        var plane = _frame ?? SketchPlane.Through(Vector3.Zero, Vector3.UnitY);
        var (rectangle, by) = (_outline ?? Rectangle(plane, box, Box)).In(box);
        if (_counting == Counted.Parts && context.State.PendingBlock == null)
        {
            GridOf(context)?.Draw(painter, _countedAxis);
        }
        else if (HasCorners(context))
        {
            IReadOnlyList<Vector3> corners = [.. Even(rectangle, plane.Up).Select(point => point + by)];
            if (_counting == Counted.Parts)
            {
                DrawLines(painter, plane, corners);
            }
            else
            {
                DrawCorners(painter, corners, CountNow(context).Now);
            }
        }

        DrawCountText(context, painter, [.. rectangle, .. rectangle.Select(corner => corner + by)]);
    }

    /// <summary>The number, beside what is counted and not on it.</summary>
    private void DrawCountText(IMapContext context, IMapPainter painter, IReadOnlyList<Vector3> around)
    {
        if (_counting == Counted.Nothing || painter.View.Id != context.View.Id)
        {
            return;
        }

        var (right, top) = (float.NegativeInfinity, float.PositiveInfinity);
        foreach (var point in around)
        {
            if (painter.View.TryToScreen(point, out var at))
            {
                (right, top) = (Math.Max(right, at.X), Math.Min(top, at.Y));
            }
        }

        var text = CountText(context);
        // The plate is centred on the point, and a letter is about six points wide.
        painter.Label(new Vector2(right + 20 + text.Length * 3f, top + 8), text, ThemeColor.Accent);
    }

    /// <summary>In the middle of a drag: where an outline will be divided.</summary>
    private void DrawLines(IMapPainter painter, SketchPlane plane, IReadOnlyList<Vector3> outline)
    {
        var order = OrderOf(plane);
        var flat = outline.Select(plane.ToPlane).ToArray();
        var parts = PartsOf(Now);
        List<Vector3> dots = [];
        for (var way = 0; way < 2; way++)
        {
            var axis = Array.IndexOf(order, way);
            var (least, most) = (flat.Min(point => point[way]), flat.Max(point => point[way]));
            var color = _countedAxis is null || _countedAxis == axis ? ThemeColor.Accent : ThemeColor.Muted;
            for (var i = 1; i < parts[axis]; i++)
            {
                var ends = Crossings(flat, way, least + (most - least) * i / parts[axis]);
                for (var end = 0; end + 1 < ends.Count; end += 2)
                {
                    painter.Line(plane.ToWorld(ends[end]), plane.ToWorld(ends[end + 1]), color, 1);
                    dots.Add(plane.ToWorld(ends[end]));
                    dots.Add(plane.ToWorld(ends[end + 1]));
                }
            }
        }

        foreach (var dot in dots.Count > 2 * 2 * BlockCounts.MostParts ? [] : dots)
        {
            Dot(painter, dot, 2, ThemeColor.Text);
        }
    }

    /// <summary>Where a line across an outline goes in and out, in order.</summary>
    private static List<Vector2> Crossings(Vector2[] outline, int way, float at)
    {
        List<Vector2> found = [];
        for (var i = 0; i < outline.Length; i++)
        {
            var (from, to) = (outline[i], outline[(i + 1) % outline.Length]);
            if (from[way] < at != to[way] < at)
            {
                found.Add(from + (to - from) * ((at - from[way]) / (to[way] - from[way])));
            }
        }

        return [.. found.OrderBy(point => point[1 - way])];
    }

    /// <summary>What can be counted while something is pulled.</summary>
    /// <param name="tool">Whose block it is.</param>
    /// <param name="rectangle">What was drawn.</param>
    /// <param name="plane">Where.</param>
    private sealed class Counting(BlockTool tool, IReadOnlyList<Vector3> rectangle, SketchPlane plane) : IMapCounts
    {
        /// <summary>Whether it draws the outline itself, because it can become another one.</summary>
        public bool IsRectangle
        {
            get;
            init;
        }

        public bool IsOn => tool._counting != Counted.Nothing;

        public string Hint(IMapContext context)
        {
            return tool.CountHint(context);
        }

        public IEnumerable<PanelAction> ActionsOf(IMapContext context)
        {
            return tool.CountActions(context);
        }

        public void Update(IMapContext context, InputFrame input)
        {
            tool.Count(context, input);
        }

        public void Draw(IMapContext context, IMapPainter painter)
        {
            if (tool._pull is not { } pull)
            {
                return;
            }

            var by = pull.Normal * Math.Max(pull.Amount, 0);
            if (IsRectangle && (tool._counting != Counted.Parts || by == Vector3.Zero)) // Under the grid of the block it would only be in the way.
            {
                tool.DrawOutline(context, painter, rectangle, plane, by, ThemeColor.Accent);
            }
            else
            {
                tool.DrawCountText(context, painter, [.. rectangle, .. rectangle.Select(corner => corner + by)]);
            }

            if (tool._counting == Counted.Parts)
            {
                tool.GridOf(context)?.Draw(painter, tool._countedAxis);
            }
        }
    }
}
