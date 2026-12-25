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
        Map.ShowsGuides = arguments.Guides == Switch.Unchanged ? Map.ShowsGuides : arguments.Guides == Switch.On;
        Map.ShowsDimensions = arguments.Dimensions == Switch.Unchanged ? Map.ShowsDimensions : arguments.Dimensions == Switch.On;
        return Answer(new { Objects = Map.CatchesObjects, Guides = Map.ShowsGuides, Dimensions = Map.ShowsDimensions, Person.Grid },
            $"Snapping to objects is {Word(Map.CatchesObjects)}, to the grid {Word(Person.Grid.Snap)}. Guides are {(Map.ShowsGuides ? "shown" : "hidden")}, dimensions {(Map.ShowsDimensions ? "shown" : "hidden")}.");

        static string Word(bool isOn)
        {
            return isOn ? "on" : "off";
        }
    }

    public sealed class Arguments
    {
        [Parameter("Whether to snap to what is there.")]
        public Switch Objects
        {
            get;
            init;
        }

        [Parameter("Whether guides are shown and snapped to.")]
        public Switch Guides
        {
            get;
            init;
        }

        [Parameter("Whether dimensions are shown.")]
        public Switch Dimensions
        {
            get;
            init;
        }
    }
}
