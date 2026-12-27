//
// GuideTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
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

namespace Fluint.Measuring.Editor;

/// <summary>
///     Draws guides: dragging away from an edge, a face or another guide makes one that lies beside it, scrolling and digits say how far, and
///     dragging from a point makes one through two points.
/// </summary>
/// <remarks>A click works like a drag, with the button free: the guide then follows the mouse until the next click. The operation <c>create_guide</c> makes it.</remarks>
public sealed class GuideTool(ILocalizationManager? texts = null) : IMapTool
{
    public const string ToolId = "guide";

    // Less movement than this between press and release, in points, is a shaky click and not a drag.
    private const float Shake = 4;

    // After a click the mouse has to say in which direction the guide goes.
    private const float Said = 8;

    // Directions this near to an axis, as a sine, are along it.
    private const float NearAxis = 0.06f;

    private Pointed? _start, _hover;
    private Vector2 _pressed;
    private bool _isDown;
    private Vector3? _end;

    public string Id => ToolId;

    public string Title => texts.Text("tool.guide", "Guide");

    public PanelIcon Icon => MeasuringIcons.Guide;

    public Key Shortcut => Key.Y;

    public int Order => 41;

    public string OtherWords => texts.Text("tool.guide.words", "helper line construction");

    public IReadOnlyList<WheelSlice> WheelOf(IMapContext context)
    {
        return MeasuringSlices.OfTool(context, texts);
    }

    public string Hint(IMapContext context)
    {
        return _start == null ? texts.Text("hint.guide", "Drag away from an edge, a face or a guide, or from a point to another")
            : _start.Kind == PointedKind.Point ? texts.Text("hint.guide.point", "Click a second point that the guide goes through   Esc: give up")
            : texts.Text("hint.guide.way", "Move the mouse to where the guide goes   Esc: give up");
    }

    public bool GiveUp(IMapContext context)
    {
        var had = _start != null;
        Forget();
        return had;
    }

    public void Cancel(IMapContext context)
    {
        Forget();
    }

    private void Forget()
    {
        (_start, _hover, _isDown, _end) = (null, null, false, null);
    }

    public void Update(IMapContext context, InputFrame input)
    {
        if (input.KeyboardAvailable && input.IsKeyJustPressed(Key.Escape))
        {
            if (_start == null)
            {
                context.State.Tool = "select";
            }

            Forget();
            input.ConsumeAll();
            return;
        }

        if (_start is { Object.IsNone: false } gone && !context.Document.Registry.TryGetEntity(gone.Object, out _))
        {
            Forget(); // Somebody has deleted it meanwhile.
        }

        if (_start == null)
        {
            _hover = null;
            if (!context.HasPointer || !input.MouseAvailable)
            {
                return;
            }

            _hover = Pointed.Under(context, input.Pointer, true);
            // In a flat view a face is seen from the front, and there is nowhere to go from it.
            _hover = context.View.IsFlat ? _hover : _hover?.OrFace();
            if (input.IsMouseButtonJustPressed(MouseButton.Left))
            {
                input.ConsumeMouse();
                _start = _hover ?? Free(context, input.Pointer);
                (_hover, _isDown, _pressed) = (null, true, input.Pointer);
            }

            return;
        }

        var moved = input.Pointer - _pressed;
        var isDone = _isDown ? !input.Raw.IsMouseButtonHeld(MouseButton.Left) : input.IsMouseButtonJustPressed(MouseButton.Left);
        if (IsAxis(_start))
        {
            // The middle of something round has only one line that one can mean.
            context.Ask(new { op = "create_guide", at = _start.At, along = _start.Direction });
            Forget();
        }
        else if (_start.Kind == PointedKind.Point)
        {
            Through(context, input.Pointer, isDone);
        }
        else if (moved.Length() >= (_isDown ? Shake : Said))
        {
            var start = _start;
            var isDrag = _isDown;
            Forget();
            Beside(context, start, moved, input.Pointer, isDrag);
        }

        _isDown = _isDown && !isDone;
        input.ConsumeMouse();
    }

    private static bool IsAxis(Pointed start)
    {
        return start.Kind == PointedKind.Point && start.IsRound;
    }

    private static Pointed Free(IMapContext context, Vector2 pointer)
    {
        return new Pointed(PointedKind.Point, new Fluint.Layer.Measuring.MeasuredPlace(), PlaceAt(context, pointer));
    }

