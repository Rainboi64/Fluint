//
// GuideOverlay.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Measuring.Editor;

/// <summary>A guide that is there and can be seen.</summary>
/// <param name="Id">The guide.</param>
/// <param name="At">A point on it.</param>
/// <param name="Way">Along the line, or away from the plane, with length 1.</param>
/// <param name="IsPlane">A plane and not a line.</param>
internal readonly record struct GuideMark(StableId Id, Vector3 At, Vector3 Way, bool IsPlane)
{
    /// <summary>The line it is in a view, or null when it is none there.</summary>
    public Vector3? LineIn(MapView view)
    {
        if (!IsPlane)
        {
            return Way;
        }

        if (!view.IsFlat || Math.Abs(Vector3.Dot(Way, view.Forward)) > 1e-4f)
        {
            return null;
        }

        return Vector3.Normalize(Vector3.Cross(Way, view.Forward));
    }
}

/// <summary>The guides of a level, collected again only when it has changed.</summary>
internal sealed class GuideMarks
{
    private (LevelDocument? Document, long Revision) _of;
    private List<GuideMark> _all = [];

    /// <summary>Those that are not hidden. Nothing while guides are not shown.</summary>
    public IReadOnlyList<GuideMark> Shown(IMapContext context)
    {
        if (!context.State.ShowsGuides)
        {
            return [];
        }

        var document = context.Document;
        if (_of != (document, document.Revision))
        {
            _of = (document, document.Revision);
            _all = [];
            foreach (var row in document.Registry.View<Guide>())
            {
                if (!document.IsHidden(row.Entity))
                {
                    var pose = document.PoseOf(row.Entity);
                    _all.Add(new GuideMark(document.IdOf(row.Entity), pose.Position, pose.DirectionToWorld(new Double3(0, 1, 0)).ToVector3(), row.Item1.IsPlane));
                }
            }
        }

        return _all;
    }
}

/// <summary>Lets the mouse catch guides in every tool.</summary>
public sealed class GuideCatch(ILocalizationManager? texts = null) : ICatchSource
{
    private readonly GuideMarks _marks = new();

    public void Collect(IMapContext context, ICatchCollector into)
    {
        var marks = _marks.Shown(context);
        if (marks.Count == 0)
        {
            return;
        }

        var word = texts.Text("word.guide", "on guide");
        foreach (var mark in marks)
        {
            if (mark.IsPlane)
            {
                into.Plane(mark.At, mark.Way, mark.Id, word);
            }
            else
            {
                into.Line(mark.At, mark.At + mark.Way, true, mark.Id, word);
            }
        }
    }
}

/// <summary>The guides in the views for working, never in a finished picture: thin dashed lines without end. A click selects one, and dragging moves it.</summary>
public sealed class GuideOverlay : IMapOverlay
{
    private const float Reach = 5, Shake = 4;

    // Half the side of the square that stands for a plane in 3D, in metres and at least in points.
    private const float PlaneSize = 1.5f, LeastPlaneSize = 60;

    private readonly GuideMarks _marks = new();
    private (StableId Id, Vector2 Pressed, Vector3 At)? _hand;

    public void Draw(IMapContext context, IMapPainter painter)
    {
        var marks = _marks.Shown(context);
        if (marks.Count == 0)
        {
            return;
        }

        var selected = context.Session.Selection.Objects;
        var hot = painter.Pointer is { } pointer && painter.View.Id == context.View.Id && !IsBusy(context) ? At(context, pointer)?.Id : null;
        foreach (var mark in marks)
        {
            Draw(painter, mark, selected.Contains(mark.Id) ? ThemeColor.Accent : mark.Id == hot ? ThemeColor.Text : (CanvasColor)ThemeColor.Muted with { Opacity = 0.75f });
        }
    }

