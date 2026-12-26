//
// MachineAir.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Commands;

[Command("machine-air", "Shows the person at the screen what the air does while the level runs: arrows for each push, faces tinted by pressure, and lines of smoke, which are an estimate. " +
                        "What is left out stays as it is; without anything it says what is shown. The air itself is set with set_air in level-edit.", Access = CommandAccess.Write)]
public sealed class MachineAir(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null) : MachineCommand<MachineAir.Arguments>(workspace, machines, runner, loose)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var state = workspace!.Map;
        foreach (var (mark, isOn) in new[] { (AirMarks.Arrows, arguments.Arrows), (AirMarks.Colours, arguments.Colours), (AirMarks.Smoke, arguments.Smoke) })
        {
            state.Air = isOn switch { true => state.Air | mark, false => state.Air & ~mark, _ => state.Air };
        }

        var shown = new[] { AirMarks.Arrows, AirMarks.Colours, AirMarks.Smoke }.Where(mark => (state.Air & mark) != 0).Select(mark => mark.ToString().ToLowerInvariant()).ToArray();
        var text = shown.Length == 0 ? "Nothing of the air is shown." : $"Shown of the air: {string.Join(", ", shown)}.";
        text += shown.Length == 0 ? "" : Level.Air == null ? " The level has no air, so there is nothing to see." : Level.Motion.State == MotionState.Stopped ? " It can be seen while the level runs." : "";
        return Answer(new { Shown = shown }, text);
    }

    public sealed class Arguments
    {
        [Parameter("true or false: an arrow at each place where the air pushes.")]
        public bool? Arrows { get; init; }

        [Parameter("true or false: the faces tinted by how hard the air pulls or presses on them.")]
        public bool? Colours { get; init; }

        [Parameter("true or false: lines of smoke around the things that the air pushes most.")]
        public bool? Smoke { get; init; }
    }
}
