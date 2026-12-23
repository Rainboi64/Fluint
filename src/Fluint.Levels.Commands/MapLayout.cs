//
// MapLayout.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

[Command("map-layout", "Shows all four views of the map editor on the screen, or only one of them.", Access = CommandAccess.Write)]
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
        return Answer(new { Map.Maximised }, arguments.Views == Choice.Four ? "All four views are shown." : $"Only the {arguments.Views} view is shown.");
    }

    public sealed class Arguments
    {
        [Parameter("Four, or the name of one view.")]
        public Choice Views
        {
            get;
            init;
        }
    }
}
