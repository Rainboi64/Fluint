//
// LevelGridCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

[Command("level-grid", "Sets your own grid. With snap on, the positions and distances in your edits are rounded to it. Off for commands and " +
                       "agents until switched on. Without parameters it only shows the grid.",
    Access = CommandAccess.Write)]
public sealed class LevelGridCommand(LevelWorkspace? workspace = null) : LevelCommand<LevelGridCommand.Arguments>(workspace)
{
    public enum Snap
    {
        Unchanged,
        On,
        Off
    }

    protected override CommandResult Execute(Arguments arguments)
    {
        var session = Session;
        session.Grid = new LevelGrid(arguments.Size > 0 ? arguments.Size : session.Grid.Size,
            arguments.Snapping == Snap.Unchanged ? session.Grid.Snap : arguments.Snapping == Snap.On);
        return Answer(session.Grid, string.Create(CultureInfo.InvariantCulture,
            $"Grid of {session.Grid.Size} m, snapping {(session.Grid.Snap ? "on" : "off")}."));
    }

    public sealed class Arguments
    {
        [Parameter("Distance between grid lines in metres. 0 leaves it as it is.", Minimum = 0, Maximum = 1024)]
        public float Size
        {
            get;
            init;
        }

        [Parameter("Whether to round to the grid.")]
        public Snap Snapping
        {
            get;
            init;
        }
    }
}
