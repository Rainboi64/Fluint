//
// IRunPlayer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Properties;

namespace Fluint.Layer.Playing;

/// <summary>
///     Plays something on a level: its thread, its pace, pausing, stopping in the middle, showing what happens, and the one undo
///     step at the end. What is played is an <see cref="IPlaySource" />.
/// </summary>
/// <remarks>
///     <para>
///         <b>What a run does to the level.</b> It works on a copy that is taken at the start, on threads of its own.
///         While it plays, what has changed is shown in the level a few times a second as the edits of a session of its own.
///         At the end these are taken back and the result is made at once as <b>one undo step</b> of whoever started it,
///         all of it through <see cref="ILevelEditor" />. An object that somebody else changed in the meantime stays as they
///         left it, and the status says so.
///     </para>
///     <para>
///         <b>Several at once.</b> Any number of runs can play on a level, also the same script twice. They have names, see <see cref="RunTarget" />. All of
///         them live in the same world and on the same clock. In a moment in which several of them do something, all see how it was before, and what they
///         changed is carried out in the order in which they were started. When two change the same thing, the later one counts. What each has done stays
///         apart: every one becomes its own undo step, and one that is stopped and taken back leaves what the others did.
///     </para>
///     <para>
///         <b>Threads.</b> Every member can be called from any thread, except that <see cref="Start" />,
///         <see cref="Stop" /> and <see cref="Restart" /> read and change the level and therefore belong on the main thread. When no main loop is running,
///         the level is brought up to date inside of these calls.
///     </para>
///     <para>After a run ended, its status stays as long as others go on, and until the next start after that.</para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IRunPlayer : IModule
{
    /// <param name="session">Who starts it.</param>
    /// <param name="start">How.</param>
    /// <param name="source">What to play.</param>
    /// <exception cref="LevelEditException">It has errors, or another run has the name.</exception>
    RunStatus Start(LevelSession session, RunStart start, IPlaySource source);

    /// <summary>What a run plays, or null when there is none.</summary>
    IPlaySource? SourceOf(RunTarget run);

    /// <summary>Runs some ticks and pauses. Returns at once; see <see cref="Wait" />.</summary>
    RunStatus Step(RunTarget run, int ticks);

    RunStatus Pause(RunTarget run);

    /// <param name="run">Which run.</param>
    /// <param name="speed">Another speed, or null to keep it. See <see cref="RunStart.Speed" />.</param>
    RunStatus Play(RunTarget run, double? speed = null);

    /// <summary>Ends the run. Works within a moment, also when a box hangs.</summary>
    /// <param name="run">Which run.</param>
    /// <param name="keep">False puts the level back to how it was before.</param>
    RunStatus Stop(RunTarget run, bool keep = true);

    /// <summary>Tells runs that something has happened. Their events for it happen in the next moment, see <see cref="ScriptWhen.Signal" />.</summary>
    /// <param name="runs">Which ones. Without a name, all that go on.</param>
    /// <param name="signal">What has happened.</param>
    /// <returns>How many of them listen to anything.</returns>
    int Tell(RunTarget runs, ScriptSignal signal);

    /// <summary>Gives the run new rules, from the next tick on.</summary>
    /// <param name="run">Which run.</param>
    /// <param name="read">Gets the new ones. When it throws a <see cref="LevelEditException" />, that is what is wrong with them.</param>
    RunStatus Change(RunTarget run, Func<IPlaySource> read);

    /// <summary>
    ///     Puts the level back to how it was before the run and starts again with the rules of now. A run that
    ///     has ended can be restarted as long as its undo step is the newest one of whoever started it.
    /// </summary>
    /// <param name="target">Which run.</param>
    /// <param name="seed">Another seed, or null for the same one.</param>
    RunStatus Restart(RunTarget run, long? seed = null);

    /// <summary>How a run is doing, or null when there is none.</summary>
    RunStatus? GetStatus(RunTarget run);

    /// <summary>All runs of a level in the order in which they were started, which is also the order in which their changes count. Those that have ended are in it until the next start.</summary>
    IReadOnlyList<RunStatus> GetAll(RunTarget runs);

    /// <summary>Does the same to all of them in one go: nothing moves in between, so those that go on together stay together.</summary>
    /// <param name="runs">Which level, and only which kind.</param>
    /// <param name="action">For example <see cref="Play" />. It is called for one after the other.</param>
    /// <param name="withEnded">Whether also for those that have ended.</param>
    IReadOnlyList<RunStatus> All(RunTarget runs, Func<RunTarget, RunStatus> action, bool withEnded = false);

    /// <summary>Waits until the run is paused or has ended, but not longer than this. Not for the main thread.</summary>
    RunStatus Wait(RunTarget run, TimeSpan patience);

    /// <summary>A copy of a layer of the grid of a run that is paused or ended: a value for each cell, in the order of <see cref="CellGridInfo" />.</summary>
    double[] ReadGrid(RunTarget run, string layer);

    /// <summary>Ends all runs of an engine that goes away, keeps what they have made, and forgets them.</summary>
    /// <param name="owner">See <see cref="IPlaySource.Owner" />.</param>
    void End(IModule owner);
}

