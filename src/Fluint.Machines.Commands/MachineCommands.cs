//
// MachineCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Commands;

[Command("machine-status", "Lists the joints of the level with their angles, places, speeds and motors, and everything that is wrong with them. " +
                           "Joints are made and changed with level-edit: create_joint, set_joint, set_motor, delete.", Access = CommandAccess.Read)]
public sealed class MachineStatus(LevelWorkspace? workspace = null, IMachines? machines = null) : MachineCommand<NoArguments>(workspace, machines)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        return Answer();
    }
}

[Command("machine-play", "Lets the machines of the level run, in time with the clock. This never changes the level; machine-stop puts everything back.", Access = CommandAccess.Write)]
public sealed class MachinePlay(LevelWorkspace? workspace = null, IMachines? machines = null) : MachineCommand<NoArguments>(workspace, machines)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        Machines.Play(Level);
        return Answer();
    }
}

[Command("machine-pause", "Lets the machines stand still where they are. machine-play goes on from there.", Access = CommandAccess.Write)]
public sealed class MachinePause(LevelWorkspace? workspace = null, IMachines? machines = null) : MachineCommand<NoArguments>(workspace, machines)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        Machines.Follow(Level);
        Machines.Pause(Level);
        return Answer();
    }
}

[Command("machine-stop", "Stops the machines and puts every part back to where it is in the level.", Access = CommandAccess.Write)]
public sealed class MachineStop(LevelWorkspace? workspace = null, IMachines? machines = null) : MachineCommand<NoArguments>(workspace, machines)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        Machines.Stop(Level);
        return Answer();
    }
}

[Command("machine-run", "Runs the machines to an exact time, as fast as the computer can, and pauses there. An earlier time begins from the start. The same time always gives the same result.", Access = CommandAccess.Write)]
public sealed class MachineRunTo(LevelWorkspace? workspace = null, IMachines? machines = null) : MachineCommand<MachineRunTo.Arguments>(workspace, machines)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        if (arguments.To == null == (arguments.For == null))
        {
            throw new LevelEditException("missing_parameter", "Say either --to a time or --for how long.");
        }

        Machines.RunTo(Level, arguments.To ?? Level.Motion.Time + arguments.For!.Value);
        return Answer();
    }

    public sealed class Arguments
    {
        [Parameter("The time on the machine's clock in seconds. It is rounded to a step of 1/120 s.", Minimum = 0)]
        public double? To { get; init; }

        [Parameter("How many seconds from now on.", Minimum = 0)]
        public double? For { get; init; }
    }
}

[Command("machine-read", "Tells the exact angle or place of one joint, and its speed.", Access = CommandAccess.Read)]
public sealed class MachineRead(LevelWorkspace? workspace = null, IMachines? machines = null) : MachineCommand<MachineRead.Arguments>(workspace, machines)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Machines.Follow(Level);
        var reading = Machines.Read(Level, Joint(arguments.Joint));
        return Answer(new { Level.Motion.Time, Joint = reading }, TextOf(reading));
    }

    public sealed class Arguments
    {
        [Parameter("Name or id of the joint.")]
        public required string Joint { get; init; }
    }
}

[Command("machine-drive", "Turns a hinge to an angle or moves a slider to a place, and everything that is joined goes along. Says what is in the way when it cannot. The level stays as it is.", Access = CommandAccess.Write)]
public sealed class MachineDrive(LevelWorkspace? workspace = null, IMachines? machines = null) : MachineCommand<MachineDrive.Arguments>(workspace, machines)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var joint = Joint(arguments.Joint);
        var result = Machines.Drive(Level, joint, arguments.To);
        var reading = Machines.Read(Level, joint);
        return Answer(new { result.Arrived, result.Reason, Joint = reading }, $"{(result.Reason is { } reason ? $"{reason} " : "")}{TextOf(reading)}", !result.Arrived);
    }

    public sealed class Arguments
    {
        [Parameter("Name or id of a hinge or a slider.")]
        public required string Joint { get; init; }

        [Parameter("Degrees or metres, counted from where it is at rest. 720 is two turns.")]
        public required double To { get; init; }
    }
}

[Command("machine-speed", "Gives a motor another speed until the machines are stopped, without changing the level. set_motor in level-edit changes it for good.", Access = CommandAccess.Write)]
public sealed class MachineSpeed(LevelWorkspace? workspace = null, IMachines? machines = null) : MachineCommand<MachineSpeed.Arguments>(workspace, machines)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Machines.Follow(Level);
        var joint = Joint(arguments.Joint);
        Machines.SetSpeed(Level, joint, arguments.Speed);
        var reading = Machines.Read(Level, joint);
        return Answer(new { Joint = reading }, TextOf(reading));
    }

    public sealed class Arguments
    {
        [Parameter("Name or id of a hinge or a slider.")]
        public required string Joint { get; init; }

        [Parameter("Turns per minute or metres per second. Left out, it is what the level says again.")]
        public double? Speed { get; init; }
    }
}

