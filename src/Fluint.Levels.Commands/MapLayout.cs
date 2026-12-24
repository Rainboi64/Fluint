//
// MapLayout.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.UI.Panels;

namespace Fluint.Levels.Commands;

[Command("map-layout", "Lets one view of the map editor fill the space of all for a while, or shows all views of the workspace again. panel-alone does the same with any panel. " +
                       "To change, add, close or move views use panel-show, panel-split, panel-close and panel-move.", Access = CommandAccess.Write)]
public sealed class MapLayout(LevelWorkspace? workspace = null, IPanelLayout? layout = null) : MapCommand<MapLayout.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        _ = Map; // Without an editor on the screen that is the answer.
        var isAll = arguments.Views.Equals("all", StringComparison.OrdinalIgnoreCase) || arguments.Views.Equals("four", StringComparison.OrdinalIgnoreCase);
        var view = isAll ? null : FindView(arguments.Views);
        try
        {
            Need(layout).ShowAlone(view == null ? null : MapViews.PanelOf(view));
        }
        catch (PanelException exception)
        {
            throw new LevelEditException("layout", exception.Message);
        }

        return Answer(new { Alone = view }, view == null ? "All views of the workspace are shown." : $"Only view {view} ({LevelViews.NameOf(Map.DirectionOf(view))}) is shown.");
    }

    public sealed class Arguments
    {
        [Parameter("The number or direction of one view, or all for all of the workspace.")]
        public string Views
        {
            get;
            init;
        } = "all";
    }
}
