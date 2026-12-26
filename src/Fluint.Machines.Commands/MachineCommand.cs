//
// MachineCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;

namespace Fluint.Machines.Commands;

/// <summary>What the machine commands share: the level they work on, and how answers and errors look.</summary>
/// <remarks>The parameters are optional because all commands are built in one go, and one that cannot be built would take the others down.</remarks>
public abstract class MachineCommand<TArguments>(LevelWorkspace? workspace, IMachines? machines, ILevelRunner? runner, ILooseThings? loose) : Command<TArguments> where TArguments : class
{
    protected IMachines Machines => machines ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IMachines)}, which no loaded module provides.");

    protected ILevelRunner Runner => runner ?? throw new LevelEditException("not_loaded", $"This needs {nameof(ILevelRunner)}, which no loaded module provides.");

    protected LevelSession Session => workspace!.SessionFor(Level, Context.Caller);

    protected LevelDocument Level => workspace?.Current ?? throw new LevelEditException("no_level", "No level is open.", "Use level-new or level-open first.");

    /// <summary>For a command on the thread of its caller. See <see cref="CommandContext.OnMain{T}" />.</summary>
    protected T OnMain<T>(IMainThreadDispatcher? dispatcher, Func<T> function)
    {
        return Context.OnMain(dispatcher, function);
    }

    public sealed override CommandResult Run(TArguments arguments)
    {
        try
        {
            return Execute(arguments);
        }
        catch (LevelEditException exception)
        {
            var error = LevelError.From(exception);
            return new CommandResult(CommandStatus.Failure, ToData(new { error }), error.Hint == null ? error.Message : $"{error.Message} {error.Hint}");
        }
    }

    protected abstract CommandResult Execute(TArguments arguments);

    protected static CommandResult Answer(object data, string message, bool isFailure = false)
    {
        return new CommandResult(isFailure ? CommandStatus.Failure : CommandStatus.Success, ToData(data), message);
    }

    /// <summary>How all machines and loose things are doing now.</summary>
    protected CommandResult Answer(string? first = null)
    {
        // Between two pictures, and where there is no window at all, nobody else keeps the time.
        Runner.Follow(Level);
        var report = Machines.Inspect(Level);
        var things = loose?.Inspect(Level);
        var air = Level.Air;
        var text = first == null ? TextOf(report, things, air) : $"{first} {TextOf(report, things, air)}";
        return Answer(new { report.State, report.Time, report.Message, report.Parts, report.Freedom, report.Joints, report.Problems, Loose = things, Air = air }, text);
    }

    /// <summary>Where an object is now.</summary>
    /// <param name="Name">Its name.</param>
    /// <param name="Center">The middle of the box around it, which has moved and turned with it, in metres.</param>
    /// <param name="Moved">How far that is from where the level says.</param>
    /// <param name="Turned">How far it is turned from where the level says, in degrees about <paramref name="About" />.</param>
    /// <param name="About">The axis of that turn.</param>
    /// <param name="Speed">Of the centre, or for a loose thing of its centre of mass, in metres per second.</param>
    /// <param name="Turning">In degrees per second about each axis. Only for loose things.</param>
    /// <param name="By">loose, joint, script, or null when nothing moves it.</param>
    /// <param name="Asleep">Whether a loose thing has come to rest.</param>
    protected sealed record Whereabouts(string Name, Vector3 Center, Vector3 Moved, double Turned, Vector3 About, Vector3 Speed, Vector3? Turning, string? By, bool? Asleep);

    /// <summary>What something that <see cref="PlaceOf(string)" /> has found moves with, or null when no hand can move it.</summary>
    protected MotionId? MoverOf(string reference)
    {
        var (level, motion) = (Level, Level.Motion);
        var named = level.FindByName(reference);
        if (named.Count == 0 && motion.Things.FirstOrDefault(thing => thing.Name == reference) is { } made)
        {
            return motion.MoverOf(made);
        }

        if (named.Count == 0 && StableId.TryParse(reference, out var id) && level.Registry.TryGetEntity(id, out var found))
        {
            named = [found];
        }

        if (named.Any(entity => motion.CopiesOf(entity).Any()))
        {
            throw new LevelEditException("many_parts", $"The copies in {reference} move by themselves.", "Name the block that is repeated. The others have no names, and only the mouse can take one of them.");
        }

        return named.SelectMany(entity => level.AllMembersOf(entity).Prepend(entity))
            .Select(entity => motion.Things.FirstOrDefault(thing => thing.Owner == entity) is { } thing ? motion.MoverOf(thing) : motion.MoverOf(entity)).FirstOrDefault(what => what != null);
    }

    protected Whereabouts PlaceOf(string reference)
    {
        var level = Level;
        var named = level.FindByName(reference);
        if (named.Count == 0 && level.Motion.Things.Where(thing => thing.Name == reference).ToList() is { Count: > 0 } made)
        {
            return made.Count == 1 ? PlaceOf(reference, made[0], null) : throw new LevelEditException("unknown_object", $"There are {made.Count} things with the name \"{reference}\".");
        }

        var entity = named.Count == 1 ? named[0]
            : named.Count == 0 && StableId.TryParse(reference, out var id) && level.Registry.TryGetEntity(id, out var found) ? found
            : throw new LevelEditException("unknown_object", $"There {(named.Count == 0 ? "is no object" : $"are {named.Count} objects")} with the name \"{reference}\".");
        if (level.Motion.IsCovered(entity) && level.Motion.Replaced().Contains(entity))
        {
            // A script has made something else of it.
            var things = level.Motion.Things.Where(thing => thing.Owner == entity).ToList();
            return things.Count switch
            {
                0 => throw new LevelEditException("gone", $"{reference} is gone. A script has taken it away.", "Stop brings it back."),
                1 => PlaceOf(level.NameOf(entity), things[0], level.BoundsOf(entity)?.Center),
                _ => throw new LevelEditException("many_parts", $"{reference} has {things.Count} parts that move by themselves.", $"Name one of them: {string.Join(", ", things.Take(8).Select(thing => thing.Name))}.")
            };
        }

        var center = (Double3)(level.BoundsOf(entity) ?? throw new LevelEditException("empty_group", $"There is nothing in {reference}.")).Center;
        var parts = level.AllMembersOf(entity).Prepend(entity).Select(level.Motion.PartOf).Distinct().ToList();
        // Of a group the marker itself is in no part, so it says nothing about the rest.
        parts = parts.Count > 1 ? [.. parts.Where(one => one != null)] : parts;
        if (parts.Count > 1)
        {
            throw new LevelEditException("many_parts", $"{reference} has {parts.Count} parts that move by themselves.", "Name one of the things in it.");
        }

        if (parts[0] is not { } part)
        {
            return new Whereabouts(level.NameOf(entity), center.ToVector3(), default, 0, default, default, null, null, null);
        }

        var (motion, now) = (part.Motion, part.Motion.Moved(center));
        var axis = new Double3(motion.X, motion.Y, motion.Z) * (motion.W < 0 ? -1 : 1);
        var turned = 2 * Math.Atan2(axis.Length, Math.Abs(motion.W)) * 180 / Math.PI;
        return new Whereabouts(level.NameOf(entity), now.ToVector3(), (now - center).ToVector3(), Math.Round(turned, 6), axis.Length > 1e-12 ? (axis / axis.Length).ToVector3() : default,
            (part.IsLoose ? part.Speed : part.IsFree ? part.SpeedOf(now) : part.SpeedAt(center)).ToVector3(),
            part.IsLoose || part.IsFree ? (part.Turning * (180 / Math.PI)).ToVector3() : null, part.IsLoose ? "loose" : part.GoesEvenly ? "script" : "joint", part.IsLoose || part.IsFree ? part.IsAsleep : null);
    }

    // A block is at rest upright and in the middle of itself, so what is new has only moved when it is an object of the level.
    private static Whereabouts PlaceOf(string name, StageThing thing, Vector3? before)
    {
        var bounds = thing.Pieces.Where(piece => !piece.IsHidden).Aggregate((LevelBounds?)null, (box, piece) => LevelBounds.Union(box, piece.Bounds()));
        var (inside, turn) = ((Double3)(bounds?.Center ?? default), thing.Pose.Rotation);
        var now = thing.Pose.ToWorld(inside);
        var axis = new Double3(turn.X, turn.Y, turn.Z) * (turn.W < 0 ? -1 : 1);
        var speed = (Double3)thing.Speed + Double3.Cross(thing.Turning, now - thing.Pose.Position);
        return new Whereabouts(name, now.ToVector3(), before is { } from ? (now - from).ToVector3() : default, Math.Round(2 * Math.Atan2(axis.Length, Math.Abs(turn.W)) * 180 / Math.PI, 6),
            axis.Length > 1e-12 ? (axis / axis.Length).ToVector3() : default, speed.ToVector3(), thing.IsLoose ? ((Double3)thing.Turning * (180 / Math.PI)).ToVector3() : null, thing.IsLoose ? "loose" : "script", thing.IsLoose ? thing.IsAsleep : null);
    }

    protected static string TextOf(Whereabouts place)
    {
        var text = string.Create(CultureInfo.InvariantCulture, $"{place.Name}: {(place.By == null ? "nothing moves it" : place.By is "joint" or "script" ? $"a {place.By} moves it{(place.Asleep == true ? ", at rest" : "")}" : place.Asleep == true ? "loose, at rest" : "loose")}, at [{place.Center.X:0.####}, {place.Center.Y:0.####}, {place.Center.Z:0.####}]");
        return place.By == null ? text : text + string.Create(CultureInfo.InvariantCulture, $", moved by [{place.Moved.X:0.####}, {place.Moved.Y:0.####}, {place.Moved.Z:0.####}], turned by {place.Turned:0.##}°, speed [{place.Speed.X:0.###}, {place.Speed.Y:0.###}, {place.Speed.Z:0.###}] m/s");
    }

    protected StableId Joint(string reference)
    {
        var named = Level.FindByName(reference);
        return named.Count == 1 ? Level.IdOf(named[0])
            : named.Count == 0 && StableId.TryParse(reference, out var id) ? id
            : throw new LevelEditException("not_a_joint", named.Count > 1 ? $"{named.Count} objects are called \"{reference}\"." : $"There is no joint \"{reference}\".",
                $"The joints are {string.Join(", ", Machines.Inspect(Level).Joints.Select(joint => joint.Name).DefaultIfEmpty("none"))}.");
    }

    protected static string TextOf(MachineReport report, LooseReport? loose, Air? air)
    {
        var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture,
            $"{(report.State == MotionState.Stopped ? "Stopped" : report.State == MotionState.Playing ? "Playing" : "Paused")} at {report.Time:0.###} s. {report.Parts} moving parts, {report.Joints.Count} joints"));
        text.Append(report.Freedom < 0 ? "." : $", {report.Freedom} independent {(report.Freedom == 1 ? "movement" : "movements")}.");
        if (report.Free > 0)
        {
            text.Append($" {report.Free} {(report.Free == 1 ? "machine is" : "machines are")} free to fall and roll{(report.State == MotionState.Stopped ? "" : $", {report.Awake} of them moving")}.");
        }

        if (loose is { Things: > 0 })
        {
            text.Append($" {loose.Things} loose {(loose.Things == 1 ? "thing" : "things")}{(report.State == MotionState.Stopped ? "" : $", {loose.Awake} of them moving")}.");
        }

        if (air is { } there)
        {
            var wind = report.State == MotionState.Stopped ? there.Wind : there.At(report.Time).Wind.ToVector3();
            text.Append(string.Create(CultureInfo.InvariantCulture, $" There is air of {there.Density:0.####} kg/m³"));
            text.Append(there.Wind == Vector3.Zero ? "." : string.Create(CultureInfo.InvariantCulture, $" with a wind of [{wind.X:0.##}, {wind.Y:0.##}, {wind.Z:0.##}] m/s{(there.Changes ? $" and gusts of {there.Gust:0.##} m/s more every {there.Every:0.##} s" : "")}."));
        }

        if (report.Message is { } message)
        {
            text.Append($" {message}");
        }

        foreach (var joint in report.Joints)
        {
            text.Append($"\n  {TextOf(joint)}");
        }

        foreach (var problem in report.Problems)
        {
            text.Append($"\nproblem: {problem.Message}");
        }

        foreach (var problem in loose?.Problems ?? [])
        {
            text.Append($"\nproblem: {problem.Message}");
        }

        return text.ToString();
    }

    protected static string TextOf(JointReading joint)
    {
        var (unit, speed) = joint.Kind == JointKind.Slider ? (" m", "m/s") : ("°", "turns/min");
        var text = $"{joint.Name}: {joint.Kind.ToString().ToLowerInvariant()}, {joint.Part} on {joint.On ?? "the level"}";
        text += joint.Value is { } value ? string.Create(CultureInfo.InvariantCulture, $", at {value:0.######}{unit}, {joint.Speed:0.####} {speed}") : "";
        text += joint.Motor is { } motor ? string.Create(CultureInfo.InvariantCulture, $", motor {motor:0.####} {speed}") : "";
        text += joint.GoesTo is { } to ? string.Create(CultureInfo.InvariantCulture, $" to {to:0.####}{unit}") : "";
        text += joint.Strongest is { } strongest ? string.Create(CultureInfo.InvariantCulture, $" with at most {strongest:0.####} {joint.ForceUnit}") : "";
        text += joint.MotorForce is { } force ? string.Create(CultureInfo.InvariantCulture, $", gives {force:0.####} {joint.ForceUnit}, most so far {joint.MostMotorForce:0.####} {joint.ForceUnit}") : "";
        text += joint.HasLetGo ? ", has let go" : joint.LetsGo is { } fast ? string.Create(CultureInfo.InvariantCulture, $", lets go above {fast:0.####} {speed}") : "";
        text += joint.Friction is { } friction ? string.Create(CultureInfo.InvariantCulture, $", friction {friction:0.####} {joint.ForceUnit}") : "";
        text += joint.SpringForce is { } spring ? string.Create(CultureInfo.InvariantCulture, $", spring {spring:0.####} {joint.ForceUnit}") : "";
        text += joint.PartsOfStep is { } parts and > LevelMotion.PartsOfStep ? string.Create(CultureInfo.InvariantCulture, $", {parts} parts in a step") : "";
        text += joint.Gap is not { } gap ? "" : gap <= 0 ? ", touches" : string.Create(CultureInfo.InvariantCulture, $", has lifted off by {gap:0.######} m");
        if (joint.Kind == JointKind.Cam)
        {
            return text + (joint.LoadInNewtons is { } push ? string.Create(CultureInfo.InvariantCulture, $", pushes with {push:0.####} N") : "");
        }

        return text + (joint.LoadInNewtons is { } load ? string.Create(CultureInfo.InvariantCulture, $", load {load:0.####} N") : "");
    }

    protected static string TextOf(IReadOnlyList<PartOverlap> overlaps)
    {
        return overlaps.Count == 0 ? "No part is inside another one."
            : string.Join('\n', overlaps.Take(20).Select(one => string.Create(CultureInfo.InvariantCulture,
                $"{one.First} and {one.Second} are inside each other: {one.Volume * 1e6:0.#} cm³ at [{one.At.X:0.##}, {one.At.Y:0.##}, {one.At.Z:0.##}]."))) + (overlaps.Count > 20 ? $"\nand {overlaps.Count - 20} more" : "");
    }

    private static JsonElement ToData(object value)
    {
        return JsonDocument.Parse(LevelJson.Serialize(value)).RootElement;
    }
}
