//
// FollowTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Editor.Map.Tools;

/// <summary>What goes along a line.</summary>
public enum AlongLine
{
    /// <summary>A round pipe. Only the line has to be drawn.</summary>
    Pipe,

    /// <summary>Any outline, which is drawn first.</summary>
    Outline
}

/// <summary>What the next one is like.</summary>
public sealed record FollowChoice
{
    [Value("Pipe: round, draw only the line. Outline: draw what goes along the line first, and then the line.")]
    public AlongLine What { get; set; }

    [Value("How far the pipe reaches from its line.", Min = 0.001, Max = 1000, Step = 0.005, Unit = "m")]
    public float Radius { get; set; } = 0.1f;

    [Value("How many sides the pipe has. 4 is a square duct.", Min = 3, Max = 128, Step = 0.1)]
    public int Sides { get; set; } = 16;

    [Value("The size of the outline: 2 is twice as large as it was drawn.", Min = 0.01, Max = 100, Step = 0.01)]
    public float Scale { get; set; } = 1;
}

/// <summary>Pulls something along a line with corners and bends: a pipe, or an outline or a face, for rails and cornices.</summary>
public sealed class FollowTool(ILocalizationManager? texts = null) : OutlineTool(texts)
{
    public const string ToolId = "follow";

    private const float ScaleStep = 0.1f, FineScaleStep = 0.01f;

    private static readonly DescribedValues Values = DescribedValues.Of(typeof(FollowChoice));

    private bool _isClosed;
    private ImmutableArray<Vector3> _path = [];
    private float _scale = 1;

    public override string Id => ToolId;

    public override string Title => Text("follow.tool", "Pipe");

    public override PanelIcon Icon => OutlineIcons.Follow;

    public override Key Shortcut => Key.U;

    public override int Order => 14;

    private protected override string HintAtRest(IMapContext context)
    {
        return ChoiceOf(context).What == AlongLine.Pipe
            ? Text("follow.hint", "Click where the pipe begins   Double click a face: pull that along a line   For any other outline, choose it in the details")
            : Text("follow.hint.outline", "Click the corners of the outline. After that comes the line it goes along   Double click a face: take that");
    }

    private protected override string HintBetween(IMapContext context)
    {
        return Text("follow.hint.begin", "Click where the line begins. The outline is put there, upright as it was drawn   {0}: give up", MapKeys.Of(context).NameOf(MapKeys.Cancel));
    }

    private protected override string HintAtNumber(IMapContext context)
    {
        return IsCounting ? Text("follow.hint.sides", "Scroll or digits: how many sides   4: a square duct")
            : Source == null ? Text("follow.hint.radius", "Scroll or digits: how thick it is   Shift: finer")
            : Text("follow.hint.scale", "Scroll or digits: how large the outline is   Shift: finer");
    }

    private protected override string CountHint(string key)
    {
        return Text("follow.hint.count", "{0}: how many sides", key);
    }

    private protected override bool DrawsWay(IMapContext context)
    {
        return Source != null || ChoiceOf(context).What == AlongLine.Pipe;
    }

    private protected override void Take(IMapContext context, LineDrawing drawing)
    {
        if (DrawsWay(context))
        {
            (_path, _isClosed) = (drawing.Points(false), drawing.IsClosed);
            BeginNumber(context, false); // What is too thick for a bend can still be made thinner.
            return;
        }

        var points = drawing.Points(false);
        if (ProblemWith(context, points, drawing.Plane) is { } problem)
        {
            context.Say(problem, true);
            return;
        }

        Drawing = null;
        Source = new OutlineSource([points], drawing.Plane);
    }

