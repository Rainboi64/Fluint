//
// RepeatHandles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>Handles on a selected repeat: at the last of a row, at the ends of a grid, on the axis and at the last around it, and on the mirror.</summary>
/// <remarks>One drag is one undo step. It works out what is meant, and <c>set_repeat</c> does it.</remarks>
public sealed class RepeatHandles(ILocalizationManager? texts = null) : IMapOverlay
{
    private const float Reach = 9, Shake = 3, AngleStep = 15;
    private const long DoubleClick = 400;

    private (Handle Handle, StableId Repeat, Vector2 From, bool IsMoving)? _held;
    private SetRepeatRequest? _done;
    private string _label = "";
    private Vector2 _pointer;

    // The last click on this repeat, also the one that has selected it. A handle is on top of the last one, and a double click there goes inside too.
    private (StableId Repeat, long At) _click;
    private bool _isSecond;

    private enum Grip
    {
        /// <summary>The last one along a side.</summary>
        Side,
        Axis,
        Angle,
        Mirror
    }

    /// <param name="Grip">What it changes.</param>
    /// <param name="At">Where it is.</param>
    /// <param name="Side">For the end of a side: which of its own axes.</param>
    private readonly record struct Handle(Grip Grip, Vector3 At, int Side = 0);

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (RepeatOf(context) is not { } repeat)
        {
            return;
        }

        RepeatMarks.Draw(painter, context.Document, repeat, ThemeColor.Accent);
        var isHere = painter.View.Id == context.View.Id;
        var hot = _held?.Handle.Grip is { } grip ? (grip, _held.Value.Handle.Side) : painter.Pointer is { } pointer && At(context, painter.View, repeat, pointer) is { } under ? (under.Grip, under.Side) : ((Grip, int)?)null;
        foreach (var handle in HandlesOf(context.Document, repeat))
        {
            if (painter.View.TryToScreen(handle.At, out var at))
            {
                painter.Handle(at, ThemeColor.Pending, hot == (handle.Grip, handle.Side), handle.Grip is Grip.Axis or Grip.Angle);
            }
        }

