//
// MenuSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Finding;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Finding;

/// <summary>Everything in the menus at the top of the window.</summary>
/// <remarks>For the person only, like the menus themselves: agents have commands for what they may do.</remarks>
public sealed class MenuSource(ModulePacket packet, ILocalizationManager texts) : MapFindSource(packet, texts)
{
    private static readonly PanelIcon Icon = new("action", [[new(0.2f, 0.28f), new(0.8f, 0.28f)], [new(0.2f, 0.5f), new(0.8f, 0.5f)], [new(0.2f, 0.72f), new(0.8f, 0.72f)]]);

    private (IReadOnlyList<Line> Lines, Func<FindRequest, IReadOnlyList<Found>> Look)? _seen;

    public override string Id => "map.menu";

    public override string Title => Text("find.menu", "Actions");

    public override int Order => 20;

    internal override Func<FindRequest, IReadOnlyList<Found>> Look(MapWindow window)
    {
        List<Line> lines =
        [
            .. window.Menus.Actions.Select(action => new Line(action.Entry.Item.Id, LabelOf(action.Entry), action.Entry.Submenu ?? action.Menu, action.Entry.Item.Keys, action.Entry.Item.IsEnabled))
        ];
        if (_seen is { } seen && seen.Lines.SequenceEqual(lines))
        {
            return seen.Look;
        }

        var problem = Text("find.not_now", "Not possible now");
        IReadOnlyList<Found> Find(FindRequest request)
        {
            return request.Best(lines, line => line.Id, line => (line.Label, line.Menu), (line, match) => new Found(line.Id, line.Label, line.IsEnabled ? match.Score : match.Score / 2)
            {
                Marked = match.Marked, Icon = Icon, Note = line.Menu, Keys = line.Keys, Problem = line.IsEnabled ? null : problem, IsPersonOnly = true
            });
        }

        _seen = (lines, Find);
        return Find;
    }

    internal override Task<FoundOutcome> Choose(MapWindow window, Found found, FoundChoice choice)
    {
        if (window.Menus.Actions.Select(action => action.Entry).FirstOrDefault(entry => entry.Item.Id == found.Id) is not { Item.IsEnabled: true } entry)
        {
            return Refuse(Text("find.not_now", "Not possible now"));
        }

        entry.Run();
        return FoundOutcome.Done;
    }

    // Three dots say in a menu that a question follows. Here nobody would type them.
    private static string LabelOf(MapMenuEntry entry)
    {
        return entry.Item.Label.TrimEnd('.');
    }

    private sealed record Line(string Id, string Label, string Menu, string Keys, bool IsEnabled);
}