    private static void Draw(IMapPainter painter, in GuideMark mark, CanvasColor color)
    {
        if (mark.LineIn(painter.View) is { } way)
        {
            if (Lines.InView(painter.View, mark.At, way) is var (from, to))
            {
                Lines.Dashed(painter, from, to, color, 1, 7, 5);
            }

            return;
        }

        var corners = Square(painter.View, mark);
        if (corners.Length == 0)
        {
            return;
        }

        painter.Area(corners, color with { Opacity = 0.07f });
        for (var i = 0; i < 4; i++)
        {
            Lines.Dashed(painter, corners[i], corners[(i + 1) % 4], color, 1, 7, 5);
        }
    }

    // Empty when a part of it is behind the viewer, or when a flat view looks straight at it and it would cover everything.
    private static Vector2[] Square(MapView view, in GuideMark mark)
    {
        if (view.IsFlat)
        {
            return [];
        }

        var half = Math.Max(PlaneSize, LeastPlaneSize * view.MetresPerPoint(mark.At));
        var across = Lines.Across(mark.Way);
        var one = across[0] * half;
        var two = Vector3.Normalize(Vector3.Cross(mark.Way, across[0])) * half;
        var corners = new Vector2[4];
        return view.TryToScreen(mark.At - one - two, out corners[0]) && view.TryToScreen(mark.At + one - two, out corners[1])
               && view.TryToScreen(mark.At + one + two, out corners[2]) && view.TryToScreen(mark.At - one + two, out corners[3]) ? corners : [];
    }

    private static bool IsBusy(IMapContext context)
    {
        return context.State.Tool != "select" || context.Session.Selection.Editing != null || context.IsFinished(context.View.Id);
    }

    private GuideMark? At(IMapContext context, Vector2 point)
    {
        foreach (var mark in _marks.Shown(context))
        {
            var isThere = mark.LineIn(context.View) is { } way ? Lines.InView(context.View, mark.At, way) is var (from, to) && Lines.DistanceTo(point, from, to) <= Reach
                : IsOnEdge(Square(context.View, mark), point);
            if (isThere)
            {
                // A guide goes through everything, so what has a line of its own there comes first.
                return context.Pick(point).Any(hit => hit.OnLine) ? null : mark;
            }
        }

        return null;
    }

    private static bool IsOnEdge(Vector2[] corners, Vector2 point)
    {
        for (var i = 0; i < corners.Length; i++)
        {
            if (Lines.DistanceTo(point, corners[i], corners[(i + 1) % corners.Length]) <= Reach)
            {
                return true;
            }
        }

        return false;
    }

    public bool TakesClick(IMapContext context, Vector2 point)
    {
        return _marks.Shown(context).Count > 0 && !IsBusy(context) && At(context, point) != null;
    }

    public void Click(IMapContext context, Vector2 point)
    {
        if (At(context, point) is { } mark)
        {
            context.Session.Selection = LevelSelection.Of(mark.Id);
            _hand = (mark.Id, point, Under(context.View, point, mark));
        }
    }

    // The place of the guide that is under the mouse.
    private static Vector3 Under(MapView view, Vector2 point, in GuideMark mark)
    {
        if (view.IsFlat)
        {
            var place = view.ToWorld(point);
            return place + view.Forward * Vector3.Dot(mark.At - place, view.Forward);
        }

        if (mark.IsPlane)
        {
            return Lines.OnPlane(view, point, mark.At, mark.Way) ?? mark.At;
        }

        // Where the line comes nearest to what is under the mouse.
        var ray = view.RayAt(point);
        var (between, lean) = (mark.At - ray.Origin, Vector3.Dot(mark.Way, ray.Direction));
        var under = 1 - lean * lean;
        return under < 1e-6f ? mark.At : mark.At + mark.Way * ((lean * Vector3.Dot(between, ray.Direction) - Vector3.Dot(between, mark.Way)) / under);
    }

    public void Drag(IMapContext context, Vector2 point)
    {
        if (_hand is not var (id, pressed, at) || Vector2.Distance(point, pressed) < Shake)
        {
            return;
        }

        _hand = null;
        if (context.Session.Selection.Objects is [var only] && only == id)
        {
            context.BeginDrag(pressed, at);
        }
    }

    public void Release(IMapContext context, Vector2 point)
    {
        _hand = null;
    }
}