    private protected override void Take(IMapContext context, OutlineSource face)
    {
        // The line comes out of the middle of the face. It is drawn in the plane through there that is seen best.
        var (view, away, middle) = (context.View, face.Plane.Normal, face.Middle);
        if (view.IsFlat && Math.Abs(Vector3.Dot(away, view.Forward)) > 0.9f)
        {
            context.Say(Text("follow.faces_you", "The line would come straight towards you here. Do this in the 3D view, or in one that shows the face from its side."), true);
            context.State.Tool = SelectTool.ToolId;
            return;
        }

        var level = Math.Abs(away.Y) > 0.999f ? Vector3.UnitX : Vector3.Normalize(Vector3.Cross(Vector3.UnitY, away));
        var plane = SketchPlane.Through(middle, view.IsFlat ? -view.Forward
            : ((Vector3[])[level, Vector3.Normalize(Vector3.Cross(away, level))]).MaxBy(normal => Math.Abs(Vector3.Dot(normal, view.Forward))));
        Source = face;
        BeginLines(context, plane, plane.ToPlane(middle), new Vector2(float.MinValue, float.MinValue), face.Plane.Axis);
    }

    private protected override void UpdateBetween(IMapContext context, InputFrame input)
    {
        if (!context.HasPointer || !input.MouseAvailable || !input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            return;
        }

        input.ConsumeMouse();
        var plane = SketchPlane.Under(context, input.Pointer);
        if (plane.FirstPoint(context, input.Pointer, true) is { } first)
        {
            BeginLines(context, plane, first, input.Pointer);
        }
    }

    private protected override string? Request(IMapContext context, bool isPreview)
    {
        IReadOnlyList<Vector3> path = Drawing?.Points(true) ?? _path;
        if (path.Count < 2 || Vector3.Distance(path[0], path[1]) < 1e-3f)
        {
            return null;
        }

        var choice = ChoiceOf(context);
        var request = new Dictionary<string, object> { ["op"] = ToolId, ["path"] = path, ["closed"] = Drawing?.WouldClose ?? _isClosed };
        if (Source is { } source)
        {
            source.AddTo(request, isPreview);
            (request["stay"], request["scale"]) = (source.Face != null, _scale);
        }
        else
        {
            (request["radius"], request["sides"]) = (choice.Radius, choice.Sides);
        }

        AddMaterial(context, request);
        return LevelJson.Serialize(request);
    }

    private protected override IEnumerable<(Vector3 From, Vector3 To)> Marks()
    {
        return _path.Zip(_path.Skip(1)).Concat(_isClosed ? [(_path[^1], _path[0])] : []);
    }

    private protected override bool CanCount(IMapContext context)
    {
        return Source == null;
    }

    private protected override void Scroll(IMapContext context, int steps, bool isFine)
    {
        var choice = ChoiceOf(context);
        if (IsCounting)
        {
            Keep(context, "sides", Math.Clamp(choice.Sides + steps, 3, 128));
        }
        else if (Source != null)
        {
            var part = isFine ? FineScaleStep : ScaleStep;
            _scale = Math.Clamp(Snapping.Next(_scale, 0, part, steps), part, 100);
        }
        else
        {
            var radius = choice.Radius;
            for (var i = 0; i < Math.Abs(steps); i++)
            {
                radius = Math.Clamp(Snapping.Next(radius, 0, StepOf(radius, isFine, steps > 0), Math.Sign(steps)), 0.001f, 1000);
            }

            Keep(context, "radius", radius);
        }
    }

    // A cable and a tunnel need other steps. So one step is half of the first digit: 1 cm, 1.5, 2 ... 10 cm, 15, 20.
    private static float StepOf(float radius, bool isFine, bool isUp)
    {
        var digit = MathF.Pow(10, MathF.Floor(MathF.Log10(radius * (isUp ? 1.001f : 0.999f))));
        return Math.Max(digit * (isFine ? 0.1f : 0.5f), 0.001f);
    }

    private protected override void Type(IMapContext context, float number)
    {
        if (IsCounting)
        {
            Keep(context, "sides", (int)Math.Clamp(number, 3, 128));
        }
        else if (number > 0 && Source != null)
        {
            _scale = Math.Clamp(number, 0.01f, 100);
        }
        else if (number > 0)
        {
            Keep(context, "radius", Math.Clamp(number, 0.001f, 1000));
        }
    }

    private protected override string Label(IMapContext context)
    {
        var choice = ChoiceOf(context);
        return IsCounting ? Text("follow.sides", "{0} sides", choice.Sides)
            : Source != null ? $"× {_scale.ToString("0.###", CultureInfo.InvariantCulture)}"
            : Text("follow.radius", "radius {0}", Snapping.Metres(choice.Radius));
    }

