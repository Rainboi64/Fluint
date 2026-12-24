//
// FlowCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Fluint.Layer.Commands;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;

namespace Fluint.Flows.Commands;

[Command("flow-boxes", "Lists the boxes that a flow can be built of, with their inputs, outputs and settings. Flows of the project are boxes too. " +
                       "A flow is a text file that file-write makes: the first line is about the flow, then one line for each box. See flow-check.", Access = CommandAccess.Read)]
public sealed class FlowBoxes(LevelWorkspace? workspace = null, IFlowRunner? runner = null) : FlowCommand<FlowBoxes.Arguments>(workspace, runner)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var nodes = Runner.GetNodes().Where(node => node.Name.Contains(arguments.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var text = new StringBuilder($"{nodes.Count} boxes.");
        foreach (var node in nodes)
        {
            text.Append($"\n{node.Name}: {node.Description}");
            Add("in", node.Inputs.Select(port => $"{port.Name} ({port.Kind})"));
            Add("out", node.Outputs.Select(port => $"{port.Name} ({port.Kind}{(port.Later ? ", later" : "")})"));
            Add("set", node.Settings.Select(setting => $"{setting.Name} = {setting.Default}"));
        }

        return Answer(new { Boxes = nodes }, text.ToString());

        void Add(string title, IEnumerable<string> items)
        {
            if (string.Join(", ", items) is { Length: > 0 } list)
            {
                text.Append($"\n  {title}: {list}");
            }
        }
    }

    public sealed class Arguments
    {
        [Parameter("Only those with this in their name.")]
        public string Name { get; init; } = "";
    }
}

[Command("flow-check", "Says everything that is wrong with a flow of the project, without starting it. A flow looks like this: " +
                       """{"fluint_flow":1,"beat":0.2,"grid":{"size":[32,1,32],"layers":{"alive":"small"}}} """ +
                       """and on the next lines {"name":"count","box":"cells-around","set":{"layer":"alive"},"at":[200,0],"to":{"out":["three.in"]}}.""", Access = CommandAccess.Read)]
public sealed class FlowCheck(LevelWorkspace? workspace = null, IFlowRunner? runner = null) : FlowCommand<FlowCheck.Arguments>(workspace, runner)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var path = FlowFiles.PathFor(arguments.Flow);
        var problems = Runner.Check(path);
        var canRun = !problems.Any(problem => problem.IsError);
        return Answer(new { Flow = path, CanRun = canRun, Problems = problems },
            string.Join('\n', [$"{path} {(canRun ? "can run." : "cannot run.")}", .. problems.Select(problem => $"  {TextOf(problem)}")]));
    }

    public sealed class Arguments
    {
        [Parameter("The flow: \"life\" is flows/life.flow.")]
        public required string Flow { get; init; }
    }
}

[Command("flow-start", "Starts a flow on the open level. It plays beside the window. Everything it does is one undo step of yours when it ends.", Access = CommandAccess.Write)]
public sealed class FlowStartCommand(LevelWorkspace? workspace = null, IFlowRunner? runner = null) : FlowCommand<FlowStartCommand.Arguments>(workspace, runner)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(Runner.Start(Session, new FlowStart
        {
            Path = FlowFiles.PathFor(arguments.Flow), Seed = arguments.Seed, Speed = arguments.Speed, Ticks = arguments.Ticks, Until = arguments.Until, KeepOnError = arguments.KeepOnError
        }));
    }

    public sealed class Arguments
    {
        [Parameter("The flow: \"life\" is flows/life.flow.")]
        public required string Flow { get; init; }

        [Parameter("Decides everything that is left to chance. The same seed on the same level gives the same result.")]
        public long Seed { get; init; }

        [Parameter("1 is the speed of the clock, 0 as fast as possible.", Minimum = 0, Maximum = 1000000)]
        public double Speed { get; init; } = 1;

        [Parameter("Pause after this many ticks. 0 starts paused.", Minimum = 0)]
        public int? Ticks { get; init; }

        [Parameter("End after this many seconds of the time in the flow.", Minimum = 0)]
        public double? Until { get; init; }

        [Parameter("What to do when a box fails: keep what was made until then, or put the level back.")]
        public bool KeepOnError { get; init; }
    }
}

