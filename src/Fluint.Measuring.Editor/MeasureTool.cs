//
// MeasureTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Measuring.Editor;

/// <summary>
///     Puts dimensions into the level: a click on what is measured, one on what it is measured to, and one where the line goes. What the mouse is
///     over decides what is measured, so there is nothing to choose before.
/// </summary>
/// <remarks>It only finds out what is meant and draws it. <see cref="IDimensions" /> measures, and the operation <c>create_dimension</c> makes the dimension.</remarks>
public sealed class MeasureTool(IDimensions? dimensions = null, ILocalizationManager? texts = null) : IMapTool
{
    public const string ToolId = "measure";

    private readonly DimensionMarks _marks = new(dimensions);
    private Pointed? _first, _second, _hover;

    // The line of the dimension before, when the next one goes on at its end.
    private (Double3 On, Double3 Way)? _chain;
    private (object Request, DimensionReading Reading)? _next;
    private string? _problem;

    public string Id => ToolId;

    public string Title => texts.Text("tool.measure", "Measure");

    public PanelIcon Icon => MeasuringIcons.Measure;

    public Key Shortcut => Key.D;

    public int Order => 40;

    public string OtherWords => texts.Text("tool.measure.words", "ruler distance size dimension length");

    public IReadOnlyList<WheelSlice> WheelOf(IMapContext context)
    {
        return MeasuringSlices.OfTool(context, texts);
    }

    public string Hint(IMapContext context)
    {
        return _second != null ? texts.Text("hint.line", "Click where its line goes. Beside both points it measures only across or up   Esc: give up")
            : _first == null ? texts.Text("hint.first", "Click a corner, an edge, something round or a face")
            : _chain != null ? texts.Text("hint.chain", "Click the next point to go on, or something else to begin again   Esc: done")
            : _first.Alone != null ? texts.Text("hint.alone", "Click where its line goes, or what to measure to   Esc: give up")
            : texts.Text("hint.second", "Click what to measure to: a corner, an edge or a face   Esc: give up");
    }

    public bool GiveUp(IMapContext context)
    {
        var had = _first != null;
        Forget();
        return had;
    }

    public void Cancel(IMapContext context)
    {
        Forget();
    }

    private void Forget()
    {
        (_first, _second, _hover, _chain, _next, _problem) = (null, null, null, null, null, null);
    }

    public void Update(IMapContext context, InputFrame input)
    {
        if (input.KeyboardAvailable && input.IsKeyJustPressed(Key.Escape))
        {
            if (_first == null)
            {
                context.State.Tool = "select";
            }

            Forget();
            input.ConsumeAll();
            return;
        }

        if (IsGone(context.Document, _first) || IsGone(context.Document, _second))
        {
            Forget(); // Somebody has deleted it meanwhile.
        }

        (_hover, _next, _problem) = (null, null, null);
        if (!context.HasPointer || !input.MouseAvailable)
        {
            return;
        }

        // While the line follows the mouse, only places to measure to count, and faces are nearly everywhere.
        _hover = _second != null ? null : Pointed.Under(context, input.Pointer, _first?.Alone == null);
        if (_chain != null && _hover is { Kind: not PointedKind.Point } other && _first?.IsSame(other) == false)
        {
            // A chain goes from point to point. Anything else is the beginning of something new.
            if (input.IsMouseButtonJustPressed(MouseButton.Left))
            {
                (_first, _chain) = (null, null);
            }
            else
            {
                return;
            }
        }

        if (_first != null)
        {
            _next = Propose(context, input.Pointer);
        }

        if (!input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            return;
        }

        input.ConsumeMouse();
        if (_first == null)
        {
            _first = _hover;
            if (_first == null)
            {
                context.Say(texts.Text("nothing", "There is nothing to measure here."));
            }
        }
        else if (_second == null && _hover != null && !_first.IsSame(_hover))
        {
            if (_next == null)
            {
                context.Say(_problem ?? texts.Text("no", "This cannot be measured."), true);
            }
            else if (_chain != null && IsInLine(_next.Value.Reading))
            {
                (_second, _hover) = (_hover, null);
                Make(context);
            }
            else
            {
                (_second, _chain) = (_hover, null);
            }
        }
        else if (_next != null)
        {
            Make(context);
        }
        else if (_first.Alone == null)
        {
            context.Say(_problem ?? texts.Text("needs_two", "Click what to measure to: a corner, an edge or a face."));
        }
    }