/// <summary>Which run is meant.</summary>
/// <param name="Level">On which level.</param>
/// <param name="Name">
///     See <see cref="RunStart.Name" />. Null means the only one that is going on, or the last one when all have ended. When there are several, that is an
///     error which names them.
/// </param>
/// <param name="Kind">Only those of this <see cref="IPlaySource.Kind" />, or null for all.</param>
public readonly record struct RunTarget(LevelDocument Level, string? Name = null, string? Kind = null)
{
    public static implicit operator RunTarget(LevelDocument level)
    {
        return new RunTarget(level);
    }
}

/// <summary>
///     Something that can be played, as it was read: the document and the others inside of it. It never changes, and it holds
///     nothing of the modules whose boxes are in it, so it stays when they are replaced.
/// </summary>
public interface IPlaySource
{
    /// <summary>The word for it in messages, which is also the beginning of its commands: <c>script</c>.</summary>
    string Kind
    {
        get;
    }

    string Path
    {
        get;
    }

    /// <summary>What its undo step is called.</summary>
    string Label
    {
        get;
    }

    /// <summary>Whether it came from somewhere else than its file.</summary>
    bool IsUnsaved
    {
        get;
    }

    CellGridInfo? Grid
    {
        get;
    }

    /// <summary>The prefabs that it may make copies of. They are read before it begins, because it runs on another thread than files and levels.</summary>
    IReadOnlyList<string> Prefabs => [];

    /// <summary>The engine it belongs to. When that goes, the run ends.</summary>
    IModule Owner
    {
        get;
    }

    /// <summary>Makes it ready to run, with the boxes there are now.</summary>
    /// <param name="limits">What it may use.</param>
    /// <param name="problems">Everything that is wrong with it.</param>
    /// <returns>Null when there is an error.</returns>
    IPlayProgram? Prepare(RunLimits limits, out IReadOnlyList<ScriptProblem> problems);

    /// <summary>The same from its files as they are now. When it is not saved, only those inside of it are read again.</summary>
    /// <exception cref="LevelEditException">A file cannot be read.</exception>
    IPlaySource Reload();

    IPlaySimulation Simulate(SimulationStart start);
}

/// <summary>What <see cref="IPlaySource.Prepare" /> made. It may hold code of modules, so it is let go when one is replaced.</summary>
public interface IPlayProgram;

/// <param name="World">The objects.</param>
/// <param name="Grid">The cells, or null.</param>
/// <param name="Seed">The start of all chance.</param>
/// <param name="Settings">See <see cref="RunStart.Settings" />.</param>
/// <param name="Limits">What it may use.</param>
/// <param name="Cores">How many cores it may use. They never change the result.</param>
/// <param name="Stopping">Set when it has to end in the middle.</param>
public sealed record SimulationStart(IPlayWorld World, ICellGridStore? Grid, ulong Seed, PropertyMap Settings, RunLimits Limits, int Cores, CancellationToken Stopping);

/// <summary>Something in motion: how one moment follows from the one before. Used by one thread at a time.</summary>
public interface IPlaySimulation
{
    ICellGridStore? Grid
    {
        get;
        set;
    }

    /// <summary>Whether it has something to run.</summary>
    bool IsReady
    {
        get;
    }

    /// <summary>The next moment in which something happens, as in <see cref="PlayTime" />, or null when nothing ever will.</summary>
    long? Next
    {
        get;
    }

    /// <summary>The moment that is calculated, or was last.</summary>
    long Now
    {
        get;
    }

    long Ticks
    {
        get;
    }

    /// <summary>How many things wait for a later moment.</summary>
    long WaitingThings
    {
        get;
    }

