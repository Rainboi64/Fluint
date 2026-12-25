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
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Commands;

[Command("script-boxes", "Lists the boxes that a script can be built of, with their inputs and outputs. \"get:Name\", \"set:Name\" and \"increase:Name\" for variables and \"call:Name\" for functions " +
                         "of the script itself are not in the list. A script is a text file that file-write makes. See script-check.", Access = CommandAccess.Read)]
public sealed class ScriptBoxes(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null) : ScriptCommand<ScriptBoxes.Arguments>(workspace, runner, player)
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
public sealed class ScriptCheck(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null) : ScriptCommand<ScriptCheck.Arguments>(workspace, runner, player)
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
public sealed class ScriptStart(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null) : ScriptCommand<ScriptStart.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Answer(Runner.Start(Session, new RunStart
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
public sealed class ScriptStep(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null) : ScriptCommand<ScriptStep.Arguments>(workspace, runner, player)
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
public sealed class ScriptPause(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null) : ScriptCommand<ScriptPause.Arguments>(workspace, runner, player)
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
public sealed class ScriptPlay(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null) : ScriptCommand<ScriptPlay.Arguments>(workspace, runner, player)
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
public sealed class ScriptChange(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null) : ScriptCommand<ScriptChange.Arguments>(workspace, runner, player)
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
public sealed class ScriptRestart(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null) : ScriptCommand<ScriptRestart.Arguments>(workspace, runner, player)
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
public sealed class ScriptStop(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null) : ScriptCommand<ScriptStop.Arguments>(workspace, runner, player)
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
public sealed class ScriptStatus(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null) : ScriptCommand<ScriptStatus.Arguments>(workspace, runner, player)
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

[Command("script-objects", "Lists the scripts that are on objects of the open level and in its copies of prefabs, in the order in which they run, with their settings and what is wrong with them. " +
                           "While the level plays (machine-play, machine-run) also what their variables are now. add_script, set_script, remove_script and set_copy_settings of level-edit change them.", Access = CommandAccess.Read)]
public sealed class ScriptObjects(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null, ILevelScripts? scripts = null) : ScriptCommand<ScriptObjects.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var all = (scripts ?? throw Missing(nameof(ILevelScripts))).Inspect(Level).Actors;
        var found = all.Where(actor => actor.Name.Contains(arguments.Name, StringComparison.OrdinalIgnoreCase) || actor.Script.Contains(arguments.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var text = new StringBuilder($"{found.Count} scripts on objects.");
        foreach (var actor in found.Take(arguments.Most))
        {
            text.Append($"\n{actor.Name}: {actor.Script}");
            foreach (var (name, value) in actor.Settings)
            {
                text.Append($" {name}={value}");
            }

            foreach (var problem in actor.Problems)
            {
                text.Append("\n  ").Append(TextOf(problem));
            }

            if (actor.Variables.Count > 0)
            {
                text.Append("\n  ").Append(string.Join(", ", actor.Variables.Select(variable => $"{variable.Name} {variable.Value}")));
            }
        }

        if (found.Count > arguments.Most)
        {
            text.Append($"\nand {found.Count - arguments.Most} more");
        }

        return Answer(new { found.Count, Scripts = found.Take(arguments.Most) }, text.ToString());
    }

    public sealed class Arguments
    {
        [Parameter("Only those with this in the name of the object or of the script.")]
        public string Name { get; init; } = "";

        [Parameter("At most this many.", Minimum = 1, Maximum = 10000)]
        public int Most { get; init; } = 50;
    }
}

[Command("script-values", "Lists the values that scripts share by name in the open level, with every script that reads, sets or adds to each of them. Those that several scripts have are where they meet. " +
                          "Also says what does not fit together, and while the level plays what they are now. set_value, set_grid and remove_value of level-edit change them; an object's own variables are in script-objects.", Access = CommandAccess.Read)]
public sealed class ScriptValues(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null, ILevelScripts? scripts = null) : ScriptCommand<ScriptValues.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var level = scripts ?? throw Missing(nameof(ILevelScripts));
        var grids = level.GridsOf(Level);
        var values = level.ValuesOf(Level).Where(value => value.Value.Name.Contains(arguments.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var text = new StringBuilder($"{values.Count} shared values.");
        foreach (var report in values)
        {
            var value = report.Value;
            text.Append($"\n{value.Name}: {value.Type}{(value.Grid.Length == 0 ? "" : $" in every cell of {value.Grid}")}");
            text.Append(value.Default == null ? "" : $", starts with {value.Default}").Append(value.Min is { } min ? FormattableString.Invariant($", at least {min}") : "").Append(value.Max is { } max ? FormattableString.Invariant($", at most {max}") : "");
            text.Append(report.IsInLevel ? "" : ", brought by a script").Append(report.Now == null ? "" : $", now {report.Now}").Append(report.Cells == 0 ? "" : $", something in {report.Cells} cells");
            foreach (var who in report.Users.GroupBy(user => (user.Script, user.Reads, user.Sets, user.Adds)))
            {
                var names = who.Select(user => user.Name).Distinct().ToList();
                string[] does = [.. new[] { who.Key.Reads ? "reads" : "", who.Key.Sets ? "sets" : "", who.Key.Adds ? "adds" : "" }.Where(word => word.Length > 0)];
                text.Append($"\n  {who.Key.Script} {(does.Length == 0 ? "names it only" : string.Join(", ", does))}: {string.Join(", ", names.Take(5))}{(names.Count > 5 ? $" and {names.Count - 5} more" : "")}");
            }

            foreach (var problem in report.Problems)
            {
                text.Append("\n  ").Append(TextOf(problem));
            }
        }

        foreach (var grid in grids)
        {
            text.Append(FormattableString.Invariant($"\ngrid {grid.Name}: {grid.East} x {grid.Up} x {grid.South} cells of {grid.Cell} m from {grid.At.X}, {grid.At.Y}, {grid.At.Z}"));
        }

        return Answer(new { Values = values, Grids = grids }, text.ToString());
    }

    public sealed class Arguments
    {
        [Parameter("Only those with this in their name.")]
        public string Name { get; init; } = "";
    }
}

[Command("script-tell", "Says something to scripts, as the box \"tell\" does: their event \"told\" happens. While the level plays, the scripts on its objects hear it, and so do those that script-start has started.", Access = CommandAccess.Write)]
public sealed class ScriptTell(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null, ILevelScripts? scripts = null) : ScriptCommand<ScriptTell.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var (level, signal) = (Level, new ScriptSignal(ScriptSignal.Told) { Text = arguments.Message, Number = arguments.Number });
        var plays = level.Motion.State != MotionState.Stopped && scripts != null;
        var runs = arguments.To == null ? Player.Tell(Playing(null), signal) : 0;
        if (!plays && (runs == 0 || arguments.To != null))
        {
            throw new LevelEditException("nobody_listens", "Nobody listens: the level does not play, and no script that was started has the event \"told\".", "Use machine-play or script-start first.");
        }

        if (plays)
        {
            scripts!.Tell(level, signal, arguments.To == null ? null : Object(level, arguments.To));
        }

        return Answer(new { Runs = runs, Plays = plays }, $"Said \"{arguments.Message}\"{(arguments.To == null ? "" : $" to {arguments.To}")}.");
    }

    private static StableId Object(LevelDocument level, string reference)
    {
        var named = level.FindByName(reference);
        return named.Count == 1 ? level.IdOf(named[0])
            : named.Count == 0 && StableId.TryParse(reference, out var id) && level.Registry.TryGetEntity(id, out _) ? id
            : throw new LevelEditException("unknown_object", $"There {(named.Count == 0 ? "is no object" : $"are {named.Count} objects")} with the name \"{reference}\".");
    }

    public sealed class Arguments
    {
        [Parameter("What to say, such as \"open\".")]
        public required string Message { get; init; }

        [Parameter("A number that goes with it.")]
        public double Number { get; init; }

        [Parameter("The name of an object, or of a copy of a prefab with everything in it. Left out, all scripts.")]
        public string? To { get; init; }
    }
}

