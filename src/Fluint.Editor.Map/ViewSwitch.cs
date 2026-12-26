//
// ViewSwitch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>One of the directions or looks that a view can have, or the way back to the one before.</summary>
/// <param name="Name">Never translated: <c>top</c>, <c>sketch</c>, or <see cref="ViewSwitch.Before" />.</param>
/// <param name="Title">For people.</param>
/// <param name="Letter">The key that chooses it, on the wheel and in the corner of a view.</param>
/// <param name="IsSet">Whether the view has it now. Null for the way back.</param>
/// <param name="Run">Chooses it.</param>
public sealed record ViewChoice(string Name, string Title, Key Letter, bool? IsSet, Action Run);

/// <summary>Gives a view another direction or another look quickly: on the wheel, in the corner of the view and with its axes. And back to the one before.</summary>
/// <remarks>
///     The direction and the look are part of the layout of the person, so this changes nothing but that. It only remembers what every view had before, whoever
///     changed it.
/// </remarks>
/// <param name="map">The editor.</param>
/// <param name="change">Gives a view something else in the layout of the person, which keeps it. Null when there is no layout.</param>
/// <param name="texts">Null for English.</param>
public sealed class ViewSwitch(MapController map, Action<string, MapViewInfo>? change = null, ILocalizationManager? texts = null)
{
    /// <summary>The slices on the wheel, and what they lead back with.</summary>
    public const string DirectionId = "view", LookId = "look", Before = "before";

    // The way back has the key of the slice itself, so the same key twice goes there and back.
    private const Key DirectionKey = Key.V, LookKey = Key.L;

    private readonly Dictionary<string, Past> _past = [];

    private readonly record struct Past(LevelView Direction, LevelView? DirectionBefore, string Look, string? LookBefore);

    /// <summary>The arrangement with the four views again. Null when there is no layout.</summary>
    public Action? Reset
    {
        get;
        set;
    }

    /// <summary>Whether one view fills the space of all.</summary>
    public Func<bool>? IsAlone
    {
        get;
        set;
    }

    /// <summary>The binding name of a look, which its slice and its line in the menu share.</summary>
    public static string ActionOf(string look)
    {
        return $"map.look.{look}";
    }

    /// <summary>The binding name of the four views, which their slice and their line in the menu share.</summary>
    public const string ResetAction = "map.four_views";

    /// <summary>Once per frame: notices what a view has now, whoever has changed it.</summary>
    public void Follow()
    {
        foreach (var (view, info) in map.State.Views)
        {
            var look = map.State.LookOf(view);
            if (!_past.TryGetValue(view, out var past))
            {
                _past[view] = new Past(info.Direction, null, look, null);
            }
            else if (past.Direction != info.Direction)
            {
                // Another direction can bring its own usual look. Nobody has chosen that.
                _past[view] = past with { Direction = info.Direction, DirectionBefore = past.Direction, Look = look };
            }
            else if (past.Look != look)
            {
                _past[view] = past with { Look = look, LookBefore = past.Look };
            }
        }
    }

    /// <summary>Lets a view look from somewhere else. The place that it shows stays the same.</summary>
    public void Choose(string view, LevelView direction)
    {
        if (map.State.Views.TryGetValue(view, out var before) && before.Direction != direction)
        {
            Follow();
            var now = before with { Direction = direction };
            change?.Invoke(view, now);
            map.State.Views[view] = now;
        }
    }

    /// <summary>
    ///     Along an axis, from the side on which the viewer is; and when the view does that already, from the other side.
    /// </summary>
    public void Along(string view, LevelAxis axis)
    {
        if (map.ViewOf(view) is not { } seen)
        {
            return;
        }

        var now = map.State.DirectionOf(view);
        var along = LevelViews.All.Where(direction => direction != LevelView.Perspective && direction != now && Math.Abs(LevelViews.Axes(direction).Forward[(int)axis]) > 0.5f);
        Choose(view, along.MaxBy(direction => Vector3.Dot(LevelViews.Axes(direction).Forward, seen.Forward)));
    }

