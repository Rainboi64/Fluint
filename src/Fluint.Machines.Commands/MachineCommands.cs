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
using Fluint.Layer.Scripts;
using Fluint.Layer.Threading;

namespace Fluint.Machines.Commands;

[Command("machine-status", "Lists the joints of the level with their angles, places, speeds, motors and forces, how many loose things there are, and everything that is wrong with them. " +
                           "Joints are made and changed with level-edit: create_joint, set_joint, set_motor, delete. set_loose says what falls, and set_air gives the level air and wind.", Access = CommandAccess.Read)]
public sealed class MachineStatus(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null) : MachineCommand<NoArguments>(workspace, machines, runner, loose)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        return Answer();
    }
}

[Command("machine-play", "Lets the level run, in time with the clock: the machines move, what is loose falls, and the scripts on objects run. This never changes the level; machine-stop puts everything back.", Access = CommandAccess.Write)]
public sealed class MachinePlay(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null) : MachineCommand<NoArguments>(workspace, machines, runner, loose)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        Runner.Play(Level);
        return Answer();
    }
}

[Command("machine-pause", "Lets the machines, all loose things and the scripts on objects stand still where they are. machine-play goes on from there.", Access = CommandAccess.Write)]
public sealed class MachinePause(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null) : MachineCommand<NoArguments>(workspace, machines, runner, loose)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        Runner.Follow(Level);
        Runner.Pause(Level);
        return Answer();
    }
}

[Command("machine-stop", "Stops the run and puts every part and every loose thing back to where it is in the level.", Access = CommandAccess.Write)]
public sealed class MachineStop(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null) : MachineCommand<NoArguments>(workspace, machines, runner, loose)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        Runner.Stop(Level);
        return Answer();
    }
}

[Command("machine-run", "Runs the machines, the loose things and the scripts on objects to an exact time, as fast as the computer can, and pauses there. An earlier time begins from the start. The same time always gives the same result.", Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public sealed class MachineRunTo(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, IMainThreadDispatcher? dispatcher = null)
    : MachineCommand<MachineRunTo.Arguments>(workspace, machines, runner, loose)
{
    // The window draws between two pieces, and the person sees the machine run quickly.
    private static readonly TimeSpan Piece = TimeSpan.FromMilliseconds(15);

    protected override CommandResult Execute(Arguments arguments)
    {
        if (arguments.To == null == (arguments.For == null))
        {
            throw new LevelEditException("missing_parameter", "Say either --to a time or --for how long.");
        }

        var stop = Context.Cancellation;
        var (level, target) = OnMain(dispatcher, () => (Level, arguments.To ?? Level.Motion.Time + arguments.For!.Value));
        (long Step, long Version)? left = null;
        while (!OnMain(dispatcher, () => GoOn(level, target, ref left)))
        {
            stop.ThrowIfCancellationRequested();
        }

        return OnMain(dispatcher, () => workspace?.Current == level ? Answer() : Answer(new { Time = target }, $"It ran to {target.ToString(CultureInfo.InvariantCulture)} s. Another level is open now."));
    }

    private bool GoOn(LevelDocument level, double target, ref (long, long)? left)
    {
        if (left is { } before)
        {
            // An edit can end the run too.
            Runner.Update(level);
            if (level.Motion.State != MotionState.Paused || (level.Motion.Step, level.Motion.Version) != before)
            {
                throw new LevelEditException("interrupted", string.Create(CultureInfo.InvariantCulture, $"It did not get to {target:0.###} s, because somebody has moved, played or stopped the machines meanwhile. {level.Motion.Message}").TrimEnd(), "Run it again when they are done.");
            }
        }

        var isThere = Runner.RunTowards(level, target, Piece);
        left = (level.Motion.Step, level.Motion.Version);
        return isThere;
    }

    public sealed class Arguments
    {
        [Parameter("The time on the machine's clock in seconds. It is rounded to a step of 1/120 s.", Minimum = 0)]
        public double? To { get; init; }

        [Parameter("How many seconds from now on.", Minimum = 0)]
        public double? For { get; init; }
    }
}

[Command("machine-read", "Tells the exact angle or place of one joint, its speed, what its motor gives and how much the joint holds, or where an object is now, how it is turned and how fast it moves.", Access = CommandAccess.Read)]
public sealed class MachineRead(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null) : MachineCommand<MachineRead.Arguments>(workspace, machines, runner, loose)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        if (arguments.Joint == null == (arguments.Object == null))
        {
            throw new LevelEditException("missing_parameter", "Say either --joint or --object.");
        }

        Runner.Follow(Level);
        if (arguments.Object is { } name)
        {
            var place = PlaceOf(name);
            return Answer(new { Level.Motion.Time, Object = place }, TextOf(place));
        }

        var reading = Machines.Read(Level, Joint(arguments.Joint!));
        return Answer(new { Level.Motion.Time, Joint = reading }, TextOf(reading));
    }

    public sealed class Arguments
    {
        [Parameter("Name or id of a joint.")]
        public string? Joint { get; init; }

        [Parameter("Name or id of a block, a copy or a group. It does not have to move.")]
        public string? Object { get; init; }
    }
}

