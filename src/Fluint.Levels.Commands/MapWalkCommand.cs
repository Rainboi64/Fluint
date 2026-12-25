//
// MapWalkCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Values;

namespace Fluint.Levels.Commands;

[Command("map-walk", "Lets the person at the screen go through a 3D view of the map editor with W, A, S and D, flying through everything or on foot with floors, walls and stairs, or ends it. " +
                     "Also sets how large they are on foot. Without arguments it says how it is. To look from a place, use map-camera first.", Access = CommandAccess.Write)]
public sealed class MapWalkCommand(LevelWorkspace? workspace = null) : MapCommand<MapWalkCommand.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var view = FindView(arguments.View);
        if (Map.DirectionOf(view) != LevelView.Perspective)
        {
            throw new LevelEditException("flat_view", $"View {view} is flat, and nobody can walk through a drawing.", "Name a 3D view.");
        }

        var size = Map.Walker with
        {
            Eyes = Checked(nameof(MapWalker.Eyes), arguments.Eyes) ?? Map.Walker.Eyes,
            StepHeight = Checked(nameof(MapWalker.StepHeight), arguments.Step) ?? Map.Walker.StepHeight,
            JumpHeight = Checked(nameof(MapWalker.JumpHeight), arguments.Jump) ?? Map.Walker.JumpHeight
        };
        Map.Walker = size;
        switch (arguments.Mode)
        {
            case WalkChoice.Off:
                Map.Walks.Remove(view);
                break;
            case WalkChoice.Flying:
                Map.Walks[view] = MapWalk.Flying;
                break;
            case WalkChoice.OnFoot:
                Map.Walks[view] = MapWalk.OnFoot;
                break;
        }

        var now = Map.Walks.TryGetValue(view, out var walk) ? walk : (MapWalk?)null;
        return Answer(new { View = view, Walk = now, size.Eyes, Step = size.StepHeight, Jump = size.JumpHeight },
            $"{(now switch { null => $"Nobody walks through view {view}", MapWalk.Flying => $"View {view} is flown through", _ => $"View {view} is walked through on foot" })}. " +
            $"Eyes at {size.Eyes} m, steps up to {size.StepHeight} m, jumps {size.JumpHeight} m high.");
    }

    // The limits are where the value is described.
    private static float? Checked(string name, float? value)
    {
        if (value is not { } number)
        {
            return null;
        }

        foreach (var info in DescribedValues.Of(typeof(MapWalker)).Values)
        {
            if (string.Equals(info.Name.Replace("_", ""), name, StringComparison.OrdinalIgnoreCase) && !(number >= info.Min && number <= info.Max))
            {
                throw new LevelEditException("out_of_range", $"{info.Title} cannot be {number} m.", $"It is between {info.Min} and {info.Max} m.");
            }
        }

        return number;
    }

    /// <summary>What to do with a view.</summary>
    public enum WalkChoice
    {
        Off,
        Flying,
        OnFoot
    }

    public sealed class Arguments
    {
        [Parameter("What to do: Flying, OnFoot or Off. When left out, it stays as it is. Whoever has no free floor near them on foot goes on flying.")]
        public WalkChoice? Mode
        {
            get;
            init;
        }

        [Parameter(ViewHelp)]
        public string View
        {
            get;
            init;
        } = "3d";

        [Parameter("How high the eyes are above the floor on foot, in metres.")]
        public float? Eyes
        {
            get;
            init;
        }

        [Parameter("The highest step that is walked up without jumping, in metres.")]
        public float? Step
        {
            get;
            init;
        }

        [Parameter("How high a jump goes, in metres.")]
        public float? Jump
        {
            get;
            init;
        }
    }
}
