//
// MouseHand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Editor;

/// <summary>The mouse as an <see cref="ILevelHand" />: it holds what is under it, and lets go with the speed that it has then.</summary>
/// <param name="hand">What it works with.</param>
/// <param name="clock">For the speed of the mouse.</param>
internal sealed class MouseHand(ILevelHand hand, TimeProvider clock)
{
    // A hand that shakes a little while it clicks does not mean to drag.
    private const float Shake = 4;

    // The speed is that of the last moment. In a longer one the hand has already gone another way, and a shorter one has only one or two pictures in it.
    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(70);

    // The button often comes up a picture after the last movement, and that is no rest.
    private static readonly TimeSpan NoRest = TimeSpan.FromMilliseconds(25);

    private readonly List<(long Time, Vector3 At)> _trail = [];
    private (LevelDocument Document, MapHit Hit, MotionId What, string View, Vector2 From)? _held;

    /// <summary>Whether it pulls something, and has not only been pressed on it.</summary>
    public bool IsPulling
    {
        get;
        private set;
    }

    /// <summary>The button goes down on something that moves.</summary>
    public void Press(IMapContext context, MapHit hit, Vector2 point)
    {
        _held = hit.Mover is { } what ? (context.Document, hit, what, context.View.Id, point) : null;
        IsPulling = false;
        _trail.Clear();
    }

    public void Drag(IMapContext context, Vector2 point)
    {
        if (_held is not { } held || (!IsPulling && Vector2.Distance(point, held.From) < Shake))
        {
            return;
        }

        var target = TargetOf(context.View, point, held.Hit.Point);
        IsPulling = hand.Hold(held.Document, held.What, held.Hit.Point, target);
        if (!IsPulling)
        {
            _held = null; // Somebody has stopped the run, or a script has taken it away.
            return;
        }

        Note(target);
    }

    /// <summary>The button goes up.</summary>
    /// <returns>What it was only a click on, or null.</returns>
    public MapHit? Release(IMapContext context, Vector2 point)
    {
        if (_held is not { } held)
        {
            return null;
        }

        var wasPulling = IsPulling;
        (_held, IsPulling) = (null, false);
        if (!wasPulling)
        {
            return held.Document == context.Document ? held.Hit : null;
        }

        // The editor may have to end this in the middle, with another view.
        if (context.View.Id == held.View)
        {
            Note(TargetOf(context.View, point, held.Hit.Point));
        }

        hand.LetGo(held.Document, Speed());
        return null;
    }

    /// <summary>A line from what is held to the mouse, in the view where that is.</summary>
    public void Draw(IMapPainter painter, LevelMotion motion)
    {
        if (IsPulling && _held?.View == painter.View.Id && motion.Hand is { } held && motion.WayOf(held.What) is { } way)
        {
            painter.Line(way.Moved(held.AtRest).ToVector3(), held.Target.ToVector3(), Layer.UI.ThemeColor.Accent, 1.5f);
        }
    }

    // It stays as far away from the viewer as it was.
    private static Vector3 TargetOf(MapView view, Vector2 pointer, Vector3 plane)
    {
        var ray = view.RayAt(pointer);
        return ray.At(Vector3.Dot(plane - ray.Origin, view.Forward) / Vector3.Dot(ray.Direction, view.Forward));
    }

    private void Note(Vector3 at)
    {
        var now = clock.GetTimestamp();
        _trail.Add((now, at));
        // One that is older stays: with slow pictures it is the only other one.
        while (_trail.Count > 2 && clock.GetElapsedTime(_trail[1].Time, now) >= Moment)
        {
            _trail.RemoveAt(0);
        }
    }

    private Vector3 Speed()
    {
        if (_trail.Count < 2)
        {
            return Vector3.Zero;
        }

        var (end, at) = _trail[^1];
        var moved = _trail.FindLastIndex(one => one.At != at) + 1;
        if (moved > 0 && clock.GetElapsedTime(_trail[moved].Time, end) <= NoRest)
        {
            end = _trail[moved].Time;
        }

        var (begin, from) = _trail[0];
        var seconds = clock.GetElapsedTime(begin, end).TotalSeconds;
        return seconds > 0 ? (at - from) / (float)seconds : Vector3.Zero;
    }
}
