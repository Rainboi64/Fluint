//
// MapSnap.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Commands;

[Command("map-snap", "Says whether the tools of the person at the screen snap to corners, edges, middles and centres of what is there, and switches it on or off. The grid is another matter: level-grid is about your own.",
    Access = CommandAccess.Write)]
public sealed class MapSnap(LevelWorkspace? workspace = null) : MapCommand<MapSnap.Arguments>(workspace)
{
    public enum Switch
    {
        Unchanged,
        On,
        Off
    }

    protected override CommandResult Execute(Arguments arguments)
    {
        Map.CatchesObjects = arguments.Objects == Switch.Unchanged ? Map.CatchesObjects : arguments.Objects == Switch.On;
        return Answer(new { Objects = Map.CatchesObjects, Person.Grid }, $"Snapping to objects is {(Map.CatchesObjects ? "on" : "off")}, to the grid {(Person.Grid.Snap ? "on" : "off")}.");
    }

    public sealed class Arguments
    {
        [Parameter("Whether to snap to what is there.")]
        public Switch Objects
        {
            get;
            init;
        }
    }
}
