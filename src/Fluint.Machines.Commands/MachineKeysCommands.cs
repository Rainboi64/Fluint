//
// MachineKeysCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Commands;

/// <summary>What the commands for keys share.</summary>
public abstract class KeysCommand<TArguments>(LevelWorkspace? workspace, IMachines? machines, ILevelRunner? runner, ILooseThings? loose, ILevelKeys? keys)
    : MachineCommand<TArguments>(workspace, machines, runner, loose) where TArguments : class
{
    protected ILevelKeys Keys => keys ?? throw new LevelEditException("not_loaded", $"This needs {nameof(ILevelKeys)}, which no loaded module provides.");

    /// <summary>What the person at the screen sees.</summary>
    protected MapState Editor => workspace!.Map;

    protected CommandResult AnswerKeys()
    {
        var (level, motion) = (Level, Level.Motion);
        var uses = motion.Taken is { } what ? Keys.KeysOf(level, what) : AllOf(level);
        var name = motion.Taken is { } taken ? NameOf(taken) : null;
        var held = string.Join(" ", motion.KeysAfter(motion.Step).Keys.Select(KeyNames.Of));
        var data = new
        {
            motion.Time, Taken = name, Held = motion.KeysAfter(motion.Step).Keys.Select(KeyNames.Of).ToArray(),
            Keys = uses.Select(use => new { Key = KeyNames.Of(use.Key.Key), Joint = level.NameOf(use.Joint), use.Key.Does, use.Key.Value, Unit = UnitOf(use) }).ToArray(),
            Pressed = motion.KeyMoments.Select(moment => new { moment.Step, Time = Math.Round(moment.Step * LevelMotion.TimeStep, 4), Taken = moment.What is { } own ? NameOf(own) : null, Keys = moment.Keys.Select(KeyNames.Of).ToArray() }).ToArray()
        };
        var list = string.Join("; ", uses.GroupBy(use => use.Key.Key).Select(group => $"{KeyNames.Of(group.Key)}: {string.Join(", ", group.Select(TextOf))}"));
        var state = name == null ? "Nothing is taken over." : $"{name} is taken over.{(held.Length > 0 ? $" Held: {held}." : "")}";
        return Answer(data, $"{state} {(list.Length > 0 ? $"Keys: {list}." : "No joint has keys; set_key in level-edit gives it some.")}");

        string TextOf(KeyUse use)
        {
            var value = string.Create(CultureInfo.InvariantCulture, $"{use.Key.Value:0.###} {UnitOf(use)}");
            return $"{level.NameOf(use.Joint)} {use.Key.Does switch { KeyDoes.Speed => "runs at", KeyDoes.Place => "goes to", _ => "is braked with" }} {value}";
        }
    }

    private static string UnitOf(KeyUse use)
    {
        return (use.Key.Does, use.Kind) switch
        {
            (KeyDoes.Speed, JointKind.Hinge) => "rpm",
            (KeyDoes.Speed, _) => "m/s",
            (KeyDoes.Place, JointKind.Hinge) => "°",
            (KeyDoes.Place, _) => "m",
            (_, JointKind.Hinge) => "N·m",
            _ => "N"
        };
    }

    private static List<KeyUse> AllOf(LevelDocument level)
    {
        var all = new List<KeyUse>();
        foreach (var row in level.Registry.View<JointKeys>())
        {
            var entity = row.Entity;
            if (level.Registry.TryGet<Joint>(entity, out var joint))
            {
                all.AddRange(row.Item1.Items.Select(key => new KeyUse(entity, joint.Kind, key)));
            }
        }

        return [.. all.OrderBy(use => level.IdOf(use.Joint))];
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

[Command("machine-keys", "Tells which keys move which joints, what is taken over with the keyboard, which keys are held, and what was pressed in this run and when. set_key in level-edit gives joints keys.", Access = CommandAccess.Read)]
public sealed class MachineKeys(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, ILevelKeys? keys = null) : KeysCommand<NoArguments>(workspace, machines, runner, loose, keys)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        return AnswerKeys();
    }
}

[Command("machine-take", "Takes an object over with the keyboard while the level runs, so that machine-press moves the joints of its machine that have keys, and scripts on it hear them. Without an object it is given back. " +
                         "One thing at a time: whoever drives something at the screen loses it. map-follow lets the view go along.", Access = CommandAccess.Write)]
public sealed class MachineTake(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, ILevelKeys? keys = null) : KeysCommand<MachineTake.Arguments>(workspace, machines, runner, loose, keys)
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

[Command("machine-press", "Holds keys for some time on the level's own clock, for what machine-take has taken over. It plans them: time goes on with machine-play or machine-run, and several calls can plan a whole drive. " +
                          "The same keys at the same times always give the same result. Without --for they are held until the next machine-press without --for, which forgets what was planned.", Access = CommandAccess.Write)]
public sealed class MachinePress(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, ILevelKeys? keys = null) : KeysCommand<MachinePress.Arguments>(workspace, machines, runner, loose, keys)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Runner.Follow(Level);
        var held = new List<Key>();
        foreach (var name in arguments.Keys ?? [])
        {
            if (!KeyNames.TryParse(name, out var key) || !JointKey.IsFree(key))
            {
                throw new LevelEditException("unknown_key", $"No level can have the key \"{name}\".", "For example W, Space, Up, 1 or Shift.");
            }

            held.Add(key);
        }

        if (Level.Motion.Taken == null)
        {
            throw new LevelEditException("nothing_taken", "Nothing is taken over, so nobody would hear a key.", "machine-take names what.");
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
                       "The keyboard of the person stays with the editor; machine-take and machine-press drive.", Access = CommandAccess.Write)]
public sealed class MapFollowCommand(LevelWorkspace? workspace = null, IMachines? machines = null, ILevelRunner? runner = null, ILooseThings? loose = null, ILevelKeys? keys = null) : KeysCommand<MapFollowCommand.Arguments>(workspace, machines, runner, loose, keys)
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