    /// <summary>A box that is running right now, or null. For a message when one does not come back.</summary>
    string? Running
    {
        get;
    }

    /// <summary>Goes on by other rules. Everything that belongs to the run stays.</summary>
    /// <param name="program">The new ones, or null to let go of the old ones for a while.</param>
    void Use(IPlayProgram? program);

    /// <summary>
    ///     Calculates the next moment from how everything is. Nobody else can see anything of it yet, because others may be calculating the same moment.
    ///     When this throws, everything is as it was.
    /// </summary>
    void Calculate();

    /// <summary>Carries out what was calculated. When this throws, everything is as it was after the moment before.</summary>
    void Finish();

    /// <summary>Whether something from outside can make it go on, so that it is not over when <see cref="Next" /> is null.</summary>
    bool IsListening => false;

    /// <summary>Something has happened. Nothing is being calculated now.</summary>
    void Tell(ScriptSignal signal)
    {
    }

    /// <summary>Whether something is left to do in the same moment, now that all have finished it. Then <see cref="Calculate" /> comes again.</summary>
    bool HasMore => false;

    /// <summary>Calculates and finishes the next moment. For one that has the world for itself.</summary>
    void Tick()
    {
        do
        {
            Calculate();
            Finish();
        } while (HasMore);
    }

    string Fingerprint();

    IReadOnlyList<BoxStatus> Boxes()
    {
        return [];
    }

    /// <param name="isStill">Whether nothing is being calculated, so that everything can be looked at.</param>
    IReadOnlyList<VariableStatus> Variables(bool isStill)
    {
        return [];
    }
}

/// <summary>A simulation that grows a living thing. It is over when <see cref="IPlaySimulation.Next" /> is null.</summary>
public interface IGrowingSimulation : IPlaySimulation
{
    /// <summary>What has grown, in an order that does not depend on the number of cores.</summary>
    IReadOnlyList<GrownPiece> Pieces
    {
        get;
    }

    /// <summary>What boxes wanted to know about what it grows on.</summary>
    IEnumerable<SurfaceQuestion> Asked
    {
        get;
    }

    /// <summary>The box that most of what waits comes from, or null.</summary>
    string? Fullest
    {
        get;
    }
}

/// <param name="Box">The box that made it.</param>
/// <param name="Form">Where it is, how large, and its name.</param>
/// <param name="Prefab">A prefab to put there, or empty.</param>
/// <param name="Material">The material of a box, or empty.</param>
public readonly record struct GrownPiece(string Box, SpaceForm Form, string Prefab, string Material);

/// <summary>The objects of a level while something plays. Everybody reads them at once; they change between two moments.</summary>
public interface IPlayWorld
{
    /// <summary>The number of objects there are.</summary>
    int Alive
    {
        get;
    }

    WorldObject? Find(int id);

    /// <summary>The number of an object by its name, or -1.</summary>
    int Find(string name);

    /// <summary>The number of something that somebody has pointed at, or -1. From then on it is known, also when it is no thing in space. Not while anybody calculates.</summary>
    /// <param name="id">Which one it was, in the level or in the prefab that it is seen from.</param>
    /// <param name="name">What it was called. For a script that is used somewhere else, where nothing has the id.</param>
    /// <param name="isExact">Whether it is this very one. Otherwise, for somebody who was copied together with it, it is the one that came along.</param>
    int Point(StableId id, string name, bool isExact = false)
    {
        return Find(name);
    }

    /// <param name="bounds">Where to look. An object that only touches is not in it.</param>
    /// <param name="except">An object to leave out, or -1.</param>
    /// <param name="found">Gets the numbers in a fixed order, or null to only ask whether there is any.</param>
    bool FindIn(in LevelBounds bounds, int except, List<int>? found);

    /// <summary>The numbers of all objects, from the lowest up.</summary>
    IReadOnlyList<int> All();

    /// <summary>Works out what the requests of a moment lead to. Nothing is changed yet, so a limit that is reached leaves nothing half done.</summary>
    /// <param name="requests">In an order that does not depend on the number of cores.</param>
    /// <param name="seed">Decides when two want something different.</param>
    /// <param name="limits">How many made objects and loose pieces there may be.</param>
    /// <returns>Carries it out.</returns>
    /// <exception cref="ScriptException">There would be too many.</exception>
    Action Decide(IReadOnlyList<WorldRequest> requests, ulong seed, RunLimits limits);