[Command("machine-check", "Says what is wrong with the machines, and runs them for a while to find parts that run into each other or get stuck. Everything is put back afterwards.", Access = CommandAccess.Write)]
public sealed class MachineCheck(LevelWorkspace? workspace = null, IMachines? machines = null) : MachineCommand<MachineCheck.Arguments>(workspace, machines)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var report = Machines.Inspect(Level);
        if (Level.Motion.State != MotionState.Stopped)
        {
            throw new LevelEditException("running", "The machines are running.", "Use machine-stop first.");
        }

        var worst = new Dictionary<(string, string), (PartOverlap Overlap, double Time)>();
        string? stuck = null;
        var looks = arguments.Seconds > 0 ? arguments.Looks : 0;
        try
        {
            for (var i = 1; i <= looks && stuck == null; i++)
            {
                try
                {
                    Machines.RunTo(Level, arguments.Seconds * i / looks);
                }
                catch (LevelEditException exception) when (exception.Code is "stuck" or "locked" or "no_motor")
                {
                    stuck = exception.Message;
                }

                foreach (var overlap in Machines.Overlaps(Level))
                {
                    if (!worst.TryGetValue((overlap.First, overlap.Second), out var before) || before.Overlap.Volume < overlap.Volume)
                    {
                        worst[(overlap.First, overlap.Second)] = (overlap, Level.Motion.Time);
                    }
                }
            }
        }
        finally
        {
            Machines.Stop(Level);
        }

        var overlaps = worst.Values.OrderByDescending(one => one.Overlap.Volume).ToList();
        var isFine = report.Problems.Count == 0 && stuck == null && overlaps.Count == 0;
        List<string> lines = [.. report.Problems.Select(problem => problem.Message)];
        if (stuck != null)
        {
            lines.Add(stuck);
        }

        if (overlaps.Count > 0)
        {
            lines.Add(TextOf([.. overlaps.Select(one => one.Overlap)]));
        }

        lines.Insert(0, isFine ? string.Create(CultureInfo.InvariantCulture, $"The {report.Joints.Count} joints fit together{(looks > 0 ? $", and in {arguments.Seconds} s nothing ran into anything" : "")}.") : "Something is wrong:");
        return Answer(new { Fine = isFine, report.Freedom, report.Problems, Stuck = stuck, Overlaps = overlaps.Select(one => new { one.Overlap, one.Time }) }, string.Join('\n', lines));
    }

    public sealed class Arguments
    {
        [Parameter("How long to run, on the machine's clock. 0 looks only at the joints.", Minimum = 0, Maximum = 3600)]
        public double Seconds { get; init; } = 2;

        [Parameter("How many times to look for parts inside each other on the way.", Minimum = 1, Maximum = 1000)]
        public int Looks { get; init; } = 24;
    }
}

[Command("machine-axes", "Lists the round edges and holes of an object with their middle, axis and radius. Joints usually go there.", Access = CommandAccess.Read)]
public sealed class MachineAxes(LevelWorkspace? workspace = null, IMachines? machines = null, IRoundEdges? edges = null) : MachineCommand<MachineAxes.Arguments>(workspace, machines)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var finder = edges ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IRoundEdges)}, which no loaded module provides.");
        var named = Level.FindByName(arguments.Object);
        if (named.Count != 1)
        {
            throw new LevelEditException("unknown_object", $"There {(named.Count == 0 ? "is no object" : $"are {named.Count} objects")} with the name \"{arguments.Object}\".");
        }

        var found = Level.AllMembersOf(named[0]).Prepend(named[0]).SelectMany(entity => Level.PiecesOf(entity)).Where(piece => !piece.IsPoint)
            .SelectMany(piece => finder.Of(piece.Solid!, piece.Pose).Select(edge => new { Object = piece.Name, Center = edge.Center.ToVector3(), Axis = edge.Axis.ToVector3(), Radius = Math.Round(edge.Radius, 6), Hole = edge.IsHole })).ToList();
        return Answer(new { Edges = found }, found.Count == 0 ? "Nothing in it is round." : string.Join('\n', found.Select(edge => string.Create(CultureInfo.InvariantCulture,
            $"{edge.Object}: {(edge.Hole ? "hole" : "edge")} at [{edge.Center.X:0.####}, {edge.Center.Y:0.####}, {edge.Center.Z:0.####}] along [{edge.Axis.X:0.###}, {edge.Axis.Y:0.###}, {edge.Axis.Z:0.###}], radius {edge.Radius:0.####} m"))));
    }

    public sealed class Arguments
    {
        [Parameter("Name of a block or a group.")]
        public required string Object { get; init; }
    }
}
