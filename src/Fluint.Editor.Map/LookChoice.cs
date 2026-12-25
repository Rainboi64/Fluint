//
// LookChoice.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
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

/// <summary>Which look every view has: the two words in its corner, the menu behind them, and the key for the next one.</summary>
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
    private const float Left = 4, Top = 4, Height = 21, Gap = 6;

    // How close to the words the mouse has to be before a finished picture shows them, in points.
    private const float Near = 60;

    // By the look itself and not its name: the same look from a new version of its module has not failed yet. And weak, because
    // a look that is kept would keep its whole old module in memory.
    private readonly ConditionalWeakTable<IViewLook, string> _problems = [];

    // How far the words of every view reached to the right last time.
    private readonly Dictionary<string, float> _words = [];
    private IReadOnlyList<ViewLookEntry>? _checked;

    /// <summary>Whether nobody works in any view, whatever its look: all are only there to be looked at.</summary>
    public bool OnlyShowsAll
    {
        get;
        init;
    }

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
        return OnlyShowsAll || Shown(view)?.About.IsFinished == true;
    }

    /// <summary>Whether marks stand out in a view. See <see cref="IMapContext.HasClearMarks" />.</summary>
    public bool HasClearMarks(string view)
    {
        return Shown(view)?.About.HasClearMarks == true;
    }

    /// <summary>For somebody who tries to work in a finished picture: that this cannot be, and how to come to a view where it can.</summary>
    internal string OnlyShows(string view)
    {
        var (title, key) = (TitleOf(ShownIn(view)), map.Keys.NameOf(MapKeys.NextLook));
        return key.Length > 0 && After(view) is { About.IsFinished: false } next ? texts.Text("look.only_shows", "{0} only shows. {1} goes to {2}.", title, key, TitleOf(next))
            : texts.Text("look.only_shows.choose", "{0} only shows. Choose another look in the corner of the view.", title);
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

    private string TitleOf(string name)
    {
        return All.FirstOrDefault(look => look.Name == name) is { } entry ? TitleOf(entry) : texts.Text("look.plain", "Plain");
    }

    // ---------------------------------------------------------------------------------------------------------
    // In the views
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    ///     The name of the view and of its look, in the corner. That of the view that the keys work in is brighter. In a finished picture only
    ///     while the mouse is near, because the menu is there.
    /// </summary>
    internal void Draw(ICanvas canvas, string view, string title, bool isActive)
    {
        var look = TitleOf(ShownIn(view));
        var (first, second) = (canvas.WidthOf(title), canvas.WidthOf(look));
        var end = _words[view] = Left + 7 + first + Gap + second + 7;
        var isHot = map.PointedView == view && IsAt(view, map.Pointer);
        if (IsFinished(view) && !(map.PointedView == view && map.Pointer.X < end + Near && map.Pointer.Y < Top + Height + Near))
        {
            return;
        }

        // The plate makes the words readable over a bright wall as well.
        canvas.Fill(new Vector2(Left, Top), new Vector2(end, Top + Height), isHot ? ThemeColor.Hover : ThemeColor.Backdrop, isHot ? 0.95f : 0.6f, 1);
        var isWrong = map.State.LookOf(view) != ShownIn(view) && map.State.Views.GetValueOrDefault(view)?.Look != null;
        canvas.Text(new Vector2(Left + 7, Top + 3), title, isActive || isHot ? ThemeColor.Text : ThemeColor.Muted);
        canvas.Text(new Vector2(Left + 7 + first + Gap, Top + 3), look, isWrong ? ThemeColor.Problem : isHot ? ThemeColor.Text : ThemeColor.Muted);
    }

    /// <summary>Whether a point of a view is on the words in its corner.</summary>
    internal bool IsAt(string view, Vector2 point)
    {
        return point.X >= Left && point.Y >= Top && point.Y < Top + Height && point.X < WidthIn(view);
    }

    /// <summary>How much of the top of a view the words take.</summary>
    internal float WidthIn(string view)
    {
        return _words.GetValueOrDefault(view);
    }

    /// <summary>All looks, and below them how the view is cut open, in the menu of the place that a view is in. The words in its corner open it.</summary>
    internal void Show(IPanelUi ui, string view, bool open)
    {
        if (ui.PlaceMenu("look", texts.Text("look.title", "Look"), open, () => map.Section is { } section ? [.. Items(view), .. section.Items(view)] : Items(view)) is { } chosen
            && map.Section?.Choose(view, chosen) != true)
        {
            Choose(view, chosen);
        }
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
