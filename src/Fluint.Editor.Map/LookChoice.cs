//
// LookChoice.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Storage;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>Which look every view has, the menu with all of them, and the key for the next one.</summary>
/// <seealso cref="ViewCorner" />
/// <remarks>
///     What was chosen is in <see cref="MapViewInfo.Look" />, and so in the layout of the panels. Only what somebody has chosen is kept, so a view
///     that nobody touched follows <see cref="ViewLooks.DefaultOf" />.
/// </remarks>
/// <param name="map">The editor.</param>
/// <param name="looks">Asked for on every use, because looks come and go with their modules.</param>
/// <param name="change">Gives a view another look in the layout of the person, which keeps it. Null when there is no layout.</param>
/// <param name="texts">Null for English.</param>
public sealed class LookChoice(MapController map, Func<IReadOnlyList<ViewLookEntry>> looks, Action<string, MapViewInfo>? change = null, ILocalizationManager? texts = null)
{
    // By the look itself and not its name: the same look from a new version of its module has not failed yet. And weak, because
    // a look that is kept would keep its whole old module in memory.
    private readonly ConditionalWeakTable<IViewLook, string> _problems = [];

    private IReadOnlyList<ViewLookEntry>? _checked;

    /// <summary>All there are, in the order of the list.</summary>
    public IReadOnlyList<ViewLookEntry> All => looks();

    /// <summary>Once per frame: says in the state what does not work.</summary>
    public void Follow()
    {
        if (!ReferenceEquals(_checked, All))
        {
            _checked = All;
            map.State.LookProblems.Clear();
            foreach (var look in All)
            {
                if (_problems.TryGetValue(look.Look, out var problem))
                {
                    map.State.LookProblems[look.Name] = problem;
                }
            }
        }
    }

    /// <summary>A look could not be drawn. The view shows <see cref="ViewLooks.Plain" /> instead, and the person hears why.</summary>
    public void Report(ViewLookEntry look, Exception exception)
    {
        _problems.AddOrUpdate(look.Look, exception.Message);
        _checked = null;
        map.Say(texts.Text("look.failed", "The look {0} does not work, so the view shows the materials with lines. {1}", TitleOf(look), exception.Message), true);
    }

    /// <summary>The name of the look that a view really shows: what was chosen, or <see cref="ViewLooks.Plain" /> when that is not there or does not work.</summary>
    public string ShownIn(string view)
    {
        return Shown(view)?.Name ?? ViewLooks.Plain;
    }

    /// <summary>Whether a view shows a finished picture. See <see cref="IMapContext.IsFinished" />.</summary>
    public bool IsFinished(string view)
    {
        return Shown(view)?.About.IsFinished == true;
    }

