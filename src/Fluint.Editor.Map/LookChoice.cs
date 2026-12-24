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

/// <summary>Which look every view has: the two words in its corner, the menu behind them, the key for the next one, and what is kept for the next start.</summary>
/// <remarks>
///     What was chosen is in <see cref="MapState.Looks" />, where commands write too. Only what somebody has chosen is kept, so a view
///     that nobody touched follows <see cref="ViewLooks.DefaultOf" />.
/// </remarks>
/// <param name="map">The editor.</param>
/// <param name="looks">Asked for on every use, because looks come and go with their modules.</param>
/// <param name="storage">Where the choices are kept, or null to forget them at the end.</param>
/// <param name="texts">Null for English.</param>
/// <param name="logger">Hears about choices that cannot be kept.</param>
public sealed class LookChoice(MapController map, Func<IReadOnlyList<ViewLookEntry>> looks, IApplicationStorage? storage = null, ILocalizationManager? texts = null, ILogger? logger = null)
{
    private const string Scope = "editor.map", Key = "looks";
    private const float Left = 4, Top = 4, Height = 21, Gap = 6;

    // By the look itself and not its name: the same look from a new version of its module has not failed yet. And weak, because
    // a look that is kept would keep its whole old module in memory.
    private readonly ConditionalWeakTable<IViewLook, string> _problems = [];

    // How far the words of every view reached to the right last time.
    private readonly Dictionary<LevelView, float> _words = [];
    private Dictionary<string, string> _kept = [];
    private IReadOnlyList<ViewLookEntry>? _checked;

    /// <summary>All there are, in the order of the list.</summary>
    public IReadOnlyList<ViewLookEntry> All => looks();

    /// <summary>Takes over what the person chose the last time. What is chosen already stays, for when this module was replaced in between.</summary>
    public void Load()
    {
        try
        {
            if (map.State.Looks.Count == 0 && storage?.State.TryGet<Dictionary<string, string>>(Scope, Key, out var stored) == true && stored != null)
            {
                foreach (var (view, look) in stored.Where(pair => !string.IsNullOrEmpty(pair.Value)))
                {
                    map.State.Looks[view] = look;
                }
            }
        }
        catch (Exception exception)
        {
            // Nothing that is stored may keep the editor from opening.
            logger?.Warning("[{0}] {1}", "Looks", $"The looks of the views cannot be read, so they are the usual ones. {exception.Message}");
        }

        _kept = new Dictionary<string, string>(map.State.Looks);
    }

    /// <summary>Once per frame: keeps what was chosen, by the person or by a command, and says in the state what does not work.</summary>
    public void Follow()
    {
        var chosen = map.State.Looks;
        if (chosen.Count != _kept.Count || chosen.Any(pair => _kept.GetValueOrDefault(pair.Key) != pair.Value))
        {
            _kept = new Dictionary<string, string>(chosen);
            try
            {
                storage?.State.Set(Scope, Key, _kept);
            }
            catch (Exception exception)
            {
                logger?.Warning("[{0}] {1}", "Looks", $"The looks of the views could not be saved. They stay as they are until Fluint is closed. {exception.Message}");
            }
        }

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

    /// <summary>A look could not be drawn. The view shows the materials instead, and the person hears why.</summary>
    public void Report(ViewLookEntry look, Exception exception)
    {
        _problems.AddOrUpdate(look.Look, exception.Message);
        _checked = null;
        map.Say(texts.Text("look.failed", "The look {0} does not work, so the view shows {1}. {2}", TitleOf(look), TitleOf(ViewLooks.Materials), exception.Message), true);
    }

    /// <summary>The name of the look that a view really shows: what was chosen, or the materials when that is not there or does not work.</summary>
    public string ShownIn(LevelView view)
    {
        var name = map.State.LookOf(view);
        return All.Any(look => look.Name == name && !_problems.TryGetValue(look.Look, out _)) ? name : ViewLooks.Materials;
    }

    public void Choose(LevelView view, string look)
    {
        map.State.Looks[MapView.NameOf(view)] = look;
    }

    /// <summary>The next one in the list, and after the last the first.</summary>
    public void Next(LevelView view)
    {
        var names = All.Where(look => !_problems.TryGetValue(look.Look, out _)).Select(look => look.Name).ToList();
        if (names.Count > 0)
        {
            Choose(view, names[(names.IndexOf(ShownIn(view)) + 1) % names.Count]);
        }
    }

    public string TitleOf(ViewLookEntry look)
    {
        return texts.Text($"look.{look.Name}", look.About.Title);
    }

    private string TitleOf(string name)
    {
        return All.FirstOrDefault(look => look.Name == name) is { } entry ? TitleOf(entry) : texts.Text("look.materials", "Materials");
    }

    // ---------------------------------------------------------------------------------------------------------
    // In the views
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The name of the view and of its look, in the corner.</summary>
    internal void Draw(ICanvas canvas, LevelView view, string title)
    {
        var look = TitleOf(ShownIn(view));
        var (first, second) = (canvas.WidthOf(title), canvas.WidthOf(look));
        var end = _words[view] = Left + 7 + first + Gap + second + 7;
        var isHot = map.HasPointer && map.View.Kind == view && IsAt(view, map.Pointer);
        // The plate makes the words readable over a bright wall as well.
        canvas.Fill(new Vector2(Left, Top), new Vector2(end, Top + Height), isHot ? ThemeColor.Hover : ThemeColor.Backdrop, isHot ? 0.95f : 0.6f, 1);
        var isWrong = map.State.LookOf(view) != ShownIn(view) && map.State.Looks.ContainsKey(MapView.NameOf(view));
        canvas.Text(new Vector2(Left + 7, Top + 3), title, ThemeColor.Text);
        canvas.Text(new Vector2(Left + 7 + first + Gap, Top + 3), look, isWrong ? ThemeColor.Problem : isHot ? ThemeColor.Text : ThemeColor.Muted);
    }

    /// <summary>Whether a point of a view is on the words in its corner.</summary>
    internal bool IsAt(LevelView view, Vector2 point)
    {
        return point.X >= Left && point.Y >= Top && point.Y < Top + Height && point.X < WidthIn(view);
    }

    /// <summary>How much of the top of a view the words take.</summary>
    internal float WidthIn(LevelView view)
    {
        return _words.GetValueOrDefault(view);
    }

    /// <summary>The menu with all looks, for the panel of a view.</summary>
    internal void Show(IPanelUi ui, LevelView view, bool open)
    {
        if (ui.Menu("look", open, () => Items(view)) is { } chosen)
        {
            Choose(view, chosen);
        }
    }

    /// <summary>One line for every look, with a mark at the one that a view has.</summary>
    internal IReadOnlyList<PanelMenuItem> Items(LevelView view)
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