    private static bool IsGone(LevelDocument document, Pointed? place)
    {
        return place is { Object.IsNone: false } && !document.Registry.TryGetEntity(place.Object, out _);
    }

    private void Make(IMapContext context)
    {
        var (request, reading) = _next!.Value;
        if (context.Ask(request) is not { Ok: true } result)
        {
            return; // The line at the bottom says why.
        }

        if (result.Created.Count > 0)
        {
            context.Session.Selection = LevelSelection.Of(result.Created[0].Id);
        }

        var last = _second;
        var isChain = _first!.Kind == PointedKind.Point && last?.Kind == PointedKind.Point && reading.Kind == DimensionKind.Distance;
        Forget();
        if (isChain)
        {
            (_first, _chain) = (last, (reading.LineFrom, (reading.LineTo - reading.LineFrom).Normalized()));
        }
    }

    private bool IsInLine(DimensionReading reading)
    {
        return _chain is var (on, way) && reading.Kind == DimensionKind.Distance && Double3.Cross((reading.LineTo - reading.LineFrom).Normalized(), way).Length < 1e-4 && Double3.Cross(reading.LineFrom - on, way).Length < 1e-3;
    }

    // ---------------------------------------------------------------------------------------------------------
    // What a click would make
    // ---------------------------------------------------------------------------------------------------------

    private (object Request, DimensionReading Reading)? Propose(IMapContext context, Vector2 pointer)
    {
        var second = _second ?? (_hover != null && !_first!.IsSame(_hover) ? _hover : null);
        var from = second == null ? _first!.Alone : _first!.Place;
        if (dimensions == null || from == null)
        {
            return null;
        }

        var document = context.Document;
        if (_chain is var (on, along) && second != null)
        {
            foreach (var way in (DimensionWay[])[DimensionWay.Straight, DimensionWay.X, DimensionWay.Y, DimensionWay.Z])
            {
                if (Try(way) is { } straight && Double3.Cross((straight.LineTo - straight.LineFrom).Normalized(), along).Length < 1e-4)
                {
                    var aside = on - straight.Middle;
                    return Of(way, (aside - along * Double3.Dot(aside, along)).ToVector3());
                }
            }
        }

        var ways = Placing.WaysAt(context.View, pointer, _first, second);
        // From above both ends can be at different heights. When that changes nothing, the simple way is meant.
        var (best, reading) = (DimensionWay.Straight, (DimensionReading?)null);
        foreach (var way in ways)
        {
            var found = Try(way);
            if (found != null && (reading == null || (best == DimensionWay.Straight && !IsSame(found, reading))))
            {
                (best, reading) = (way, found);
            }

            if (reading != null && best != DimensionWay.Straight)
            {
                break;
            }
        }

        return reading == null ? null : Of(best, Placing.AsideAt(context.View, pointer, reading, context.GridStep, _marks.Shown(context).Select(mark => mark.Reading)));

        DimensionReading? Try(DimensionWay way)
        {
            try
            {
                return dimensions.Read(document, dimensions.Make(document, id => Pointed.Find(document, id), from, second?.Place, way, null));
            }
            catch (LevelEditException exception)
            {
                _problem ??= exception.Message;
                return null;
            }
        }

        (object, DimensionReading)? Of(DimensionWay way, Vector3? aside)
        {
            var dimension = dimensions.Make(document, id => Pointed.Find(document, id), from, second?.Place, way, aside);
            return (new { op = "create_dimension", from, to = second?.Place, way, aside }, dimensions.Read(document, dimension));
        }
    }

    private static bool IsSame(DimensionReading one, DimensionReading other)
    {
        return one.Kind == other.Kind && one.Value is { } a && other.Value is { } b && System.Math.Abs(a - b) < 1e-5;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (_hover != null && _second == null)
        {
            _hover.Draw(context, painter, ThemeColor.Pending);
        }

        _first?.Draw(context, painter, ThemeColor.Accent);
        _second?.Draw(context, painter, ThemeColor.Accent);
        if (_next is var (_, reading))
        {
            DimensionShape.Of(painter.View, reading, text => DimensionShape.WidthOf(painter, text))?.Draw(painter, true);
        }
        else if (_first is { Kind: PointedKind.Point } && painter.View.Id == context.View.Id && context.HasPointer && painter.Pointer is { } pointer && painter.View.TryToScreen(_first.At, out var at))
        {
            Lines.Dashed(painter, at, pointer, ThemeColor.Accent, 1.2f, 4, 3);
        }
    }
}