[Command("machine-keep", "Writes what a run has made into the level, as one undo step, and ends the run: where the loose things lie, where machines have come to that nothing joins to the level, what scripts have made, moved, changed and removed, and what the values are that they share. What other joints move stays where the level says.", Access = CommandAccess.Write)]
public sealed class MachineKeep(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, ILevelEditor? editor = null, ILevelScripts? scripts = null)
    : MachineCommand<MachineKeep.Arguments>(workspace, machines, runner, loose)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var choice = new KeepChoice
        {
            // Whoever names some things wants those, and not all values besides.
            Things = arguments.Only == Part.Things || (arguments.Only == Part.All && (arguments.Objects != null || arguments.Values == null)),
            Values = arguments.Only == Part.Values || (arguments.Only == Part.All && (arguments.Values != null || arguments.Objects == null)),
            Objects = arguments.Objects,
            ValueNames = arguments.Values
        };
        Runner.Follow(Level);
        var count = KeepRequest.Count(Level, scripts);
        var result = (editor ?? throw new LevelEditException("not_loaded", $"This needs {nameof(ILevelEditor)}, which no loaded module provides."))
            .ExecuteJson(Session, KeepRequest.For(Level, scripts, choice));
        if (result.Error is { } error)
        {
            throw new LevelEditException(error.Code, error.Message, error.Hint);
        }

        Runner.Stop(Level);
        var isAll = choice is { Things: true, Values: true, Objects: null, ValueNames: null };
        var warnings = string.Concat(result.Warnings.Select(warning => $" {warning}"));
        return Answer(new { count.Things, count.Values, IsAll = isAll, result.Warnings },
            $"{(isAll ? $"What the run has made stays: things {count.Things}, values {count.Values}." : "What was asked for stays, and the rest is as before the run.")} level-history can undo it.{warnings}");
    }

    public enum Part
    {
        All,
        Things,
        Values
    }

    public sealed class Arguments
    {
        [Parameter("Names or ids of objects, or of what scripts have made: the name of a script, of a prefab, or of one thing. Only these are kept then, and everything else goes back. All of it when left out.")]
        public string[]? Objects { get; init; }

        [Parameter("Names of shared values. Only these are kept then, and everything else goes back. All of it when left out.")]
        public string[]? Values { get; init; }

        [Parameter("Only things, or only values.")]
        public Part Only { get; init; }
    }
}

[Command("machine-drive", "Turns a hinge to an angle or moves a slider to a place, and everything that is joined goes along. Says what is in the way when it cannot. The level stays as it is.", Access = CommandAccess.Write)]
public sealed class MachineDrive(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null) : MachineCommand<MachineDrive.Arguments>(workspace, machines, runner, loose)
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
public sealed class MachineSpeed(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null) : MachineCommand<MachineSpeed.Arguments>(workspace, machines, runner, loose)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Runner.Follow(Level);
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

[Command("machine-place", "Lets the motor of a joint go to a place and hold it until the machines are stopped, while time goes on. machine-drive puts it there at once. set_motor in level-edit changes it for good.", Access = CommandAccess.Write)]
public sealed class MachinePlace(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null) : MachineCommand<MachinePlace.Arguments>(workspace, machines, runner, loose)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Runner.Follow(Level);
        var joint = Joint(arguments.Joint);
        Machines.SetPlace(Level, joint, arguments.To);
        var reading = Machines.Read(Level, joint);
        return Answer(new { Joint = reading }, TextOf(reading));
    }

    public sealed class Arguments
    {
        [Parameter("Name or id of a hinge or a slider.")]
        public required string Joint { get; init; }

        [Parameter("Degrees or metres, counted from where it is at rest. Left out, it is what the level says again.")]
        public double? To { get; init; }
    }
}