        if (_held is { IsMoving: true } && isHere && _label.Length > 0)
        {
            painter.Label(_pointer + new Vector2(0, 34), _label, ThemeColor.Accent);
        }
    }

    public void Update(IMapContext context)
    {
        var selected = RepeatOf(context) is { } repeat ? context.Document.IdOf(repeat) : StableId.None;
        if (selected != _click.Repeat)
        {
            _click = (selected, Environment.TickCount64);
        }
    }

    public bool TakesClick(IMapContext context, Vector2 point)
    {
        return RepeatOf(context) is { } repeat && At(context, context.View, repeat, point) != null;
    }

    public void Click(IMapContext context, Vector2 point)
    {
        if (RepeatOf(context) is { } repeat && At(context, context.View, repeat, point) is { } handle)
        {
            _isSecond = Environment.TickCount64 - _click.At <= DoubleClick;
            (_held, _done, _label) = ((handle, context.Document.IdOf(repeat), point, false), null, "");
        }
    }

    public void Drag(IMapContext context, Vector2 point)
    {
        _pointer = point;
        if (_held is not { } held || (!held.IsMoving && Vector2.Distance(point, held.From) < Shake))
        {
            return;
        }

        if (!held.IsMoving)
        {
            if (!DragStart.Begin(context, "set_repeat"))
            {
                _held = null;
                return;
            }

            _held = held with { IsMoving = true };
            context.Say("");
        }

        if (context.Editor.Rollback(context.Session, true).Warnings is [var kept, ..])
        {
            _held = null;
            context.Editor.Rollback(context.Session);
            context.Say(texts.Text("repeat.stopped", "Stopped. {0}", kept), true);
            return;
        }

        // Always from how it was at the start.
        if (context.Document.Registry.TryGetEntity(held.Repeat, out var repeat) && context.Document.Registry.TryGet<Repeat>(repeat, out var numbers)
            && RequestOf(context, repeat, numbers, held.Handle, point) is { } request)
        {
            _done = context.Execute(request) != null ? request : null;
        }
    }

    public void Release(IMapContext context, Vector2 point)
    {
        if (_held is { IsMoving: true } && context.Session.History.Transaction != null)
        {
            if (_done == null)
            {
                context.Editor.Rollback(context.Session);
            }
            else
            {
                context.Editor.Commit(context.Session);
            }
        }
        else if (_held is { IsMoving: false } held)
        {
            _click = (held.Repeat, Environment.TickCount64);
            if (_isSecond && context is MapController map)
            {
                map.Inside.Enter(held.Repeat, context.Pick(point));
            }
        }

        _held = null;
    }

    public bool GiveUp(IMapContext context)
    {
        (_done, _isSecond) = (null, false);
        Release(context, _pointer);
        return true;
    }

    private Entity? RepeatOf(IMapContext context)
    {
        var (session, document) = (context.Session, context.Document);
        return context.State.Tool == SelectTool.ToolId && session.Selection.Editing == null && session.Selection.Objects is [var only] && document.Motion.State == MotionState.Stopped
               && (session.History.Transaction == null || _held != null) && document.Registry.TryGetEntity(only, out var entity) && document.Registry.Has<Repeat>(entity) && !document.IsHidden(entity)
            ? entity : null;
    }

    private static Handle? At(IMapContext context, MapView view, Entity repeat, Vector2 point)
    {
        Handle? found = null;
        var least = Reach;
        foreach (var handle in HandlesOf(context.Document, repeat))
        {
            if (view.TryToScreen(handle.At, out var at) && Vector2.Distance(at, point) is var away && away <= least)
            {
                (found, least) = (handle, away);
            }
        }

        return found;
    }

    private static IEnumerable<Handle> HandlesOf(LevelDocument document, Entity repeat)
    {
        if (!document.Registry.TryGet<Repeat>(repeat, out var numbers) || numbers.Problem != null || RepeatMarks.FirstOf(document, repeat) is not { } box)
        {
            yield break;
        }

        var (frame, middle) = (document.PoseOf(repeat), box.Center);
        switch (numbers.Kind)
        {
            case RepeatKind.Row when numbers.Count > 1:
                yield return new Handle(Grip.Side, RepeatMarks.MiddleOf(numbers, frame, middle, numbers.Count - 1));
                break;
            case RepeatKind.Grid:
                foreach (var (side, end) in RepeatMarks.EndsOf(numbers, frame, middle))
                {
                    yield return new Handle(Grip.Side, end, side);
                }

                break;
            case RepeatKind.Around:
                yield return new Handle(Grip.Axis, RepeatMarks.AxisOf(numbers, frame, box).From);
                if (!numbers.IsFullCircle && numbers.Count > 1)
                {
                    yield return new Handle(Grip.Angle, RepeatMarks.MiddleOf(numbers, frame, middle, numbers.Count - 1));
                }

                break;
            case RepeatKind.Mirror:
                yield return new Handle(Grip.Mirror, MirroredFoot(frame, middle));
                break;
        }
    }

    // The point of the axis that is at the height of the first.
    private static Vector3 FootOf(Pose frame, Vector3 middle)
    {
        var up = Up(frame);
        return frame.Position + up * Vector3.Dot(middle - frame.Position, up);
    }

    private static Vector3 MirroredFoot(Pose frame, Vector3 middle)
    {
        var up = Up(frame);
        return middle - up * Vector3.Dot(middle - frame.Position, up);
    }

    private static Vector3 Up(Pose frame)
    {
        return frame.DirectionToWorld(new Double3(0, 1, 0)).ToVector3();
    }

    private SetRepeatRequest? RequestOf(IMapContext context, Entity repeat, Repeat numbers, Handle handle, Vector2 point)
    {
        var (view, frame, step) = (context.View, context.Document.PoseOf(repeat), context.GridStep);
        var middle = RepeatMarks.FirstOf(context.Document, repeat)!.Value.Center;
        var request = new SetRepeatRequest { Object = context.Document.IdOf(repeat).ToString() };
        switch (handle.Grip)
        {
            case Grip.Side:
            {
                var way = handle.At - middle;
                var others = numbers.Kind == RepeatKind.Row ? numbers.Count - 1 : ((int[])[numbers.Count, numbers.CountY, numbers.CountZ])[handle.Side] - 1;
                if (Along(view, middle, Vector3.Normalize(way), point) is not { } far)
                {
                    return null;
                }

                // How far apart they are is on the grid, and not where the last one is.
                var apart = MathF.Round(Snapping.Snap(far / others, step), 3);
                if (Math.Abs(apart) < 1e-3f)
                {
                    return null;
                }

                _label = Snapping.Metres(Math.Abs(apart));
                if (numbers.Kind == RepeatKind.Row)
                {
                    return request with { Step = Vector3.Normalize(way) * apart };
                }

                var distances = numbers.Step;
                distances[handle.Side] = distances[handle.Side] < 0 ? -apart : apart;
                return request with { Step = distances };
            }
            case Grip.Axis:
            {
                if (InPlane(view, handle.At, Up(frame), point) is not { } to)
                {
                    return null;
                }

                // Only as far as the mouse has gone, so that an axis that is not on the grid can stay so in one direction.
                var by = Snapping.SnapMove(new LevelBounds(handle.At, handle.At), to - handle.At, step);
                _label = Snapping.Metres(Vector3.Distance(FootOf(frame, middle) + by, middle));
                return request with { At = frame.Position + by };
            }
            case Grip.Angle:
            {
                var foot = FootOf(frame, middle);
                if (InPlane(view, handle.At, Up(frame), point) is not { } to || Vector3.Distance(to, foot) < 1e-3f)
                {
                    return null;
                }

                var (from, now) = (middle - foot, to - foot);
                now -= Up(frame) * Vector3.Dot(now, Up(frame));
                var degrees = MathF.Atan2(Vector3.Dot(Vector3.Cross(from, now), Up(frame)), Vector3.Dot(from, now)) * 180 / MathF.PI;
                // The same way around as before, and as many times.
                var was = numbers.Angle;
                degrees += 360 * MathF.Round((was - degrees) / 360);
                degrees = step > 0 ? MathF.Round(degrees / AngleStep) * AngleStep : MathF.Round(degrees, 1);
                degrees = numbers.Rise == 0 ? Math.Clamp(degrees, -345, 345) : degrees;
                if (Math.Abs(degrees) < 0.1f)
                {
                    return null;
                }

                _label = $"{degrees.ToString("0.#", CultureInfo.InvariantCulture)}°";
                return request with { Angle = degrees };
            }
            default:
            {
                var up = Up(frame);
                if (Along(view, handle.At, up, point) is not { } far)
                {
                    return null;
                }

                var by = Snapping.SnapAlong(handle.At, up, far, step);
                _label = Snapping.Metres(Math.Abs(Vector3.Dot(handle.At + up * by - middle, up)));
                return request with { At = frame.Position + up * by };
            }
        }
    }

    // How far along a line the mouse is, or null when one looks along it.
    private static float? Along(MapView view, Vector3 from, Vector3 way, Vector2 point)
    {
        var ray = view.IsFlat ? new MapRay(view.ToWorld(point), view.Forward) : view.RayAt(point);
        var between = Vector3.Dot(way, ray.Direction);
        var apart = 1 - between * between;
        if (apart < 1e-3f)
        {
            return null;
        }

        var offset = ray.Origin - from;
        return (Vector3.Dot(offset, way) - Vector3.Dot(offset, ray.Direction) * between) / apart;
    }

    private static Vector3? InPlane(MapView view, Vector3 at, Vector3 normal, Vector2 point)
    {
        var ray = view.IsFlat ? new MapRay(view.ToWorld(point) - view.Forward * 1e4f, view.Forward) : view.RayAt(point);
        return SpatialGizmo.InPlane(ray, at, normal);
    }
}
