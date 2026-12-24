//
// KeepInSight.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Others;

/// <summary>Moves the 3D camera when the place of whoever the person follows is no longer in sight, until the person moves it.</summary>
/// <remarks>
///     It compares the camera with the one it left behind. So it does not matter how it was moved: mouse, touchpad, a key or a
///     command, each of them ends it.
/// </remarks>
internal sealed class KeepInSight(MapController map, ILocalizationManager? texts)
{
    // The part of the view at each side where a place is too close to the edge, and how small a metre may become, in points.
    private const float Edge = 0.2f, SmallestMetre = 6;

    // In metres. From closer one sees only one wall, from further away nothing of what is built.
    private const float Nearest = 4, Furthest = 30;

    private const float Speed = 6;

    private bool _isMoving;
    private LevelCamera _left;
    private string? _view;
    private LevelWork? _whom;

    public void Update(double seconds)
    {
        var state = map.State.Others;
        if (state.Following is not { } whom)
        {
            _whom = null;
            return;
        }

        // Of several 3D views the one that was used last, and then always that one.
        if (whom != _whom)
        {
            _view = map.State.FindView(LevelViews.NameOf(LevelView.Perspective));
        }

        if (map.Others.All.FirstOrDefault(other => other.Work == whom) is not { } other || _view is not { } name || !map.State.Views.ContainsKey(name) || map.State.DirectionOf(name) != LevelView.Perspective || !map.Session.Cameras.TryGetValue(name, out var camera))
        {
            state.Following = _whom = null; // They left, another level is open, or there is no 3D view.
            return;
        }

        if (whom != _whom)
        {
            (_whom, _left, _isMoving) = (whom, camera, false);
        }

        if (camera != _left)
        {
            state.Following = _whom = null;
            map.Say(texts.Text("others.stopped", "The 3D view does not follow {0} any more, because the camera was moved.", other.Name));
            return;
        }

        // Not while something is dragged: it would move away under the mouse. And from a flat view nobody can tell how deep they mean.
        if (state.AreHidden || map.IsDragging || other.Pointer is not { View: null or LevelView.Perspective } pointer || map.ViewOf(name) is not { } view)
        {
            return;
        }

        _isMoving |= !IsInSight(view, pointer.Position);
        if (!_isMoving)
        {
            return;
        }

        var distance = Math.Clamp(Vector3.Distance(camera.Position, camera.Target), Nearest, Furthest);
        var goal = camera with { Position = pointer.Position - view.Forward * distance, Target = pointer.Position };
        var part = 1 - MathF.Exp(-Speed * (float)seconds);
        _isMoving = Vector3.Distance(camera.Position, goal.Position) > 0.01f || Vector3.Distance(camera.Target, goal.Target) > 0.01f;
        _left = !_isMoving ? goal : camera with
        {
            Position = Vector3.Lerp(camera.Position, goal.Position, part), Target = Vector3.Lerp(camera.Target, goal.Target, part)
        };
        map.Session.Cameras[name] = _left;
    }

    private static bool IsInSight(MapView view, Vector3 place)
    {
        var margin = view.Size * Edge;
        return view.TryToScreen(place, out var at) && at.X > margin.X && at.Y > margin.Y && at.X < view.Size.X - margin.X && at.Y < view.Size.Y - margin.Y
               && view.MetresPerPoint(place) * SmallestMetre < 1;
    }
}