[Command("machine-friction", "Gives a joint another friction until the machines are stopped, as a brake does. It only matters where the machine feels its weight. set_joint in level-edit changes it for good.", Access = CommandAccess.Write)]
public sealed class MachineFriction(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null) : MachineCommand<MachineFriction.Arguments>(workspace, machines, runner, loose)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Runner.Follow(Level);
        var joint = Joint(arguments.Joint);
        Machines.SetFriction(Level, joint, arguments.Friction);
        var reading = Machines.Read(Level, joint);
        return Answer(new { Joint = reading }, TextOf(reading));
    }

    public sealed class Arguments
    {
        [Parameter("Name or id of a hinge or a slider.")]
        public required string Joint { get; init; }

        [Parameter("N·m for a hinge, N for a slider. Left out, it is what the level says again.")]
        public double? Friction { get; init; }
    }
}

[Command("machine-check", "Says what is wrong with the machines, and runs them for a while to find parts that run into each other or get stuck. It does that on a copy: the level stays as it is, and can be changed meanwhile. A problem with repairs can be repaired with level-repair.", Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public sealed class MachineCheck(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, IMainThreadDispatcher? dispatcher = null, ILevelChecker? checker = null)
    : MachineCommand<MachineCheck.Arguments>(workspace, machines, runner, loose)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        // This can take long. The window does not wait for it, and what people do with the level meanwhile does not get into it.
        var stop = Context.Cancellation;
        var (original, revision, level) = OnMain(dispatcher, () => (Level, Level.ContentRevision, Level.CopyToRead()));
        var report = Machines.Inspect(level);
        var found = report.Problems.Count == 0 || checker == null ? [] : checker.Check(level, checker.RulesForNotes(level)).Findings;
        var problems = report.Problems.Select(problem => (Problem: problem, Finding: found.FirstOrDefault(finding => finding.Code == problem.Code && finding.Message == problem.Message)))
            .Select(one => (one.Problem, one.Finding, Repairs: one.Finding == null ? [] : checker!.RepairsFor(level, one.Finding))).ToList();
        var worst = new Dictionary<(string, string), (PartOverlap Overlap, double Time)>();
        string? stuck = null;
        var looks = arguments.Seconds > 0 ? arguments.Looks : 0;
        try
        {
            for (var i = 1; i <= looks && stuck == null; i++)
            {
                try
                {
                    Runner.RunTo(level, arguments.Seconds * i / looks, stop);
                }
                catch (LevelEditException exception) when (exception.Code is "stuck" or "locked" or "nothing_moves")
                {
                    stuck = exception.Message;
                }

                foreach (var overlap in Machines.Overlaps(level, stop))
                {
                    if (!worst.TryGetValue((overlap.First, overlap.Second), out var before) || before.Overlap.Volume < overlap.Volume)
                    {
                        worst[(overlap.First, overlap.Second)] = (overlap, level.Motion.Time);
                    }
                }
            }
        }
        finally
        {
            Runner.Stop(level);
        }

        var overlaps = worst.Values.OrderByDescending(one => one.Overlap.Volume).ToList();
        var isFine = report.Problems.Count == 0 && stuck == null && overlaps.Count == 0;
        List<string> lines = [.. problems.Select(one => one.Repairs.Count == 0 ? one.Problem.Message : one.Problem.Message + RepairTexts.For(one.Finding!, one.Repairs))];
        if (stuck != null)
        {
            lines.Add(stuck);
        }

        if (overlaps.Count > 0)
        {
            lines.Add(TextOf([.. overlaps.Select(one => one.Overlap)]));
        }

        lines.Insert(0, isFine ? string.Create(CultureInfo.InvariantCulture, $"The {report.Joints.Count} joints fit together{(looks > 0 ? $", and in {arguments.Seconds} s nothing ran into anything" : "")}.") : "Something is wrong:");
        var change = OnMain(dispatcher, () => !workspace!.Documents.Contains(original) ? "The level was closed meanwhile." : original.ContentRevision != revision ? "The level was changed meanwhile. This is about how it was when the check began." : null);
        if (change != null)
        {
            lines.Add(change);
        }

        return Answer(new { Fine = isFine, Changed = change != null ? true : (bool?)null, report.Freedom, Problems = problems.Select(one => new
        {
            one.Problem.Code, one.Problem.Message, one.Problem.Joints, Repairs = one.Repairs.Count > 0 ? one.Repairs.Select(repair => new { repair.Id, Title = repair.Title.ToString() }) : null
        }), Stuck = stuck, Overlaps = overlaps.Select(one => new { one.Overlap, one.Time }) }, string.Join('\n', lines));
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
public sealed class MachineAxes(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, IRoundEdges? edges = null) : MachineCommand<MachineAxes.Arguments>(workspace, machines, runner, loose)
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
