//
// DimensionOverlay.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Fluint.Layer.UI;

namespace Fluint.Measuring.Editor;

/// <summary>
///     The dimensions of the level in the views for working, never in a finished picture. While things are selected and nothing else is done, a click
///     selects one, dragging pulls its line somewhere else, and the red dot of one that has lost something can be dragged to something new.
/// </summary>
public sealed class DimensionOverlay(IDimensions? dimensions = null) : IMapOverlay
{
    // A hand that shakes a little while it clicks does not mean to drag.
    private const float Shake = 4;

    private const float DotReach = 8;

    private readonly DimensionMarks _marks = new(dimensions);
    private Hand? _hand;

    private sealed record Hand(LevelDocument Document, DimensionMark Mark, bool? LostEnd, Vector2 Pressed)
    {
        public bool IsMoving
        {
            get;
            init;
        }

        /// <summary>What it would be when the button were let go now.</summary>
        public DimensionReading? Reading
        {
            get;
            init;
        }

        public object? Request
        {
            get;
            init;
        }

        public Pointed? Over
        {
            get;
            init;
        }
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        var marks = _marks.Shown(context);
        if (marks.Count == 0)
        {
            return;
        }

        var selected = context.Session.Selection.Objects;
        var hot = _hand == null && painter.Pointer is { } pointer && painter.View.Id == context.View.Id && !IsBusy(context) ? At(context, pointer)?.Id : null;
        foreach (var mark in marks)
        {
            var isHeld = _hand is { IsMoving: true } hand && hand.Mark.Id == mark.Id;
            var reading = isHeld ? _hand!.Reading ?? mark.Reading : mark.Reading;
            DimensionShape.Of(painter.View, reading, text => DimensionShape.WidthOf(painter, text))?.Draw(painter, isHeld || mark.Id == hot || selected.Contains(mark.Id));
        }

        if (_hand is { IsMoving: true, LostEnd: { } end } seeking && painter.View.Id == context.View.Id && painter.Pointer is { } mouse)
        {
            seeking.Over?.Draw(context, painter, ThemeColor.Accent);
            if (painter.View.TryToScreen((end ? seeking.Mark.Reading.To : seeking.Mark.Reading.From).ToVector3(), out var dot))
            {
                Lines.Dashed(painter, dot, mouse, ThemeColor.Accent, 1.2f, 4, 3);
            }
        }
    }

    private static bool IsBusy(IMapContext context)
    {
        return context.State.Tool != "select" || context.Session.Selection.Editing != null || context.IsFinished(context.View.Id);
    }

    private DimensionMark? At(IMapContext context, Vector2 point)
    {
        // The last one is drawn on top.
        var marks = _marks.Shown(context);
        for (var i = marks.Count - 1; i >= 0; i--)
        {
            if (LostEndAt(context, marks[i], point) != null || DimensionShape.Of(context.View, marks[i].Reading)?.IsAt(point) == true)
            {
                return marks[i];
            }
        }

        return null;
    }

    // False is its beginning, true its end.
    private static bool? LostEndAt(IMapContext context, DimensionMark mark, Vector2 point)
    {
        return mark.Reading.IsFromLost && IsNear(mark.Reading.From) ? false : mark.Reading is { IsToLost: true, Kind: not DimensionKind.Circle } && IsNear(mark.Reading.To) ? true : null;

        bool IsNear(Double3 place)
        {
            return context.View.TryToScreen(place.ToVector3(), out var at) && Vector2.Distance(at, point) <= DotReach;
        }
    }

    public bool TakesClick(IMapContext context, Vector2 point)
    {
        return _marks.Shown(context).Count > 0 && !IsBusy(context) && At(context, point) != null;
    }

    public void Click(IMapContext context, Vector2 point)
    {
        if (At(context, point) is not { } mark)
        {
            return;
        }

        context.Session.Selection = LevelSelection.Of(mark.Id);
        _hand = new Hand(context.Document, mark, LostEndAt(context, mark, point), point);
    }

    public void Drag(IMapContext context, Vector2 point)
    {
        if (_hand is not { } hand || dimensions == null)
        {
            return;
        }

        var document = context.Document;
        if (hand.Document != document || !document.Registry.TryGetEntity(hand.Mark.Id, out _))
        {
            _hand = null;
            return;
        }

        if (!hand.IsMoving && Vector2.Distance(point, hand.Pressed) < Shake)
        {
            return;
        }

        hand = hand with { IsMoving = true, Reading = null, Request = null, Over = null };
        var id = hand.Mark.Id.ToString();
        try
        {
            if (hand.LostEnd is { } isEnd)
            {
                hand = hand with { Over = Pointed.Under(context, point, true) };
                if (hand.Over is { Place: var place })
                {
                    var (from, to) = isEnd ? ((MeasuredPlace?)null, place) : (place, null);
                    hand = hand with
                    {
                        Request = new { op = "set_dimension", dimension = id, from, to },
                        Reading = dimensions.Read(document, dimensions.Change(document, name => Pointed.Find(document, name), hand.Mark.Dimension, from, to, null, null))
                    };
                }
            }
            else if (Placing.AsideAt(context.View, point, hand.Mark.Reading, context.GridStep, Others()) is { } aside)
            {
                hand = hand with
                {
                    Request = new { op = "set_dimension", dimension = id, aside },
                    Reading = dimensions.Read(document, dimensions.Change(document, name => Pointed.Find(document, name), hand.Mark.Dimension, null, null, null, aside))
                };
            }
        }
        catch (LevelEditException)
        {
            // Nothing that can be measured is there. Letting go changes nothing then.
            hand = hand with { Request = null, Reading = null };
        }

        _hand = hand;

        System.Collections.Generic.IEnumerable<DimensionReading> Others()
        {
            foreach (var mark in _marks.Shown(context))
            {
                if (mark.Id != hand.Mark.Id)
                {
                    yield return mark.Reading;
                }
            }
        }
    }

    public void Release(IMapContext context, Vector2 point)
    {
        var hand = _hand;
        _hand = null;
        if (hand is { IsMoving: true, Request: { } request } && hand.Document == context.Document)
        {
            context.Ask(request);
        }
    }
}