    /// <summary>The number of the object that a request of the last <see cref="Decide" /> has made, once it was carried out. -1 when it has made none.</summary>
    /// <param name="request">Its place in the list.</param>
    int MadeFor(int request);

    /// <summary>Mixes everything about the objects into a fingerprint.</summary>
    ulong AddTo(ulong print);
}

public enum WorldRequestKind
{
    Move,
    Remove,
    Place,

    /// <summary>What a box shows now: what it made earlier and is not in the list disappears, the same ones stay, new ones are made.</summary>
    Show,

    /// <summary>It falls and collides from now on, or no longer does.</summary>
    Loose,

    /// <summary>Something loose is pushed.</summary>
    Push,

    /// <summary>Another value of a property.</summary>
    Value
}

/// <summary>Something a box wants to change. All of them are carried out together at the end of the moment.</summary>
/// <param name="Kind">What.</param>
/// <param name="Box">Who wants it. New objects are named after it.</param>
/// <param name="Block">Which object, for all but <see cref="WorldRequestKind.Place" /> and <see cref="WorldRequestKind.Show" />.</param>
/// <param name="Pose">Where to move it.</param>
/// <param name="NeedsRoom">Only when nothing is there.</param>
/// <param name="Text">The name of the property.</param>
/// <param name="Shape">What to place.</param>
/// <param name="Shapes">What to show.</param>
public readonly record struct WorldRequest(WorldRequestKind Kind, string Box, int Block = 0, UprightPose Pose = default, bool NeedsRoom = false,
    string Text = "", WorldShape Shape = default, IReadOnlyList<WorldShape>? Shapes = null)
{
    /// <summary>For a move that can also tilt: how it is turned in the end. Null keeps the tilt and only looks at the direction.</summary>
    public Quaternion? Turn
    {
        get;
        init;
    }

    public WorldLoose Loose
    {
        get;
        init;
    }

    /// <summary>For a property: which one. Its name is <see cref="Text" /> too.</summary>
    public ItemProperty? Property
    {
        get;
        init;
    }

    /// <summary>For a property: what it should be.</summary>
    public PropertyValue Value
    {
        get;
        init;
    }

    /// <summary>For a push. All of a moment add up.</summary>
    public WorldPush? Push
    {
        get;
        init;
    }

    /// <summary>What is shown belongs together by this. Another one than <see cref="Box" /> when one box shows several things that do not know each other.</summary>
    public string Key
    {
        get => field ?? Box;
        init;
    }
}

/// <summary>A variable of what is played.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Type">Its type.</param>
/// <param name="Value">What it has now, as JSON. For one that every cell has, how many cells have something else than nothing.</param>
/// <param name="IsPerCell">Whether every cell has its own.</param>
public sealed record VariableStatus(string Name, string Type, string Value, bool IsPerCell = false);

/// <summary>What a living thing grows on, as boxes ask for it. It remembers every question, because a new answer means that it has to grow again.</summary>
public sealed class GrowthSurface(ISurface? surface, CancellationToken stopping)
{
    // By the exact numbers of the question, from all threads.
    private readonly ConcurrentDictionary<(float, float, float, float, float, float), SurfaceQuestion> _asked = [];

    /// <summary>Sorted, because threads ask in any order.</summary>
    public IEnumerable<SurfaceQuestion> Asked => _asked.OrderBy(pair => pair.Key).Select(pair => pair.Value);

    /// <param name="point">Where to look from. Finite numbers.</param>
    /// <param name="along">Zero for the nearest place, or the direction to look in.</param>
    /// <returns>Null when nothing is there. When it grows on nothing, the point itself.</returns>
    public SurfacePoint? Find(Vector3 point, Vector3 along)
    {
        if (surface == null)
        {
            return new SurfacePoint(point, along == Vector3.Zero ? new Vector3(0, 1, 0) : Vector3.Normalize(along));
        }

        // The same question twice is not only quicker this way: it is also remembered once.
        var key = (point.X, point.Y, point.Z, along.X, along.Y, along.Z);
        if (_asked.TryGetValue(key, out var known))
        {
            return known.Answer;
        }

        stopping.ThrowIfCancellationRequested();
        var answer = surface.Find(point, along);
        _asked.TryAdd(key, new SurfaceQuestion(point, along, answer));
        return answer;
    }
}
