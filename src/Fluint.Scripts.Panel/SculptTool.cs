//
// SculptTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Panel;

/// <summary>What the hand does to a surface.</summary>
public enum Sculpting
{
    Raise,
    Lower,
    Smooth,
    Flatten,

    /// <summary>Takes away what was done by hand.</summary>
    Clear
}

/// <summary>How the tool is set up.</summary>
public sealed record SculptChoice
{
    [Value("Raise and Lower as long as the button is down. Smooth goes towards what is around. Flatten goes towards the height where the stroke began. Clear takes away what was done by hand.")]
    public Sculpting How { get; init; } = Sculpting.Raise;

    [Value("How wide it is. Scrolling changes it too.", Min = 0.1, Max = 1000, Step = 0.5, Unit = "m")]
    public float Size { get; init; } = 8;

    [Value("How fast it goes, in metres per second for Raise and Lower.", Min = 0.01, Max = 100, Step = 0.1)]
    public float Strength { get; init; } = 3;
}

/// <summary>Raises, lowers, smooths and flattens a surface by hand, for as long as the button is held.</summary>
/// <remarks>
///     It only knows where the hand is. The operations <c>shape_surface</c> and <c>clear_shaping</c> change the level, many small ones for a stroke, and
///     the stroke is one undo step.
/// </remarks>
public sealed class SculptTool(ILocalizationManager? texts = null) : IMapTool, IToolSettings
{
    public const string ToolId = "sculpt";

    private const string Operation = "shape_surface";

    // Every change packs whole tiles of cells, so there are not more of them than this in a second.
    private const double Pause = 1.0 / 30;

    private const int Corners = 48;

    private StableId _held;
    private double _waited;
    private MapHit? _hover;
    private Vector3 _start, _before;

    public string Id => ToolId;

    public string Title => texts.Text("sculpt", "Sculpt");

    public PanelIcon Icon => Icons.Sculpt;

    public Key Shortcut => Key.T;

    public int Order => 25;

    public string Hint(IMapContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var choice = ChoiceOf(context);
        if (!_held.IsNone)
        {
            return texts.Text("sculpt.held", "Let go to end   Esc: give up");
        }

        return _hover == null && !HasSurface(context.Document) ? texts.Text("sculpt.none", "This level has no surface. The operations set_grid, set_value and create_surface make one.")
            : choice.How is Sculpting.Raise or Sculpting.Lower ? texts.Text("sculpt.hint.turn", "Hold the button down on a surface   Shift: the other way   Scroll: size {0} m", Math.Round(choice.Size, 2))
            : texts.Text("sculpt.hint", "Hold the button down on a surface   Scroll: size {0} m", Math.Round(choice.Size, 2));
    }

    public string? OtherWords => texts.Text("sculpt.words", "terrain ground hill raise lower smooth");

    public IReadOnlyList<WheelSlice> WheelOf(IMapContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var choice = ChoiceOf(context);
        return
        [
            How(Sculpting.Raise, texts.Text("wheel.raise", "Raise"), Key.R, WheelPlace.Up), How(Sculpting.Lower, texts.Text("wheel.lower", "Lower"), Key.L, WheelPlace.UpRight),
            How(Sculpting.Smooth, texts.Text("wheel.smooth", "Smooth"), Key.S, WheelPlace.Right), How(Sculpting.Flatten, texts.Text("wheel.flatten", "Flatten"), Key.F, WheelPlace.DownRight),
            How(Sculpting.Clear, texts.Text("wheel.clear", "Clear"), Key.C, WheelPlace.Left),
            new WheelSlice("strength", texts.Text("wheel.strength", "Strength"), Key.T, null) { Place = WheelPlace.Down },
            .. Numbers("strength", "", choice.Strength, (0.5f, Key.D5), (1, Key.D1), (3, Key.D3), (6, Key.D6), (12, Key.D2)),
            new WheelSlice("size", texts.Text("wheel.size", "Width"), Key.W, null) { Place = WheelPlace.DownLeft },
            .. Numbers("size", " m", choice.Size, (1, Key.D1), (2, Key.D2), (4, Key.D4), (8, Key.D8), (16, Key.D6), (32, Key.D3))
        ];

        WheelSlice How(Sculpting how, string title, Key letter, WheelPlace place)
        {
            var name = how.ToString().ToLowerInvariant();
            return new WheelSlice($"sculpt.{name}", title, letter, () => Set(context, "how", $"\"{name}\"")) { Place = place, IsSet = choice.How == how };
        }

        IEnumerable<WheelSlice> Numbers(string name, string unit, float now, params (float Value, Key Letter)[] values)
        {
            return WheelChoices.Of(name, values.Select(one => (JsonSerializer.Serialize(one.Value), JsonSerializer.Serialize(one.Value) + unit, one.Letter, one.Value)), value => value == now,
                value => Set(context, name, JsonSerializer.Serialize(value)));
        }
    }

    public bool TakesScroll(IMapContext context)
    {
        return _hover != null || !_held.IsNone;
    }

    public bool GiveUp(IMapContext context)
    {
        var had = !_held.IsNone;
        Cancel(context);
        return had;
    }

    public void Cancel(IMapContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!_held.IsNone && context.Session.History.Transaction != null)
        {
            context.Editor.Rollback(context.Session);
        }