[Command("flow-step", "Runs a few ticks of the flow and pauses it. A tick is one moment in which something happens.", Access = CommandAccess.Write)]
public sealed class FlowStep(LevelWorkspace? workspace = null, IFlowRunner? runner = null) : FlowCommand<FlowStep.Arguments>(workspace, runner)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(Runner.Step(Level, arguments.Ticks));
    }

    public sealed class Arguments
    {
        [Parameter("How many.", Minimum = 1)]
        public int Ticks { get; init; } = 1;
    }
}

[Command("flow-pause", "Pauses the flow after the tick it is in.", Access = CommandAccess.Write)]
public sealed class FlowPause(LevelWorkspace? workspace = null, IFlowRunner? runner = null) : FlowCommand<NoArguments>(workspace, runner)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        return Answer(Runner.Pause(Level));
    }
}

[Command("flow-play", "Lets a paused flow go on, or changes its speed.", Access = CommandAccess.Write)]
public sealed class FlowPlay(LevelWorkspace? workspace = null, IFlowRunner? runner = null) : FlowCommand<FlowPlay.Arguments>(workspace, runner)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(Runner.Play(Level, arguments.Speed));
    }

    public sealed class Arguments
    {
        [Parameter("1 is the speed of the clock, 0 as fast as possible. Left out, it stays as it is.", Minimum = 0, Maximum = 1000000)]
        public double? Speed { get; init; }
    }
}

[Command("flow-change", "Reads the file of the running flow again. The new rules count from the next tick, and everything else stays: the grid, the objects, the time. " +
                        "If the file has errors, the flow goes on with the old rules and the answer says what is wrong.", Access = CommandAccess.Write)]
public sealed class FlowChangeCommand(LevelWorkspace? workspace = null, IFlowRunner? runner = null) : FlowCommand<NoArguments>(workspace, runner)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        return Answer(Runner.Change(Level), true);
    }
}

[Command("flow-restart", "Puts the level back to how it was before the flow and starts again with the file as it is now.", Access = CommandAccess.Write)]
public sealed class FlowRestart(LevelWorkspace? workspace = null, IFlowRunner? runner = null) : FlowCommand<FlowRestart.Arguments>(workspace, runner)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(Runner.Restart(Level, arguments.Seed), true);
    }

    public sealed class Arguments
    {
        [Parameter("Another seed. Left out, it stays the same one.")]
        public long? Seed { get; init; }
    }
}

[Command("flow-stop", "Ends the flow. What it did stays in the level as one undo step.", Access = CommandAccess.Write)]
public sealed class FlowStop(LevelWorkspace? workspace = null, IFlowRunner? runner = null) : FlowCommand<FlowStop.Arguments>(workspace, runner)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(Runner.Stop(Level, !arguments.Undo));
    }

    public sealed class Arguments
    {
        [Parameter("Put the level back to how it was before instead.")]
        public bool Undo { get; init; }
    }
}

[Command("flow-status", "Shows how the flow of the open level is doing, and how many things went through every wire.", Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)] // It may wait, and the main thread has to show meanwhile what happens.
public sealed class FlowStatusCommand(LevelWorkspace? workspace = null, IFlowRunner? runner = null) : FlowCommand<FlowStatusCommand.Arguments>(workspace, runner)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(arguments.Wait > 0
            ? Runner.Wait(Level, TimeSpan.FromSeconds(arguments.Wait))
            : Runner.GetStatus(Level) ?? throw new LevelEditException("no_flow", "No flow was started on this level.", "Use flow-start."));
    }

    public sealed class Arguments
    {
        [Parameter("Wait up to this many seconds until the flow is paused or has ended.", Minimum = 0, Maximum = 600)]
        public double Wait { get; init; }
    }
}