[Command("script-from-flow", "Turns flows from before there were scripts into scripts. The old file stays beside the new one. Living things that grew from it grow from the script, with everything that was changed by hand. " +
                             "Says box by box what could not be turned over.", Access = CommandAccess.Write)]
public sealed class ScriptFromFlow(LevelWorkspace? workspace = null, IScriptRunner? runner = null, IRunPlayer? player = null, IOldFlows? flows = null, IVirtualFileSystem? project = null)
    : ScriptCommand<ScriptFromFlow.Arguments>(workspace, runner, player)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var known = flows ?? throw Missing(nameof(IOldFlows));
        if (arguments.Flow != null)
        {
            var one = known.Convert(OldFlowFiles.PathFor(arguments.Flow), Context.Caller);
            return Answer(one, TextOf(one));
        }

        var (results, failed) = (new List<OldFlowResult>(), new List<string>());
        foreach (var file in OldFlowFiles.In(project ?? throw Missing(nameof(IVirtualFileSystem))).ToList())
        {
            try
            {
                results.Add(known.Convert(file.Path, Context.Caller));
            }
            catch (LevelEditException exception)
            {
                failed.Add($"{file.Path}: {exception.Message} {exception.Hint}".TrimEnd());
            }
        }

        return Answer(new { Flows = results, NotTurnedOver = failed }, results.Count + failed.Count == 0 ? "There are no old flows in the project." : string.Join('\n', [.. results.Select(TextOf), .. failed]));
    }

    private static string TextOf(OldFlowResult result)
    {
        var text = new StringBuilder($"{result.Flow} {(result.IsNew ? "is now" : "was already turned into")} {result.Script}. The old file is still there.");
        if (result.Levels.Count > 0)
        {
            text.Append($" What grew from it grows from the script in {string.Join(", ", result.Levels)}.");
        }

        if (result.NotSaved.Count > 0)
        {
            text.Append($" Save {string.Join(", ", result.NotSaved)} to keep that.");
        }

        foreach (var problem in result.Problems)
        {
            text.Append($"\n  {(problem.Box.Length > 0 ? $"{problem.Box}: " : "")}{problem.Message}");
        }

        return text.ToString();
    }

    public sealed class Arguments
    {
        [Parameter("The flow: \"life\" is flows/life.flow. Left out, all in the project.")]
        public string? Flow { get; init; }
    }
}
