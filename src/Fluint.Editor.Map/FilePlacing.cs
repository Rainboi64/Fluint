//
// FilePlacing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>Files that are dragged into a view. While one is held there the level already has it, in a transaction that is not closed yet.</summary>
/// <param name="map">The editor.</param>
/// <param name="placers">Asked for every time, because they come and go with their modules.</param>
/// <param name="texts">The translations, or null for English.</param>
public sealed class FilePlacing(MapController map, Func<IReadOnlyList<IFilePlacer>> placers, ILocalizationManager? texts)
{
    // Far away the ground is only a line, and one point of the mouse would be a kilometre.
    private const float Farthest = 1000;

    private DropAnswer? _answer;
    private bool _isAsked;
    private EditResult? _result;
    private LevelSession? _session;
    private (string Path, Vector3 At)? _tried;

    /// <summary>What a view says about something that is held over it, and shows it there.</summary>
    /// <returns>Null when it is no file.</returns>
    public DropAnswer? Ask(LevelView kind, PanelDrop drop)
    {
        if (drop.Item.Kind != PanelDrag.File)
        {
            return null;
        }

        _isAsked = true;
        var path = drop.Item.Value;
        if (!placers().Any(placer => placer.CanPlace(path)))
        {
            return new DropAnswer(texts.Text("drop.unknown", "Nothing can place this kind of file in a level yet"), true);
        }

        if (map.Edit.IsOn)
        {
            return new DropAnswer(texts.Text("drop.edit", "Leave Edit mode first"), true);
        }

        if ((_session == null && map.IsDragging) || map.Transform.IsRunning)
        {
            return new DropAnswer(texts.Text("drop.busy", "Something else is being moved now"), true);
        }

        if (map.ViewOf(kind) is not { } view)
        {
            return new DropAnswer(texts.Text("drop.closed", "This view is not on the screen"), true);
        }

        var tried = (path, PositionIn(view, drop.Position ?? view.Size * 0.5f));
        if (tried == _tried && _session?.History.Transaction != null)
        {
            return _answer;
        }

        _tried = tried;
        return _answer = Show(path, tried.Item2, drop.Item.Label);
    }

    /// <summary>It was let go where <see cref="Ask" /> allowed it.</summary>
    public void Drop()
    {
        if (_session is not { } session || _result is not { } result)
        {
            return;
        }

        Forget();
        if (session.History.Transaction != null && map.Run(() => map.Editor.Commit(session)) != null)
        {
            session.Selection = SelectTool.Outermost(map, result);
        }
    }

    /// <summary>At the end of every frame: what is not held over a view any more is not in the level either.</summary>
    public void Update()
    {
        if (!_isAsked && _session != null)
        {
            Cancel();
        }

        _isAsked = false;
    }

    /// <summary>Takes back what was only shown.</summary>
    public void Cancel()
    {
        if (_session?.History.Transaction != null)
        {
            map.Editor.Rollback(_session);
        }

        Forget();
    }

    private DropAnswer Show(string path, Vector3 at, string label)
    {
        try
        {
            var operation = placers().Place(path, at);
            _result = null;
            if (_session?.History.Transaction == null)
            {
                _session = map.Session;
                map.Editor.Begin(_session, (string?)operation["op"] ?? "place_file");
            }
            else
            {
                map.Editor.Rollback(_session, true); // Always from the state before, as with every drag.
            }

            var result = Unsnapped(_session, operation.ToJsonString());
            if (result.Ok)
            {
                _result = result;
                return new DropAnswer(texts.Text("drop.place", "Place it here: {0}", label));
            }

            return new DropAnswer(result.Error!.Message, true);
        }
        catch (LevelEditException exception)
        {
            return new DropAnswer(exception.Hint == null ? exception.Message : $"{exception.Message} {exception.Hint}", true);
        }
    }

    // The position is on the grid already, or the person holds the key that switches it off.
    private EditResult Unsnapped(LevelSession session, string json)
    {
        var grid = session.Grid;
        session.Grid = grid with { Snap = false };
        try
        {
            return map.Editor.ExecuteJson(session, json);
        }
        finally
        {
            session.Grid = grid;
        }
    }

    // A flat view says nothing about the depth. As for everything that is added, that is the ground, or the middle of what is looked at.
    private Vector3 PositionIn(MapView view, Vector2 point)
    {
        if (view.IsFlat)
        {
            var world = view.ToWorld(point);
            return Snapping.Snap(view.Kind == LevelView.Top ? new Vector3(world.X, 0, world.Z) : world, map.GridStep);
        }

        map.Scene.Update(map.Document);
        var made = _result?.Created.Select(info => info.Id).ToHashSet() ?? [];
        if (ScenePicker.At(map.Scene, view, point).Where(hit => !made.Contains(hit.Id) && !made.Contains(map.RootOf(hit.Id))).Cast<MapHit?>().FirstOrDefault() is { } hit)
        {
            // What is put on a table stands on it, whatever the grid says about its height.
            var on = Snapping.Snap(hit.Point, map.GridStep);
            return map.Scene.Find(hit.Id)?.DrawnBounds.Max.Y is { } top && MathF.Abs(top - hit.Point.Y) < 0.01f ? new Vector3(on.X, top, on.Z) : on;
        }

        var ray = view.RayAt(point);
        var distance = ray.Direction.Y == 0 ? float.NaN : -ray.Origin.Y / ray.Direction.Y;
        var ground = distance is > 0 and < Farthest ? ray.At(distance) : view.ToWorld(point);
        return Snapping.Snap(new Vector3(ground.X, 0, ground.Z), map.GridStep);
    }

    private void Forget()
    {
        (_session, _result, _tried, _answer) = (null, null, null, null);
    }
}