        (_held, _hover) = (StableId.None, null);
    }

    public void Update(IMapContext context, InputFrame input)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(input);
        if (input.KeyboardAvailable && input.IsKeyJustPressed(Key.Escape))
        {
            if (_held.IsNone)
            {
                context.State.Tool = "select";
            }

            Cancel(context);
            input.ConsumeAll();
            return;
        }

        var isDown = !_held.IsNone;
        _hover = context.HasPointer && (input.MouseAvailable || isDown) && SurfaceUnder(context, input.Pointer) is { Id.IsNone: false } hit && (!isDown || hit.Id == _held) ? hit : null;
        if (context.Scroll != 0)
        {
            var size = ChoiceOf(context).Size * MathF.Pow(1.1f, context.Scroll);
            Set(context, "size", JsonSerializer.Serialize(MathF.Round(Math.Clamp(size, 0.1f, 1000), 2)));
        }

        if (!isDown)
        {
            if (!context.HasPointer || !input.IsMouseButtonJustPressed(MouseButton.Left))
            {
                return;
            }

            input.ConsumeMouse();
            if (_hover is not { } first)
            {
                context.Say(texts.Text("sculpt.nothing", "There is no surface here."), true);
                return;
            }

            context.Editor.Begin(context.Session, ToolId);
            (_held, _start, _before, _waited) = (first.Id, first.Point, first.Point, Pause);
        }
        else
        {
            input.ConsumeMouse();
            _waited += input.Time;
        }

        if (!input.Raw.IsMouseButtonHeld(MouseButton.Left) && isDown)
        {
            _held = StableId.None;
            context.Editor.Commit(context.Session);
            return;
        }

        if (_hover is { } at && _waited >= Pause)
        {
            // After a slow picture it does not jump.
            var time = Math.Min(_waited, 0.1);
            (_waited, var from, _before) = (0, _before, at.Point);
            if (context.ExecuteJson(RequestOf(ChoiceOf(context), from, at.Point, (float)time, input.Raw.IsKeyHeld(Key.LeftShift) || input.Raw.IsKeyHeld(Key.RightShift))) == null)
            {
                Cancel(context); // The line at the bottom says why.
            }
        }
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(painter);
        if (_hover is not { } hover || !context.Document.Registry.TryGetEntity(hover.Id, out var entity) || context.Document.Values.SurfaceOf(entity) is not { } surface)
        {
            return;
        }

        // It lies on the ground, so that one sees what will change.
        var radius = ChoiceOf(context).Size / 2;
        Vector3? before = null;
        for (var i = 0; i <= Corners; i++)
        {
            var (sine, cosine) = MathF.SinCos(MathF.Tau * i / Corners);
            var now = surface.Under(hover.Point + new Vector3(cosine * radius, 0, sine * radius))?.Position;
            if (before is { } from && now is { } to)
            {
                painter.Line(from, to, _held.IsNone ? ThemeColor.Hovered : ThemeColor.Pending, 2);
            }

            before = now;
        }
    }

    private string RequestOf(SculptChoice choice, Vector3 from, Vector3 to, float time, bool isTurned)
    {
        var how = !isTurned ? choice.How : choice.How switch
        {
            Sculpting.Raise => Sculpting.Lower,
            Sculpting.Lower => Sculpting.Raise,
            var same => same
        };
        var line = (to - from).Length() > 1e-3f ? new[] { from, to } : [to];
        var surface = _held.ToString();
        return how switch
        {
            Sculpting.Clear => LevelJson.Serialize(new { op = "clear_shaping", surface, points = line, size = choice.Size }),
            Sculpting.Flatten => LevelJson.Serialize(new { op = Operation, surface, how, points = line, height = _start.Y, size = choice.Size, strength = ShareOf(choice.Strength, time) }),
            Sculpting.Smooth => LevelJson.Serialize(new { op = Operation, surface, how, points = line, size = choice.Size, strength = ShareOf(choice.Strength, time) }),
            _ => LevelJson.Serialize(new { op = Operation, surface, how, points = line, size = choice.Size, strength = choice.Strength * time })
        };
    }

    // The same after a second, however many pictures there were in it.
    private static float ShareOf(float strength, float time)
    {
        return 1 - MathF.Exp(-strength * time);
    }

    private static MapHit SurfaceUnder(IMapContext context, Vector2 pointer)
    {
        var document = context.Document;
        return context.PickSurface(pointer, id => document.Registry.TryGetEntity(id, out var entity) && document.Registry.Has<HeightSurface>(entity));
    }

    private static bool HasSurface(LevelDocument document)
    {
        foreach (var _ in document.Registry.View<HeightSurface>())
        {
            return true;
        }

        return false;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Settings
    // ---------------------------------------------------------------------------------------------------------

    private static SculptChoice ChoiceOf(IMapContext context)
    {
        var (values, choice) = (DescribedValues.Of(typeof(SculptChoice)), new SculptChoice());
        foreach (var (name, json) in context.State.ShapeOptions.GetValueOrDefault(ToolId, PropertyMap.Empty))
        {
            if (values.Find(name) != null)
            {
                using var value = JsonDocument.Parse(json);
                values.Set(choice, name, value.RootElement);
            }
        }

        return choice;
    }

    public IReadOnlyList<ToolSetting> SettingsOf(IMapContext context)
    {
        var (values, choice) = (DescribedValues.Of(typeof(SculptChoice)), ChoiceOf(context));
        return [.. values.Values.Where(info => info.Name != "strength" || choice.How != Sculpting.Clear).Select(info => new ToolSetting(info, values.Get(choice, info.Name)))];
    }

    public string? Set(IMapContext context, string name, string json)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var value = JsonDocument.Parse(json);
        if (DescribedValues.Of(typeof(SculptChoice)).Check(name, value.RootElement) is { } problem)
        {
            return problem;
        }

        context.State.ShapeOptions[ToolId] = context.State.ShapeOptions.GetValueOrDefault(ToolId, PropertyMap.Empty).With(name, json);
        return null;
    }

    public string? ProblemOf(IMapContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Operations.Any(operation => operation.Name == Operation) ? null : texts.Text("sculpt.no_operation", "The module that changes surfaces is not loaded.");
    }
}
