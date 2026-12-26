//
// ZoomWay.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map;

/// <summary>Zooming: towards what is under the pointer, in steps that fit how far away it is.</summary>
/// <remarks>
///     In 3D the camera moves along the line under the pointer, so it goes through a doorway that is pointed at. In front of a surface it
///     stops once. Whoever goes on zooming gets through, so nobody is stuck, and one notch too many does not end behind a wall.
///     What is under the pointer is looked for once per movement, however many small steps that has.
/// </remarks>
internal sealed class ZoomWay(MapController map)
{
    /// <summary>What one notch of a wheel counts: the distance becomes 12% shorter. All amounts are natural logarithms, so they can be added up.</summary>
    public const float Notch = 0.1278334f;

    // A notch is at least as long as if the point were this far away: about a quarter of a metre.
    private const float LeastDistance = 2;

    // Where there is nothing, not even ground, one goes on as if something were at least this far away.
    private const float EmptyDistance = 10;

    // The camera stops this far in front of a surface, and gets this far when it goes through.
    private const float Front = 0.15f, Through = 0.25f;

    // The ground further away than this, in metres and in distances to what was looked at last, is as good as the horizon.
    private const float GroundReach = 50, GroundDistances = 4;

    // After this many seconds, or this many points of the mouse, it is a new movement.
    private const double Pause = 0.4;
    private const float Aside = 5;

    // What the movement goes to. Nothing solid is a place in the air.
    private (string View, LevelCamera Camera, Vector2 Pointer, Vector3 Point, bool IsSolid)? _to;
    private float _push;
    private double _since;

    /// <summary>What somebody means who points there in the 3D view: the surface, or the ground at a height of zero. Null when there is neither.</summary>
    public static Vector3? Find(MapController map, MapView view, Vector2 pointer)
    {
        // Whoever goes along with something means that, wherever the mouse is.
        if (map.Followed.PointIn(view.Id) is { } followed)
        {
            return followed;
        }

        if (ScenePicker.Seen(map.Scene, view, pointer) is { } hit)
        {
            return hit.Point;
        }

        var ray = view.RayAt(pointer);
        var distance = ray.Direction.Y == 0 ? -1 : -ray.Origin.Y / ray.Direction.Y;
        var reach = Math.Max(GroundReach, GroundDistances * Vector3.Distance(view.Camera.Position, view.Camera.Target));
        return distance > 0 && distance < reach ? ray.At(distance) : null;
    }

    /// <summary>Time goes by.</summary>
    public void Pass(double seconds)
    {
        _since += seconds;
    }

    /// <summary>The camera after zooming.</summary>
    /// <param name="view">The view as it is.</param>
    /// <param name="pointer">Where the mouse is in it.</param>
    /// <param name="amount">Positive for closer. See <see cref="Notch" />.</param>
    /// <param name="isMeant">False for what glides on after the fingers are lifted. That gets nobody through a surface.</param>
    public LevelCamera Move(MapView view, Vector2 pointer, float amount, bool isMeant = true)
    {
        if (view.IsFlat)
        {
            return view.ZoomedAt(pointer, MathF.Exp(-amount));
        }

        // Something else may have moved the camera meanwhile.
        if (_to is not { } to || _since > Pause || to.View != view.Id || to.Camera != view.Camera || Vector2.Distance(to.Pointer, pointer) > Aside)
        {
            var found = Find(map, view, pointer);
            to = (view.Id, view.Camera, pointer,
                found ?? view.RayAt(pointer).At(Math.Max(EmptyDistance, Vector3.Distance(view.Camera.Position, view.Camera.Target))), found != null);
            _push = 0;
        }

        _since = 0;
        var distance = Vector3.Distance(view.Camera.Position, to.Point);
        var step = Math.Max(distance, LeastDistance) * (1 - MathF.Exp(-amount));
        var isPast = false;
        if (step >= distance - Front && amount > 0)
        {
            if (!to.IsSolid)
            {
                isPast = step >= distance;
            }
            else if (distance > Front + 1e-3f)
            {
                (step, _push) = (distance - Front, 0);
            }
            else
            {
                _push += isMeant ? amount : 0;
                isPast = _push > Notch * 0.99f;
                step = isPast ? distance + Through - Front : 0;
            }
        }
        else
        {
            _push = 0;
        }

        var camera = step == 0 ? view.Camera : view.Approached(to.Point, step);
        _to = isPast ? null : to with { Camera = camera };
        return camera;
    }
}
