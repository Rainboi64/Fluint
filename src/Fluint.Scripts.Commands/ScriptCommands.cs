//
// ScriptCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Commands;

[Command("script-boxes", "Lists the boxes that a script can be built of, with their inputs and outputs. \"get:Name\", \"set:Name\" and \"increase:Name\" for variables and \"call:Name\" for functions " +
                         "of the script itself are not in the list. A script is a text file that file-write makes. See script-check.", Access = CommandAccess.Read)]
public sealed class ScriptBoxes(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IFlowPlayer? player = null) : ScriptCommand<ScriptBoxes.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var boxes = Runner.GetBoxes().Where(box => box.Name.Contains(arguments.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var text = new StringBuilder($"{boxes.Count} boxes.");
        foreach (var box in boxes)
        {
            text.Append($"\n{box.Name}{(box.IsEvent ? " (event)" : box.OnlyCalculates ? "" : " (acts)")}: {box.About}");
            Add("in", box.Inputs.Select(input => $"{input.Name} ({(input.Choices == null ? input.Type : string.Join("/", input.Choices))}{(input.Default == null ? "" : $", {input.Default}")})"));
            Add("out", box.Outputs.Select(output => $"{output.Name} ({output.Type})"));
            Add("then", box.Then.Where(then => then.Length > 0));
        }

        return Answer(new { Boxes = boxes }, text.ToString());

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

[Command("script-check", "Says everything that is wrong with a script of the project, without starting it. A script has one JSON object in each line: " +
                         """{"fluint_script":1,"beat":0.2,"grid":{"size":[32,1,32],"cell":1}} then variables {"variable":"Alive","type":"truth","per":"cell"} and boxes """ +
                         """{"name":"beat","box":"every-cell","then":"next"} {"name":"next","box":"set:Alive","from":{"to":"three"}} {"name":"three","box":"equal","from":{"a":"count"},"set":{"b":3}}. """ +
                         """In a box, "then" is the white wire to what comes next, "from" the wires into inputs, and "set" typed values.""", Access = CommandAccess.Read)]
public sealed class ScriptCheck(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IFlowPlayer? player = null) : ScriptCommand<ScriptCheck.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var path = ScriptFiles.PathFor(arguments.Script);
        var problems = Runner.Check(path);
        var canRun = !problems.Any(problem => problem.IsError);
        return Answer(new { Script = path, CanRun = canRun, Problems = problems },
            string.Join('\n', [$"{path} {(canRun ? "can run." : "cannot run.")}", .. problems.Select(problem => $"  {TextOf(problem)}")]));
    }

    public sealed class Arguments
    {
        [Parameter("The script: \"life\" is scripts/life.script.")]
        public required string Script { get; init; }
    }
}

[Command("script-start", "Starts a script on the open level. It plays beside the window. Everything it does is one undo step of yours when it ends. Several can play at once.", Access = CommandAccess.Write)]
public sealed class ScriptStart(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IFlowPlayer? player = null) : ScriptCommand<ScriptStart.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(Runner.Start(Session, new FlowStart
        {
            Path = ScriptFiles.PathFor(arguments.Script), Settings = Read(arguments.Settings), Name = arguments.Name, Seed = arguments.Seed, Speed = arguments.Speed, Ticks = arguments.Ticks, Until = arguments.Until,
            KeepOnError = arguments.KeepOnError
        }));
    }

    private static PropertyMap Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return PropertyMap.Empty;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.EnumerateObject().Aggregate(PropertyMap.Empty, (map, setting) => map.With(setting.Name, setting.Value.GetRawText()));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw new LevelEditException("invalid_json", $"The settings cannot be read: {exception.Message}", "They are an object such as {\"Catch\":0.5}.");
        }
    }

    public sealed class Arguments
    {
        [Parameter("The script: \"life\" is scripts/life.script.")]
        public required string Script { get; init; }

        [Parameter("What to call it, so that you can say which one you mean when several play. Left out, it is the name of the file, with a number when that is taken.")]
        public string? Name { get; init; }

        [Parameter("Values for its settings, such as {\"Catch\":0.5}. The others have their defaults.", Json = true)]
        public string? Settings { get; init; }

        [Parameter("Decides everything that is left to chance. The same seed on the same level gives the same result.")]
        public long Seed { get; init; }

        [Parameter("1 is the speed of the clock, 0 as fast as possible.", Minimum = 0, Maximum = 1000000)]
        public double Speed { get; init; } = 1;

        [Parameter("Pause after this many moments in which something happens. 0 starts paused.", Minimum = 0)]
        public int? Ticks { get; init; }

        [Parameter("End after this many seconds of the time in the script.", Minimum = 0)]
        public double? Until { get; init; }

        [Parameter("What to do when a box fails: keep what was made until then, or put the level back.")]
        public bool KeepOnError { get; init; }
    }
}

