//
// MapLayout.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

[Command("map-layout", "Shows only one view of the map editor for a while, or all views of the workspace again. To open, close or move panels use panel-open, panel-close and panel-move.", Access = CommandAccess.Write)]
public sealed class MapLayout(LevelWorkspace? workspace = null) : MapCommand<MapLayout.Arguments>(workspace)
{
    public enum Choice
    {
        Four,
        Top,
        Front,
        Side,
        Perspective
    }

    protected override CommandResult Execute(Arguments arguments)
    {
        Map.Maximised = arguments.Views == Choice.Four ? null : (LevelView)(arguments.Views - 1);
        return Answer(new { Map.Maximised }, arguments.Views == Choice.Four ? "All views of the workspace are shown." : $"Only the {arguments.Views} view is shown.");
    }

    public sealed class Arguments
    {
        [Parameter("The name of one view, or four for all of the workspace.")]
        public Choice Views
        {
            get;
            init;
        }
    }
}
