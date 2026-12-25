//
// MachineFling.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Commands;

[Command("machine-fling", "Pushes or throws something while the level runs, as a hand does: a loose thing, a part on a joint with its whole machine, or what a script has made and let fall. The point gets this speed at once, " +
                          "or what comes nearest to it where joints hold it. The run goes on, and the level stays as it is.", Access = CommandAccess.Write)]
public sealed class MachineFling(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, ILevelHand? hand = null)
    : MachineCommand<MachineFling.Arguments>(workspace, machines, runner, loose)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Runner.Follow(Level);
        var motion = Level.Motion;
        if (motion.State == MotionState.Stopped)
        {
            throw new LevelEditException("stopped", "The level stands still, so nothing can fly.", "Use machine-play first, or machine-run --to 0 to begin with the time standing still.");
        }

        var (speed, place) = (PointOf(arguments.Speed, "speed"), PlaceOf(arguments.Object));
        var at = arguments.At is { } point ? PointOf(point, "at") : place.Center;
        if (MoverOf(arguments.Object) is not { } what || !(hand ?? throw new LevelEditException("not_loaded", $"This needs {nameof(ILevelHand)}, which no loaded module provides.")).Fling(Level, what, at, speed))
        {
            throw new LevelEditException("does_not_move", place.By == "script" ? $"A script says where {place.Name} is, so nobody else can move it." : $"{place.Name} does not move.",
                "set_loose lets something fall, and create_joint joins it to something.");
        }

        var isLimited = speed.Length() > HandFeel.Fastest;
        return Answer(new { motion.Time, Object = place.Name, At = at, Speed = isLimited ? speed * (float)(HandFeel.Fastest / speed.Length()) : speed, IsLimited = isLimited },
            $"{place.Name} is thrown{(isLimited ? FormattableString.Invariant($", with {HandFeel.Fastest} m/s, which is the most") : "")}.{(motion.State == MotionState.Paused ? " It flies as soon as time goes on." : "")}");
    }

    private static Vector3 PointOf(double[] numbers, string name)
    {
        return numbers.Length == 3 && numbers.All(double.IsFinite) ? new Vector3((float)numbers[0], (float)numbers[1], (float)numbers[2])
            : throw new LevelEditException("not_a_point", $"--{name} needs three numbers: x, y and z.");
    }

    public sealed class Arguments
    {
        [Parameter("Name or id of a block, a copy or a group, or the name of what a script has made.")]
        public required string Object { get; init; }

        [Parameter("How fast the point should move then, as x, y and z in metres per second. At most 25 m/s in all.")]
        public required double[] Speed { get; init; }

        [Parameter("Where it is pushed, as x, y and z in the world where it is now. Beside the middle it also gets a spin. The middle when it is left out.")]
        public double[]? At { get; init; }
    }
}
