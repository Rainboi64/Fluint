//
// PanelSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fluint.Layer.Commands;
using Fluint.Layer.Finding;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Commander;

/// <summary>The panels of the editor. Choosing one opens it, or brings it to the front.</summary>
public sealed class PanelSource(IPanelHost? host = null, IPanelLayout? layout = null, ILocalizationManager? texts = null) : IFindSource
{
    public const string SourceId = "commander.panels";

    // Where most work begins. One whose module is not loaded is left out.
    private static readonly string[] First = ["map.objects", "map.details", "map.files", "script"];

    private (IReadOnlyList<Line> Panels, Func<FindRequest, IReadOnlyList<Found>> Look)? _seen;

    public string Id => SourceId;

    public string Title => texts.Text("panels", "Panels");

    public int Order => 12;

    /// <summary>What the box offers before anything is typed.</summary>
    public IReadOnlyList<Found> Suggestions => [.. All().Where(panel => First.Contains(panel.Id)).OrderBy(panel => Array.IndexOf(First, panel.Id)).Select(panel => new Found(panel.Id, panel.Title) { Icon = Icon, Keys = KeysOf(panel) })];

    private static PanelIcon Icon
    {
        get;
    } = new("panel", [[new(0.1f, 0.15f), new(0.9f, 0.15f), new(0.9f, 0.85f), new(0.1f, 0.85f), new(0.1f, 0.15f)], [new(0.38f, 0.15f), new(0.38f, 0.85f)]]);

    public Func<FindRequest, IReadOnlyList<Found>> Look()
    {
        var panels = All();
        if (_seen is { } seen && seen.Panels.SequenceEqual(panels))
        {
            return seen.Look;
        }

        IReadOnlyList<Found> Find(FindRequest request)
        {
            return request.Best(panels, panel => panel.Id, panel => (panel.Title, panel.Id), (panel, match) => new Found(panel.Id, panel.Title, match.Score) { Marked = match.Marked, Icon = Icon, Keys = KeysOf(panel) });
        }

        _seen = (panels, Find);
        return Find;
    }

    public Task<FoundOutcome> Choose(Found found, FoundChoice choice)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(choice);
        try
        {
            layout?.Open(found.Id, choice.By.Kind == CommandCallerKind.Agent ? choice.By.Name : "You");
            return FoundOutcome.Done;
        }
        catch (PanelException exception)
        {
            return Task.FromResult(new FoundOutcome(exception.Message, true));
        }
    }

    private static IReadOnlyList<string> KeysOf(Line panel)
    {
        return panel.Key == null ? [] : [panel.Key];
    }

    private sealed record Line(string Id, string Title, string? Key);

    // One that can be open several times is looked for by what it shows: "front", not "view".
    private List<Line> All()
    {
        // The window opens them with keys, and says which.
        var keys = (host?.WindowActions?.Invoke(false) ?? []).Where(action => action.Keys.Count > 0).DistinctBy(action => action.Id).ToDictionary(action => action.Id, action => action.Keys[0].Name);
        return
        [
            .. (host?.Panels ?? []).Where(panel => !panel.IsOverlay).SelectMany(panel => panel.Variants.Count == 0 ? [new Line(panel.Id, panel.Title, keys.GetValueOrDefault($"panel.{panel.Id}"))]
                : panel.Variants.Select(variant => new Line(new PanelId(panel.Id, 0, variant.Id).ToString(), variant.Title, null)))
        ];
    }
}