    /// <summary>All directions, with the way back in their middle.</summary>
    public IReadOnlyList<ViewChoice> Directions(string view)
    {
        var now = map.State.DirectionOf(view);
        List<ViewChoice> all =
        [
            Of(LevelView.Perspective, Key.D3), Of(LevelView.Top, Key.T), Of(LevelView.Front, Key.F), Of(LevelView.Left, Key.L), Of(LevelView.Right, Key.R), Of(LevelView.Back, Key.B),
            Of(LevelView.Bottom, Key.D)
        ];
        // Nobody has turned it yet: then the two that are used most lead to each other.
        var before = _past.GetValueOrDefault(view).DirectionBefore is { } last && last != now ? last : now == LevelView.Perspective ? LevelView.Top : LevelView.Perspective;
        return Middle(all, new ViewChoice(Before, texts.Text("wheel.view.before", "Back to {0}", texts.NameOf(before)), DirectionKey, null, () => Choose(view, before)));

        ViewChoice Of(LevelView direction, Key letter)
        {
            return new ViewChoice(LevelViews.NameOf(direction), texts.NameOf(direction), letter, direction == now, () => Choose(view, direction));
        }
    }

    /// <summary>All looks, with the way back in their middle.</summary>
    public IReadOnlyList<ViewChoice> Looks(string view)
    {
        if (map.Looks is not { All: { Count: > 0 } looks } choice)
        {
            return [];
        }

        var shown = choice.ShownIn(view);
        // Two modules can want the same letter. The first in the list has it, and the other gets one that is free.
        Key[] wanted = [.. looks.Select((look, index) => looks.Take(index).Any(other => other.About.Letter == look.About.Letter) || look.About.Letter == LookKey ? default : look.About.Letter)];
        var free = new Queue<Key>(WheelChoices.LettersOf(looks.Where((_, index) => wanted[index] == default).Select(choice.TitleOf), [LookKey, .. wanted.Where(letter => letter != default)]));
        List<ViewChoice> all =
        [
            .. looks.Select((look, index) => new ViewChoice(look.Name, choice.TitleOf(look), wanted[index] == default ? free.Dequeue() : wanted[index], look.Name == shown, () => choice.Choose(view, look.Name)))
        ];
        var usual = ViewLooks.DefaultOf(map.State.DirectionOf(view));
        var before = new[] { _past.GetValueOrDefault(view).LookBefore, usual, ViewLooks.Materials }.Select(name => looks.FirstOrDefault(look => look.Name == name)).FirstOrDefault(look => look != null && look.Name != shown);
        return before == null ? all : Middle(all, new ViewChoice(Before, texts.Text("wheel.view.before", "Back to {0}", choice.TitleOf(before)), LookKey, null, () => choice.Choose(view, before.Name)));
    }

    /// <summary>What is below the wheel in every context.</summary>
    /// <param name="view">The view.</param>
    /// <param name="problem">Why it cannot look from somewhere else now, or null.</param>
    internal IEnumerable<WheelSlice> Slices(string view, string? problem = null)
    {
        yield return new WheelSlice(DirectionId, texts.Text("wheel.view", "View"), DirectionKey, null)
        {
            IsAside = true, Place = WheelPlace.DownLeft, Problem = problem, OtherWords = texts.Text("wheel.view.words", "direction side camera")
        };
        if (problem == null)
        {
            foreach (var choice in Directions(view))
            {
                yield return Of(DirectionId, choice);
            }

            yield return new WheelSlice("view.fill", IsAlone?.Invoke() == true ? texts.Text("wheel.view.all", "All views") : texts.Text("wheel.view.fill", "Fill window"), Key.W, () => map.Fill?.Invoke())
            {
                Behind = DirectionId, Action = MapKeys.Maximise
            };
            if (Reset is { } reset)
            {
                yield return new WheelSlice("view.four", texts.Text("wheel.view.four", "Four views"), Key.D4, reset) { Behind = DirectionId, Action = ResetAction };
            }
        }

        yield return new WheelSlice(LookId, texts.Text("wheel.look", "Look"), LookKey, null)
        {
            IsAside = true, Place = WheelPlace.DownRight, OtherWords = texts.Text("wheel.look.words", "shading render style")
        };
        foreach (var choice in Looks(view))
        {
            yield return Of(LookId, choice) with { Action = choice.IsSet == null ? null : ActionOf(choice.Name) };
        }
    }

    private static WheelSlice Of(string behind, ViewChoice choice)
    {
        return new WheelSlice($"{behind}.{choice.Name}", choice.Title, choice.Letter, choice.Run) { Behind = behind, IsSet = choice.IsSet, IsUsual = choice.Name == Before };
    }

    private static List<ViewChoice> Middle(List<ViewChoice> all, ViewChoice one)
    {
        all.Insert(all.Count / 2, one);
        return all;
    }
}
