//
// SpinTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Editor.Map.Tools;

/// <summary>How the next one turns.</summary>
public sealed record SpinChoice
{
    [Value("How far it turns. 360 is all the way around.", Min = -360, Max = 360, Step = 1, Unit = "°")]
    public float Angle { get; set; } = 360;

    [Value("In how many steps. Nothing: one for every 15 degrees.", Min = 1, Max = 128, Step = 0.1)]
    public int? Steps { get; set; }
}

/// <summary>Turns an outline around an axis: a vase, a wheel, a dome, a bend. The axis is one of its lines, or is drawn with two clicks.</summary>
public sealed class SpinTool(ILocalizationManager? texts = null) : OutlineTool(texts)
{
    public const string ToolId = "spin";

    private const float WideStep = 15, FineStep = 1;

    // How near to a line of the outline the mouse has to be to mean that line, in points.
    private const float Reach = 10;

    private static readonly DescribedValues Values = DescribedValues.Of(typeof(SpinChoice));

    private (Vector3 From, Vector3 To)? _axis, _hover;
    private SpinChoice _choice = new();
    private Vector3? _dot;

    // The axis that is being drawn.
    private Sketch? _line;

    public override string Id => ToolId;

    public override string Title => Text("spin.tool", "Spin");

    public override PanelIcon Icon => OutlineIcons.Spin;

    public override Key Shortcut => Key.K;

    public override int Order => 12;

    // What the operation does when nobody says it.
    private int Steps => _choice.Steps ?? Math.Max((int)MathF.Ceiling(Math.Abs(_choice.Angle) / WideStep - 1e-3f), 1);

    private protected override string HintAtRest(IMapContext context)
    {
        return Text("spin.hint", "Click the corners of an outline that will turn around an axis   Double click a face: turn that");
    }

    private protected override string HintBetween(IMapContext context)
    {
        var cancel = MapKeys.Of(context).NameOf(MapKeys.Cancel);
        return _line == null ? Text("spin.hint.axis", "The axis: click a line of the outline, or two points beside it   {0}: give up", cancel)
            : Text("spin.hint.axis.end", "Click where the axis goes to   {0}: give up", cancel);
    }

    private protected override string HintAtNumber(IMapContext context)
    {
        return IsCounting ? Text("spin.hint.steps", "Scroll or digits: how many steps around")
            : Text("spin.hint.angle", "Scroll or digits: how far it turns, - for the other way   Shift: finer");
    }

    private protected override string CountHint(string key)
    {
        return Text("spin.hint.count", "{0}: how many steps", key);
    }

    private protected override bool DrawsWay(IMapContext context)
    {
        return false;
    }

    private protected override void Take(IMapContext context, LineDrawing drawing)
    {
        var points = drawing.Points(false);
        if (ProblemWith(context, points, drawing.Plane) is { } problem)
        {
            context.Say(problem, true);
            return;
        }

        Drawing = null;
        Source = new OutlineSource([points], drawing.Plane with { Corners = [.. drawing.Plane.Corners, .. points.Select(drawing.Plane.ToPlane)] });
    }

    private protected override void Take(IMapContext context, OutlineSource face)
    {
        Source = face;
        context.Session.Selection = LevelSelection.Empty;
    }

    private protected override void UpdateBetween(IMapContext context, InputFrame input)
    {
        (_hover, _dot) = (null, null);
        if (!context.HasPointer || !input.MouseAvailable || Source is not { } source)
        {
            return;
        }

        var view = context.View;
        if (_line == null)
        {
            _hover = source.Lines().Select(line => (Line: line, Away: Away(view, input.Pointer, line))).Where(line => line.Away <= Reach)
                .OrderBy(line => line.Away).Select(line => ((Vector3, Vector3)?)line.Line).FirstOrDefault();
            _dot = _hover == null && source.Plane.FirstPoint(context, input.Pointer, true) is { } first ? source.Plane.ToWorld(first) : null;
        }
        else
        {
            context.Caught = _line.Follow(view, input.Pointer, context.GridStep, input.Raw.IsCommandHeld(), null, _line.Plane.Catch(context, input.Pointer, _line.Last));
            _dot = source.Plane.ToWorld(_line.Aim);
            _hover = Vector2.Distance(_line.Start, _line.Aim) > 1e-3f ? (source.Plane.ToWorld(_line.Start), _dot.Value) : null;
        }

        _axis = _hover;
        Try(context, _hover == null ? null : Request(context, true));
        if (!input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            return;
        }

        input.ConsumeMouse();
        if (_axis != null)
        {
            BeginNumber(context, true); // When it does not fit, another axis can be chosen.
        }
        else if (_line == null && _dot is { } start)
        {
            _line = new Sketch(source.Plane, source.Plane.ToPlane(start), view.Id);
        }
    }