    private static Vector3 PlaceAt(IMapContext context, Vector2 pointer)
    {
        var place = context.View.IsFlat ? context.View.ToWorld(pointer) : context.PickSurface(pointer).Point;
        return context.GridStep > 0 ? new LevelGrid(context.GridStep, true).SnapPoint(place) : place;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Beside a line or a face
    // ---------------------------------------------------------------------------------------------------------

    private void Beside(IMapContext context, Pointed start, Vector2 moved, Vector2 pointer, bool isDrag)
    {
        var towards = start.Kind == PointedKind.Face ? start.Direction : Lines.Best(context.View, start.At, SidesOf(context, start), moved);
        context.BeginAmount(new MapAmount
        {
            Label = "guide",
            Origin = start.At,
            Along = towards,
            IsDrag = isDrag,
            CountsZero = true,
            Request = by => LevelJson.Serialize(RequestOf(start, towards, by)),
            Hint = texts.Text("hint.guide.far", "Scroll or digits: how far away")
        }, isDrag ? _pressed : pointer);
    }

    private static object RequestOf(Pointed start, Vector3 towards, float by)
    {
        var place = start.Place;
        // Copies have no ids for what is on them, so the place itself is given.
        return start.Kind == PointedKind.Face
            ? place.Face is { } face ? new { op = "create_guide", @object = place.Object, face, by } : new { op = "create_guide", at = start.At, facing = start.Direction, by }
            : place.Edge is { } edge ? new { op = "create_guide", @object = place.Object, edge, by, towards }
            : new { op = "create_guide", at = start.At, along = start.Direction, by, towards };
    }

    // In the faces beside the edge, and along the axes.
    private static List<Vector3> SidesOf(IMapContext context, Pointed start)
    {
        if (context.View.IsFlat)
        {
            var side = Vector3.Cross(context.View.Forward, start.Direction);
            return side.Length() > 1e-3f ? [Vector3.Normalize(side)] : [context.View.Right, context.View.Up];
        }

        var sides = Lines.Across(start.Direction);
        if (start.Place.Edge is { } edge && context.Document.Registry.TryGetEntity(start.Object, out var entity) && context.Document.TryGetSolid(entity, out var solid))
        {
            var pose = context.Document.PoseOf(entity);
            foreach (var face in solid.Faces)
            {
                if (!HasEdge(face, edge))
                {
                    continue;
                }

                var side = Vector3.Cross(pose.DirectionToWorld(solid.Normal(face)).ToVector3(), start.Direction);
                if (side.Length() > 1e-3f && Vector3.Normalize(side) is var way && !sides.Exists(other => Math.Abs(Vector3.Dot(other, way)) > 0.999f))
                {
                    sides.Add(way);
                }
            }
        }

        return sides;
    }

    private static bool HasEdge(SolidFace face, SolidEdge edge)
    {
        for (var i = 0; i < face.Vertices.Length; i++)
        {
            if (new SolidEdge(face.Vertices[i], face.Vertices[(i + 1) % face.Vertices.Length]) == edge)
            {
                return true;
            }
        }

        return false;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Through two points
    // ---------------------------------------------------------------------------------------------------------

    private void Through(IMapContext context, Vector2 pointer, bool isDone)
    {
        var from = _start!.At;
        _hover = Pointed.Under(context, pointer, false);
        var isPoint = _hover is { Kind: PointedKind.Point };
        var to = _hover?.At ?? PlaceAt(context, pointer);
        if (context.View.IsFlat)
        {
            to += context.View.Forward * Vector3.Dot(from - to, context.View.Forward);
        }

        var way = to - from;
        _end = way.Length() > 1e-3f && Vector2.Distance(pointer, _pressed) >= Shake ? from + (isPoint ? Vector3.Normalize(way) : Straightened(Vector3.Normalize(way))) : null;
        if (!isDone)
        {
            return;
        }

        if (_end is { } end)
        {
            context.Ask(new { op = "create_guide", at = from, along = Vector3.Normalize(end - from) });
            Forget();
        }
    }

    private static Vector3 Straightened(Vector3 way)
    {
        foreach (var axis in (ReadOnlySpan<Vector3>)[Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ])
        {
            if (Vector3.Cross(way, axis).Length() < NearAxis)
            {
                return axis;
            }
        }

        return way;
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        _start?.Draw(context, painter, ThemeColor.Accent);
        _hover?.Draw(context, painter, ThemeColor.Pending);
        if (_start != null && _end is { } end && Lines.InView(painter.View, _start.At, end - _start.At) is var (from, to))
        {
            Lines.Dashed(painter, from, to, ThemeColor.Accent, 1, 7, 5);
        }
    }
}
