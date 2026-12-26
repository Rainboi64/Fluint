//
// ToolSource.cs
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

/// <summary>The tools.</summary>
public sealed class ToolSource(ModulePacket packet, ILocalizationManager texts) : MapFindSource(packet, texts)
{
    private (IReadOnlyList<Line> Lines, Func<FindRequest, IReadOnlyList<Found>> Look)? _seen;

    public override string Id => "map.tools";

    public override string Title => Text("find.tools", "Tools");

    public override int Order => 15;

    internal override Func<FindRequest, IReadOnlyList<Found>> Look(MapWindow window)
    {
        List<Line> lines =
        [
            .. window.ActionsInFrame.Where(action => action.Id.StartsWith(MainMenu.Tool, StringComparison.Ordinal)).Select(action => Line.Of(action, action.Id[MainMenu.Tool.Length..], action.Icon, null))
        ];
        if (_seen is { } seen && seen.Lines.SequenceEqual(lines))
        {
            return seen.Look;
        }

        IReadOnlyList<Found> Find(FindRequest request)
        {
            return Best(request, lines);
        }

        _seen = (lines, Find);
        return Find;
    }

    internal override Task<FoundOutcome> Choose(MapWindow window, Found found, FoundChoice choice)
    {
        if (window.Controller.Tools.FirstOrDefault(tool => tool.Id == found.Id) is not { } tool)
        {
            return Refuse(Text("find.tool_gone", "There is no tool {0} now.", found.Title));
        }

        window.Controller.Choose(tool);
        return FoundOutcome.Done;
    }
}