    private protected override void DrawBetween(IMapContext context, IMapPainter painter)
    {
        var color = Preview?.Problem == null ? ThemeColor.Accent : ThemeColor.Problem;
        if (_hover is var (from, to))
        {
            // It goes on at both ends, so that it looks like an axis and not like a side.
            var further = Vector3.Normalize(to - from) * (28 * painter.View.MetresPerPoint(from));
            painter.Line(from - further, to + further, color, 2.5f);
        }

        if (_line != null)
        {
            LineDrawing.Dot(painter, _line.Plane.ToWorld(_line.Start), 2.5f, ThemeColor.Pending);
        }

        if (_dot is { } dot)
        {
            LineDrawing.Dot(painter, dot, 2.5f, color);
        }
    }

    private protected override string? Request(IMapContext context, bool isPreview)
    {
        if (Source is not { } source || _axis is not var (from, to))
        {
            return null;
        }

        var request = new Dictionary<string, object> { ["op"] = ToolId, ["from"] = from, ["to"] = to, ["angle"] = _choice.Angle };
        if (_choice.Steps is { } steps)
        {
            request["steps"] = steps;
        }

        source.AddTo(request, isPreview);
        AddMaterial(context, request);
        return LevelJson.Serialize(request);
    }

    private protected override bool CanCount(IMapContext context)
    {
        return true;
    }

    private protected override void Scroll(IMapContext context, int steps, bool isFine)
    {
        if (IsCounting)
        {
            SetSteps(Steps + steps);
            return;
        }

        var step = isFine ? FineStep : WideStep;
        var angle = Math.Clamp(Snapping.Next(_choice.Angle, 0, step, steps), -360, 360);
        SetAngle(Math.Abs(angle) < 0.1f ? MathF.Sign(steps) * step : angle); // Past nothing it goes on to the other side.
    }

    private protected override void Type(IMapContext context, float number)
    {
        if (IsCounting)
        {
            SetSteps((int)Math.Clamp(number, 0, 1000));
        }
        else if (Math.Abs(number) >= 0.1f) // "-" and "0." are on the way to a number.
        {
            SetAngle(Math.Clamp(number, -360, 360));
        }
    }

    private void SetAngle(float angle)
    {
        _choice = _choice with { Angle = angle };
        _choice = _choice with { Steps = _choice.Steps is { } steps ? Math.Max(steps, Least) : null };
    }

    private void SetSteps(int steps)
    {
        _choice = _choice with { Steps = Math.Clamp(steps, Least, 128) };
    }

    // One step cannot turn by more than a third of the way around.
    private int Least => Math.Max((int)MathF.Ceiling(Math.Abs(_choice.Angle) / 120 - 1e-3f), 1);

    private protected override string Label(IMapContext context)
    {
        var angle = Math.Abs(_choice.Angle) >= 360 ? Text("spin.whole", "360°, all the way around") : $"{_choice.Angle.ToString("0.##", CultureInfo.InvariantCulture)}°";
        return !IsCounting ? angle : Steps == 1 ? Text("spin.one_step", "1 step") : Text("spin.steps", "{0} steps", Steps);
    }

    private protected override void Reset()
    {
        (_axis, _hover, _dot, _line, _choice) = (null, null, null, null, new SpinChoice());
    }

    public override string? OtherWords => Text("spin.words", "lathe revolve vase dome");

    // Every new one begins with the whole way around, so before that there is nothing to choose.
    private protected override IEnumerable<WheelSlice> Slices(IMapContext context)
    {
        if (!IsAdjusting)
        {
            yield break;
        }

        const string angle = "angle";
        yield return new WheelSlice(angle, Text("wheel.angle", "How far"), Key.F, null) { Place = WheelPlace.Up };
        foreach (var slice in Values(context, angle, angle, _choice.Angle, ("45°", Key.D4, 45f), ("90°", Key.D9, 90f), ("180°", Key.D1, 180f), ("270°", Key.D2, 270f), ("360°", Key.D3, 360f)))
        {
            yield return slice;
        }

        yield return new WheelSlice("other_way", Text("wheel.other_way", "Other way"), Key.X, () => Set(context, angle, LevelJson.Serialize(-_choice.Angle))) { Place = WheelPlace.UpRight };
        yield return WheelWords.Count(Texts, Text("wheel.steps", "Steps"));
        foreach (var slice in WheelChoices.Of(WheelWords.CountId, [3, 4, 5, 6, 8, 12, 24, 48], Steps, steps => Set(context, "steps", LevelJson.Serialize(Math.Max(steps, Least)))))
        {
            yield return slice;
        }
    }

    public override IReadOnlyList<ToolSetting> SettingsOf(IMapContext context)
    {
        return [.. Values.Values.Select(info => new ToolSetting(info, Values.Get(_choice, info.Name)))];
    }

    private protected override string? SetValue(IMapContext context, string name, string json)
    {
        using var value = JsonDocument.Parse(json);
        var next = _choice with { };
        var problem = Values.Set(next, name, value.RootElement);
        _choice = problem == null ? next : _choice;
        return problem;
    }

    private static float Away(MapView view, Vector2 pointer, (Vector3 From, Vector3 To) line)
    {
        return view.ClipToFront(ref line.From, ref line.To) && view.TryToScreen(line.From, out var from) && view.TryToScreen(line.To, out var to)
            ? ScenePicker.Distance(pointer, from, to) : float.MaxValue;
    }
}
