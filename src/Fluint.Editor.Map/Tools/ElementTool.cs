//
// ElementTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Panels;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>The first tool of Edit mode: picks corners, edges and faces of the block, and moves them.</summary>
/// <remarks>It follows the same rules as <see cref="SelectTool" />. The moving itself is <see cref="IMapContext.BeginDrag" />.</remarks>
public sealed class ElementTool(ILocalizationManager? texts = null) : IMapTool
{
    public const string ToolId = "pick";

    private IReadOnlyList<ElementHit> _hits = [];
    private GizmoPart? _hotPart;
    private Vector2 _lastClick = new(float.NaN, float.NaN);
    private Vector2 _marqueeEnd;
    private GizmoPart? _part;
    private Press _press;
    private Vector2 _pressPoint;
    private string _pressView = "";

    private enum Press
    {
        None,
        Down,
        Marquee
    }

    public string Id => ToolId;

    public string Title => texts.Text("edit.tool", "Pick");

    public PanelIcon Icon => Icons.Select;

    public Key Shortcut => Key.V;

    public int Order => 0;

    public bool IsForElements => true;

    public string Hint(IMapContext context)
    {
        var keys = MapKeys.Of(context);
        var leave = keys.NameOf(MapKeys.EditMode);
        var selection = context.Session.Selection;
        var faces = (selection.Faces.IsEmpty ? ""
                : texts.Text("edit.hint.faces", "{0}: pull out   {1}: inset", keys.NameOf(MapKeys.Extrude), keys.NameOf(MapKeys.Inset)) + "   ")
            + (selection.Faces.IsEmpty && selection.Edges.IsEmpty ? "" : texts.Text("edit.hint.round", "{0}: round", keys.NameOf(MapKeys.Round)) + "   ");
        return _press == Press.Marquee
            ? texts.Text("edit.hint.box", "To the right: what is completely inside   To the left: everything it touches")
            : context.Session.Selection.Picked.Any()
                ? texts.Text("edit.hint.picked", "{0} or drag: move   {1}: turn   {2}: resize   {3}Shift: add or remove   Click again: the next one there   {4}: leave Edit mode",
                    keys.NameOf(MapKeys.Move), keys.NameOf(MapKeys.Rotate), keys.NameOf(MapKeys.Scale), faces, leave)
                : texts.Text("edit.hint.none", "Click or drag a box to pick   {0}, {1}, {2}: corners, edges, faces   {3}: leave Edit mode",
                    keys.NameOf(MapKeys.Corners), keys.NameOf(MapKeys.Edges), keys.NameOf(MapKeys.Faces), leave);
    }

    public void Update(IMapContext context, InputFrame input)
    {
        if (context.Session.Selection.Editing is not { } kind)
        {
            return;
        }

        if (_press == Press.None)
        {
            Hover(context, input, kind);
            if (context.HasPointer && input.IsMouseButtonJustPressed(MouseButton.Left))
            {
                (_press, _part) = (Press.Down, _hotPart);
                _pressPoint = _marqueeEnd = input.Pointer;
                _pressView = context.View.Id;
                _hits = context.PickElements(input.Pointer, kind);
                input.ConsumeMouse();
            }

            return;
        }

        if (MapKeys.Of(context).IsPressed(input, MapKeys.Cancel, true))
        {
            Cancel(context);
            input.ConsumeAll();
            return;
        }

        _marqueeEnd = input.Pointer;
        if (_press == Press.Down && Vector2.Distance(input.Pointer, _pressPoint) >= SelectTool.DragThreshold && StartMove(context, input))
        {
            Cancel(context);
        }
        else if (!input.Raw.IsMouseButtonHeld(MouseButton.Left))
        {
            if (_press == Press.Down)
            {
                Click(context, input);
            }
            else
            {
                PickInside(context, input, kind);
            }

            Cancel(context);
        }

        input.ConsumeMouse();
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (_press == Press.Marquee)
        {
            if (painter.View.Id == _pressView)
            {
                painter.Rectangle(_pressPoint, _marqueeEnd, ThemeColor.Accent, _marqueeEnd.X < _pressPoint.X);
            }
        }
        else if (!painter.View.IsFlat && context.SelectionBounds is { } box)
        {
            SpatialGizmo.Draw(painter, box, MapGizmo.Move, context.View.IsFlat ? null : _part ?? _hotPart);
        }
    }

    public void Cancel(IMapContext context)
    {
        (_press, _part, _hits) = (Press.None, null, []);
    }

    private void Hover(IMapContext context, InputFrame input, ElementKind kind)
    {
        _hotPart = null;
        if (!context.HasPointer || !input.MouseAvailable)
        {
            return;
        }

        if (!context.View.IsFlat && context.SelectionBounds is { } box)
        {
            _hotPart = SpatialGizmo.At(context.View, box, MapGizmo.Move, input.Pointer);
        }

        if (_hotPart == null && context.PickElements(input.Pointer, kind) is [var first, ..])
        {
            context.HoveredElements = first.Elements;
        }
    }

    private void Click(IMapContext context, InputFrame input)
    {
        var session = context.Session;
        var adds = input.Raw.IsShiftHeld() || input.Raw.IsCommandHeld();
        if (_hits.Count == 0)
        {
            if (!adds && _part == null)
            {
                session.Selection = session.Selection.Picking([]);
            }

            return;
        }

        var picked = session.Selection.Picked.ToHashSet();
        var choice = 0;

        // A second click at the same place means "not that, the one under it".
        if (!adds && Vector2.Distance(_lastClick, _pressPoint) < SelectTool.DragThreshold)
        {
            choice = (_hits.ToList().FindIndex(hit => picked.SetEquals(hit.Elements)) + 1) % _hits.Count;
        }

        _lastClick = _pressPoint;
        var elements = _hits[choice].Elements;
        session.Selection = session.Selection.Picking(!adds ? elements : elements.All(picked.Contains) ? picked.Except(elements) : picked.Union(elements));
    }

    /// <summary>What was grabbed follows the mouse from here on. False when nothing was, and the drag is a box to pick with.</summary>
    private bool StartMove(IMapContext context, InputFrame input)
    {
        var session = context.Session;
        if (_part is { } part && context.SelectionBounds is { } box)
        {
            context.BeginDrag(_pressPoint, box.Center, part.Axis);
            return true;
        }

        var picked = session.Selection.Picked.ToHashSet();
        var grabbed = _hits.FirstOrDefault(hit => hit.Elements.Any(picked.Contains));
        if (grabbed.Elements == null && _hits is [{ OnLine: true } first, ..] && !input.Raw.IsShiftHeld())
        {
            grabbed = first;
            session.Selection = session.Selection.Picking(first.Elements);
        }

        if (grabbed.Elements == null)
        {
            _press = Press.Marquee;
            return false;
        }

        context.BeginDrag(_pressPoint, grabbed.Point);
        return true;
    }

    private void PickInside(IMapContext context, InputFrame input, ElementKind kind)
    {
        var session = context.Session;
        var found = context.PickElementsInside(_pressPoint, input.Pointer, kind, input.Pointer.X >= _pressPoint.X);
        session.Selection = session.Selection.Picking(input.Raw.IsShiftHeld() ? session.Selection.Picked.Concat(found) : found);
    }
}