    private ViewLookEntry? Shown(string view)
    {
        // Everything that is drawn over a view asks this, so it makes nothing for the garbage collector.
        var (name, all) = (map.State.LookOf(view), All);
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i].Name == name && !_problems.TryGetValue(all[i].Look, out _))
            {
                return all[i];
            }
        }

        return null;
    }

    private ViewLookEntry? After(string view)
    {
        var looks = All.Where(look => !_problems.TryGetValue(look.Look, out _)).ToList();
        return looks.Count == 0 ? null : looks[(looks.FindIndex(look => look.Name == ShownIn(view)) + 1) % looks.Count];
    }

    public void Choose(string view, string look)
    {
        map.State.ForgetLookOfLevel(view);
        if (map.State.Views.TryGetValue(view, out var before) && before.Look != look)
        {
            var now = before with { Look = look };
            change?.Invoke(view, now);
            map.State.Views[view] = now;
        }
    }

    /// <summary>The next one in the list, and after the last the first.</summary>
    public void Next(string view)
    {
        if (After(view) is { } next)
        {
            Choose(view, next.Name);
        }
    }

    public string TitleOf(ViewLookEntry look)
    {
        return texts.Text($"look.{look.Name}", look.About.Title);
    }

    /// <summary>Whether a view cannot show the look that somebody has chosen for it.</summary>
    internal bool IsWrong(string view)
    {
        return map.State.LookOf(view) != ShownIn(view) && map.State.Views.GetValueOrDefault(view)?.Look != null;
    }

    internal string TitleOf(string name)
    {
        return All.FirstOrDefault(look => look.Name == name) is { } entry ? TitleOf(entry) : texts.Text("look.plain", "Plain");
    }

    // ---------------------------------------------------------------------------------------------------------
    // In the views
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>All looks, and below them how the view is cut open, in the menu of the place that a view is in. The arrow in its corner opens it.</summary>
    internal void Show(IPanelUi ui, string view, bool open)
    {
        if (ui.PlaceMenu("look", texts.Text("look.title", "Look"), open, () => [.. Items(view), .. map.Section?.Items(view) ?? [], .. Qualities(view)]) is { } chosen
            && map.Section?.Choose(view, chosen) != true && !ChooseQuality(view, chosen))
        {
            Choose(view, chosen);
        }
    }

    /// <summary>How finely a view is drawn, and how bright. Only for looks that differ, which are the finished ones.</summary>
    internal IReadOnlyList<PanelMenuItem> Qualities(string view)
    {
        var info = map.State.Views.GetValueOrDefault(view);
        var chosen = info?.Quality ?? PictureQuality.Automatic;
        return !IsFinished(view) ? [] :
        [
            Item(PictureQuality.Automatic, texts.Text("quality.automatic", "Quality: automatic"), texts.Text("quality.automatic.hint", "Balanced. When moving the camera is too slow on this computer it changes to quick, and stays so until Fluint is started again.")) with { StartsGroup = true },
            Item(PictureQuality.Quick, texts.Text("quality.quick", "Quality: quick"), texts.Text("quality.quick.hint", "No dark corners, sharp shadows, and nothing gets better while the camera stands still.")),
            Item(PictureQuality.Balanced, texts.Text("quality.balanced", "Quality: balanced"), texts.Text("quality.balanced.hint", "Everything, and the picture gets better for a moment when the camera stands still.")),
            Item(PictureQuality.Best, texts.Text("quality.best", "Quality: best"), texts.Text("quality.best.hint", "The same, but it gets better for a second.")),
            new PanelMenuItem("exposure.usual", texts.Text("exposure.usual", "Brightness: by itself"), StartsGroup: true)
            {
                IsChosen = info?.Exposure == null, Hint = texts.Text("exposure.usual.hint", "Under a sky as an eye that has got used to it. Without a sky as bright as the lights of the level make it.")
            },
            new PanelMenuItem("exposure.more", texts.Text("exposure.more", "Brighter")) { Hint = Now() },
            new PanelMenuItem("exposure.less", texts.Text("exposure.less", "Darker")) { Hint = Now() }
        ];

        string Now()
        {
            return texts.Text("exposure.now", "Now {0} steps. One step up is twice as bright.", (info?.Exposure ?? 0).ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture));
        }

        PanelMenuItem Item(PictureQuality quality, string label, string hint)
        {
            return new PanelMenuItem($"quality.{quality.ToString().ToLowerInvariant()}", label) { IsChosen = quality == chosen, Hint = hint };
        }
    }

    /// <summary>Does what a line of those says. False when it is none of them.</summary>
    internal bool ChooseQuality(string view, string item)
    {
        if (item is "exposure.usual" or "exposure.more" or "exposure.less")
        {
            if (map.State.Views.TryGetValue(view, out var now))
            {
                float? wanted = item == "exposure.usual" ? null : Math.Clamp((now.Exposure ?? 0) + (item == "exposure.more" ? 0.5f : -0.5f), -10, 10);
                Keep(view, now with { Exposure = wanted });
            }

            return true;
        }

        if (!item.StartsWith("quality.", StringComparison.Ordinal) || !Enum.TryParse<PictureQuality>(item["quality.".Length..], true, out var quality))
        {
            return false;
        }

        if (map.State.Views.TryGetValue(view, out var before) && before.Quality != quality)
        {
            Keep(view, before with { Quality = quality });
        }

        return true;
    }

    private void Keep(string view, MapViewInfo now)
    {
        change?.Invoke(view, now);
        map.State.Views[view] = now;
    }

    /// <summary>One line for every look, with a mark at the one that a view has.</summary>
    internal IReadOnlyList<PanelMenuItem> Items(string view)
    {
        var shown = ShownIn(view);
        return
        [
            .. All.Select(look => new PanelMenuItem(look.Name, TitleOf(look))
            {
                IsChosen = look.Name == shown,
                Hint = _problems.TryGetValue(look.Look, out var problem) ? problem : texts.Text($"look.{look.Name}.description", look.About.Description)
            })
        ];
    }
}