[Command("script-step", "Runs a few moments of the script and pauses it.", Access = CommandAccess.Write)]
public sealed class ScriptStep(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IFlowPlayer? player = null) : ScriptCommand<ScriptStep.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(Player.Step(Playing(arguments.Name), arguments.Ticks));
    }

    public sealed class Arguments
    {
        [Parameter("How many moments in which something happens.", Minimum = 1)]
        public int Ticks { get; init; } = 1;

        [Parameter("Which one, by the name that script-status shows. Left out, the only one that is running.")]
        public string? Name { get; init; }
    }
}

[Command("script-pause", "Pauses the script after the moment it is in.", Access = CommandAccess.Write)]
public sealed class ScriptPause(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IFlowPlayer? player = null) : ScriptCommand<ScriptPause.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(arguments.Name, arguments.All, Player.Pause);
    }

    public sealed class Arguments
    {
        [Parameter("Which one, by the name that script-status shows. Left out, the only one that is running.")]
        public string? Name { get; init; }

        [Parameter("All of them in one go, instead of one.")]
        public bool All { get; init; }
    }
}

[Command("script-play", "Lets a paused script go on, or changes its speed.", Access = CommandAccess.Write)]
public sealed class ScriptPlay(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IFlowPlayer? player = null) : ScriptCommand<ScriptPlay.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(arguments.Name, arguments.All, run => Player.Play(run, arguments.Speed));
    }

    public sealed class Arguments
    {
        [Parameter("1 is the speed of the clock, 0 as fast as possible. Left out, it stays as it is.", Minimum = 0, Maximum = 1000000)]
        public double? Speed { get; init; }

        [Parameter("Which one, by the name that script-status shows. Left out, the only one that is running.")]
        public string? Name { get; init; }

        [Parameter("All of them in one go, instead of one.")]
        public bool All { get; init; }
    }
}

[Command("script-change", "Reads the file of the running script again. The new rules count from the next moment, and everything else stays: the variables, the cells, the objects, the time. " +
                          "If the file has errors, the script goes on with the old rules and the answer says what is wrong.", Access = CommandAccess.Write)]
public sealed class ScriptChange(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IFlowPlayer? player = null) : ScriptCommand<ScriptChange.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(arguments.Name, arguments.All, run => Runner.Change(run), true);
    }

    public sealed class Arguments
    {
        [Parameter("Which one, by the name that script-status shows. Left out, the only one that is running.")]
        public string? Name { get; init; }

        [Parameter("All of them in one go, instead of one.")]
        public bool All { get; init; }
    }
}

[Command("script-restart", "Puts the level back to how it was before the script and starts again with the file as it is now.", Access = CommandAccess.Write)]
public sealed class ScriptRestart(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IFlowPlayer? player = null) : ScriptCommand<ScriptRestart.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(arguments.Name, arguments.All, run => Player.Restart(run, arguments.Seed), true);
    }

    public sealed class Arguments
    {
        [Parameter("Another seed. Left out, it stays the same one.")]
        public long? Seed { get; init; }

        [Parameter("Which one, by the name that script-status shows. Left out, the only one that is running.")]
        public string? Name { get; init; }

        [Parameter("All of them in one go, instead of one.")]
        public bool All { get; init; }
    }
}

[Command("script-stop", "Ends the script. What it did stays in the level as one undo step.", Access = CommandAccess.Write)]
public sealed class ScriptStop(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IFlowPlayer? player = null) : ScriptCommand<ScriptStop.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(arguments.Name, arguments.All, run => Player.Stop(run, !arguments.Undo));
    }

    public sealed class Arguments
    {
        [Parameter("Put the level back to how it was before instead.")]
        public bool Undo { get; init; }

        [Parameter("Which one, by the name that script-status shows. Left out, the only one that is running.")]
        public string? Name { get; init; }

        [Parameter("All of them in one go, instead of one.")]
        public bool All { get; init; }
    }
}

[Command("script-status", "Shows how the scripts of the open level are doing, and what their variables are now.", Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)] // It may wait, and the main thread has to show meanwhile what happens.
public sealed class ScriptStatus(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IFlowPlayer? player = null) : ScriptCommand<ScriptStatus.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return arguments.Wait > 0 ? Answer(Player.Wait(Playing(arguments.Name), TimeSpan.FromSeconds(arguments.Wait))) : AnswerAll(arguments.Name);
    }

    public sealed class Arguments
    {
        [Parameter("Wait up to this many seconds until the script is paused or has ended.", Minimum = 0, Maximum = 600)]
        public double Wait { get; init; }

        [Parameter("Which one, by the name that script-status shows. Left out, all of them. To wait, one is needed when several play.")]
        public string? Name { get; init; }
    }
}
