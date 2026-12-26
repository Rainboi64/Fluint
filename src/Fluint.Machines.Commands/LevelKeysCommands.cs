//
// LevelKeysCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Scripts;

namespace Fluint.Machines.Commands;

/// <summary>What the commands for keys share.</summary>
public abstract class KeysCommand<TArguments>(LevelWorkspace? workspace, IMachines? machines, ILevelRunner? runner, ILooseThings? loose, ILevelKeys? keys, ILevelScripts? scripts)
    : MachineCommand<TArguments>(workspace, machines, runner, loose) where TArguments : class
{
    protected ILevelKeys Keys => keys ?? throw new LevelEditException("not_loaded", $"This needs {nameof(ILevelKeys)}, which no loaded module provides.");

    /// <summary>What the person at the screen sees.</summary>
    protected MapState Editor => workspace!.Map;

    protected CommandResult AnswerKeys()
    {
        var (level, motion) = (Level, Level.Motion);
        var name = motion.Taken is { } taken ? NameOf(taken) : null;
        var held = motion.KeysAfter(motion.Step).Select(KeyNames.Of).ToArray();
        var hears = motion.Taken is { } what ? (scripts?.KeysOf(level, what) ?? []).Select(KeyNames.Of).ToArray() : [];
        var listeners = scripts?.ListenersIn(level) ?? [];
        var data = new
        {
            motion.Time, Taken = name, Keys = hears, Held = held,
            Listeners = listeners.Select(one => new { Object = one.Name, one.Script, Keys = one.Keys.Select(KeyNames.Of).ToArray() }).ToArray(),
            Pressed = motion.KeyMoments.Select(moment => new
            {
                moment.Step, Time = Math.Round(moment.Step * LevelMotion.TimeStep, 4), Takes = moment.Take?.What is { } own ? NameOf(own) : null, GivesBack = moment.Take is { What: null },
                Keys = moment.Keys.Select(KeyNames.Of).ToArray()
            }).ToArray()
        };
        var state = name == null ? "Nothing is taken over." : $"{name} is taken over{(hears.Length > 0 ? $" and hears {string.Join(" ", hears)}" : ", but no script on it listens to keys")}.{(held.Length > 0 ? $" Held: {string.Join(" ", held)}." : "")}";
        return Answer(data, $"{state} {(listeners.Count > 0 ? $"Listening: {string.Join("; ", listeners.Select(one => $"{one.Name} ({one.Script}): {string.Join(" ", one.Keys.Select(KeyNames.Of))}"))}."
            : "No script listens to keys; the boxes key, key-axis and is-key-held do.")}");
    }

    private string NameOf(MotionId what)
    {
        return Level.Registry.TryGetEntity(what.Object, out var entity) ? Level.NameOf(entity) : Level.Motion.Things.FirstOrDefault(thing => thing.FallsWith == what.Thing)?.Name ?? "Something";
    }

    /// <summary>What somebody means who names an object, a part of a machine, a group around it, or what a script has made.</summary>
    protected MotionId Find(string reference)
    {
        var level = Level;
        var named = level.FindByName(reference);
        if (named.Count == 0 && level.Motion.Things.Any(thing => thing.Name == reference))
        {
            return MoverOf(reference) ?? throw new LevelEditException("does_not_move", $"{reference} does not move by itself.");
        }

        var entity = named.Count == 1 ? named[0]
            : named.Count == 0 && StableId.TryParse(reference, out var id) && level.Registry.TryGetEntity(id, out var found) ? found
            : throw new LevelEditException("unknown_object", $"There {(named.Count == 0 ? "is no object" : $"are {named.Count} objects")} with the name \"{reference}\".");
        return new MotionId(level.IdOf(MachineMembers.Of(level, entity).Parts[0]));
    }
}

[Command("level-keys", "Tells which objects have scripts that listen to keys and to which, what is taken over with the keyboard, which keys are held, and what was pressed in this run and when.", Access = CommandAccess.Read)]
public sealed class LevelKeysCommand(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, ILevelKeys? keys = null, ILevelScripts? scripts = null) : KeysCommand<NoArguments>(workspace, machines, runner, loose, keys, scripts)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        return AnswerKeys();
    }
}

[Command("level-take", "Takes an object over with the keyboard while the level runs, so that the scripts on it, on its groups and on the rest of its machine hear level-press. Without an object it is given back. " +
                         "One thing at a time: whoever drives something at the screen loses it. map-follow lets the view go along.", Access = CommandAccess.Write)]
