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

/// <summary>Everything that can be done and is no tool: what is in the menus, on the wheel, or only on a key.</summary>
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
        List<Line> lines = [.. Actions(window.ActionsInFrame).Select(action => Line.Of(action, action.Id, action.Icon ?? Icon, action.Place))];
        if (_seen is { } seen && seen.Lines.SequenceEqual(lines))
        {
            return seen.Look;
        }

        IReadOnlyList<Found> Find(FindRequest request)
        {
            return [.. Best(request, lines).Select(found => found with { IsPersonOnly = true })];
        }

        _seen = (lines, Find);
        return Find;
    }

    // Without what other sources find: the tools, the panels and the search itself. And without what only a hand on a key can do.
    private static IEnumerable<PanelAction> Actions(IReadOnlyList<PanelAction> all)
    {
        return all.Where(action => action.Run != null && action.Id != "search"
                                                                    && !action.Id.StartsWith(MainMenu.Tool, StringComparison.Ordinal) && !action.Id.StartsWith(MainMenu.Panel, StringComparison.Ordinal));
    }

    internal override Task<FoundOutcome> Choose(MapWindow window, Found found, FoundChoice choice)
    {
        if (Actions(window.ActionsNow).FirstOrDefault(action => action.Id == found.Id) is not { Run: { } run } action)
        {
            return Refuse(Text("find.not_now", "Not possible now"));
        }

        if (action.Problem is { } problem)
        {
            return Refuse(problem);
        }

        run();
        return FoundOutcome.Done;
    }
}