    private protected override void Reset()
    {
        (_path, _isClosed, _scale) = ([], false, 1);
    }

    // Kept with the other choices for building, so that the next pipe is like the last one.
    private static FollowChoice ChoiceOf(IMapContext context)
    {
        var choice = new FollowChoice();
        foreach (var (name, json) in context.State.ShapeOptions.GetValueOrDefault(ToolId, PropertyMap.Empty))
        {
            if (Values.Find(name) != null)
            {
                using var value = JsonDocument.Parse(json);
                Values.Set(choice, name, value.RootElement);
            }
        }

        return choice;
    }

    private static void Keep(IMapContext context, string name, double number)
    {
        context.State.ShapeOptions[ToolId] = context.State.ShapeOptions.GetValueOrDefault(ToolId, PropertyMap.Empty).WithNumber(name, Math.Round(number, 4));
    }

    public override string? OtherWords => Text("follow.words", "tube duct rail cable sweep path");

    private protected override IEnumerable<WheelSlice> Slices(IMapContext context)
    {
        var choice = ChoiceOf(context);
        if (!IsAdjusting && Source == null)
        {
            yield return What(AlongLine.Pipe, "pipe", Text("follow.tool", "Pipe"), Key.P, WheelPlace.Up);
            yield return What(AlongLine.Outline, "outline", Text("wheel.outline", "Outline"), Key.O, WheelPlace.UpRight);
        }

        if (Source != null)
        {
            if (IsAdjusting)
            {
                yield return new WheelSlice("size", Text("wheel.size", "Size"), Key.S, null) { Place = WheelPlace.Right };
                foreach (var slice in Values(context, "size", "scale", _scale, ("× 0.5", Key.D5, 0.5f), ("× 0.75", Key.D7, 0.75f), ("× 1", Key.D1, 1f), ("× 1.5", Key.D0, 1.5f), ("× 2", Key.D2, 2f)))
                {
                    yield return slice;
                }
            }

            yield break;
        }

        if (!IsAdjusting && choice.What != AlongLine.Pipe)
        {
            yield break;
        }

        yield return new WheelSlice("size", Text("wheel.radius", "Radius"), Key.S, null) { Place = WheelPlace.Right };
        foreach (var slice in Values(context, "size", "radius", choice.Radius, ("2 cm", Key.D2, 0.02f), ("5 cm", Key.D5, 0.05f), ("10 cm", Key.D1, 0.1f), ("25 cm", Key.D3, 0.25f), ("50 cm", Key.D4, 0.5f), ("1 m", Key.D0, 1f)))
        {
            yield return slice;
        }

        yield return WheelWords.Count(Texts, Text("wheel.sides", "Sides"));
        foreach (var slice in WheelChoices.Of(WheelWords.CountId, [3, 4, 6, 8, 12, 16, 32], choice.Sides, sides => Set(context, "sides", LevelJson.Serialize(sides))))
        {
            yield return slice;
        }

        WheelSlice What(AlongLine what, string id, string title, Key letter, WheelPlace place)
        {
            return new WheelSlice(id, title, letter, () => Set(context, "what", $"\"{id}\"")) { Place = place, IsSet = choice.What == what };
        }
    }

    public override IReadOnlyList<ToolSetting> SettingsOf(IMapContext context)
    {
        var choice = ChoiceOf(context) with { Scale = _scale };
        var isPipe = Source == null && (IsAdjusting || choice.What == AlongLine.Pipe);
        return
        [
            .. Values.Values.Where(info => info.Name switch { "what" => !IsAdjusting && Source == null, "scale" => Source != null, _ => isPipe })
                .Select(info => new ToolSetting(info, Values.Get(choice, info.Name)))
        ];
    }

    private protected override string? SetValue(IMapContext context, string name, string json)
    {
        using var value = JsonDocument.Parse(json);
        if (Values.Check(name, value.RootElement) is { } problem)
        {
            return problem;
        }

        if (name == "scale")
        {
            _scale = value.RootElement.GetSingle();
        }
        else
        {
            context.State.ShapeOptions[ToolId] = context.State.ShapeOptions.GetValueOrDefault(ToolId, PropertyMap.Empty).With(name, json);
        }

        return null;
    }
}