public sealed class LevelTakeCommand(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, ILevelKeys? keys = null, ILevelScripts? scripts = null) : KeysCommand<LevelTakeCommand.Arguments>(workspace, machines, runner, loose, keys, scripts)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Runner.Follow(Level);
        if (arguments.Object is not { } name)
        {
            Keys.LetGo(Level);
            return AnswerKeys();
        }

        var what = Find(name);
        return Keys.Take(Level, what) ? AnswerKeys() : throw new LevelEditException("gone", $"{name} is not there now.");
    }

    public sealed class Arguments
    {
        [Parameter("Name or id of a block, a group or a joint of the machine, or the name of what a script has made. Left out, what was taken over is given back.")]
        public string? Object { get; init; }
    }
}

[Command("level-press", "Holds keys for some time on the level's own clock, for what level-take has taken over. It plans them: time goes on with machine-play or machine-run, and several calls can plan a whole drive. " +
                          "The same keys at the same times always give the same result. Without --for they are held until the next level-press without --for, which forgets what was planned.", Access = CommandAccess.Write)]
public sealed class LevelPressCommand(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, ILevelKeys? keys = null, ILevelScripts? scripts = null) : KeysCommand<LevelPressCommand.Arguments>(workspace, machines, runner, loose, keys, scripts)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Runner.Follow(Level);
        var held = new List<Key>();
        foreach (var name in arguments.Keys ?? [])
        {
            if (!KeyNames.TryParse(name, out var key) || !ILevelKeys.IsFree(key))
            {
                throw new LevelEditException("unknown_key", $"No level can have the key \"{name}\".", "For example W, Space, Up, 1 or Shift.");
            }

            held.Add(key);
        }

        if (Level.Motion.Taken == null)
        {
            throw new LevelEditException("nothing_taken", "Nothing is taken over, so nobody would hear a key.", "level-take names what.");
        }

        if (arguments.For is { } seconds)
        {
            Keys.Press(Level, held, arguments.After, seconds);
        }
        else if (arguments.After > 0)
        {
            throw new LevelEditException("missing_parameter", "--after needs --for: how long they are held.");
        }
        else
        {
            Keys.Press(Level, held);
        }

        return AnswerKeys();
    }

    public sealed class Arguments
    {
        [Parameter("The keys that are held together, such as W and A. None lets go of all.")]
        public string[]? Keys { get; init; }

        [Parameter("For how many seconds. They come on top of what is held then anyway.")]
        public double? For { get; init; }

        [Parameter("In how many seconds from now.", Minimum = 0)]
        public double After { get; init; }
    }
}

[Command("map-follow", "Lets a view of the person at the screen go along with an object while the level runs, from behind and around walls, or ends it. When the level stops, the view is where it was before. " +
                       "The keyboard of the person stays with the editor; level-take and level-press drive.", Access = CommandAccess.Write)]
public sealed class MapFollowCommand(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, ILevelKeys? keys = null, ILevelScripts? scripts = null) : KeysCommand<MapFollowCommand.Arguments>(workspace, machines, runner, loose, keys, scripts)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var map = Editor;
        if (!map.IsOpen)
        {
            throw new LevelEditException("no_map_editor", "No map editor is on the screen.", "Start Fluint with its window, showing the map editor.");
        }

        if (arguments.Object is not { } name)
        {
            // The editor puts the camera back when the level stops.
            map.Follow = map.Follow is { Before: not null } now ? now with { IsOver = true, TakesKeys = false, Left = map.SessionIn(now.Document).Cameras.GetValueOrDefault(now.View) } : null;
            return Answer(new { Object = (string?)null }, "No view goes along with anything.");
        }

        var view = map.FindView(arguments.View) ?? throw new LevelEditException("no_view", $"No view \"{arguments.View}\" is open.", "The command map lists them.");
        map.GoAlong(Level, Find(name), view, false);
        return Answer(new { Object = name, View = view }, $"View {view} goes along with {name}{(Level.Motion.State == MotionState.Stopped ? " as soon as the level runs" : "")}.");
    }

    public sealed class Arguments
    {
        [Parameter("Name or id of an object, or the name of what a script has made. Left out, the view stays where it is.")]
        public string? Object { get; init; }

        [Parameter("The number of a view, as the command map lists them, or a direction such as 3d or top.")]
        public string View { get; init; } = "3d";
    }
}
