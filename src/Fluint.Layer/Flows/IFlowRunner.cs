//
// IFlowRunner.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Configuration;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Flows;

/// <summary>Checks flows and runs them on levels. The commands, and later the editor, only call this.</summary>
/// <remarks>
///     <para>
///         <b>What a run does to the level.</b> The flow works on a copy that is taken at the start, on threads of its own.
///         While it plays, what has changed is shown in the level a few times a second as the edits of a session of its own.
///         At the end these are taken back and the result is made at once as <b>one undo step</b> of whoever started the flow,
///         all of it through <see cref="ILevelEditor" />. An object that somebody else changed in the meantime stays as they
///         left it, and the status says so.
///     </para>
///     <para>
///         <b>Several at once.</b> Any number of runs can play on a level, also the same flow twice. They have names, see <see cref="FlowTarget" />. All of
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
public interface IFlowRunner : IModule
{
    /// <summary>The boxes there are now, sorted by name: those written in C# and the flows of the project.</summary>
    IReadOnlyList<FlowNodeInfo> GetNodes();

    /// <summary>Everything that is wrong with a flow. Without an error it can be started.</summary>
    /// <param name="path">Where it is in the project.</param>
    /// <exception cref="LevelEditException">It cannot be read.</exception>
    IReadOnlyList<FlowProblem> Check(string path);

    /// <summary>The same for one that is not saved.</summary>
    /// <param name="flow">The flow.</param>
    /// <param name="path">Where it will be, or null. Only to notice when it is inside of itself.</param>
    /// <param name="grow">Whether to try out one that grows living things, which can take seconds. Without it only the drawing is checked.</param>
    IReadOnlyList<FlowProblem> Check(FlowDocument flow, string? path = null, bool grow = true);

    /// <exception cref="LevelEditException">The flow has errors, or another run has the name.</exception>
    FlowStatus Start(LevelSession session, FlowStart start);

    /// <summary>Runs some ticks and pauses. Returns at once; see <see cref="Wait" />.</summary>
    FlowStatus Step(FlowTarget run, int ticks);

    FlowStatus Pause(FlowTarget run);

    /// <param name="run">Which run.</param>
    /// <param name="speed">Another speed, or null to keep it. See <see cref="FlowStart.Speed" />.</param>
    FlowStatus Play(FlowTarget run, double? speed = null);

    /// <summary>Ends the run. Works within a moment, also when a box hangs.</summary>
    /// <param name="run">Which run.</param>
    /// <param name="keep">False puts the level back to how it was before.</param>
    FlowStatus Stop(FlowTarget run, bool keep = true);

    /// <summary>Gives the run new rules, from the next tick on.</summary>
    /// <param name="run">Which run.</param>
    /// <param name="flow">The changed flow, or null to read its file again, and those of the flows inside of it.</param>
    /// <returns><see cref="FlowStatus.Rejected" /> says what is wrong if it cannot run. Then nothing has changed.</returns>
    FlowStatus Change(FlowTarget run, FlowDocument? flow = null);

    /// <summary>
    ///     Puts the level back to how it was before the run and starts again with the rules of now. A run that
    ///     has ended can be restarted as long as its undo step is the newest one of whoever started it.
    /// </summary>
    /// <param name="run">Which run.</param>
    /// <param name="seed">Another seed, or null for the same one.</param>
    FlowStatus Restart(FlowTarget run, long? seed = null);

    /// <summary>How a run is doing, or null when there is none.</summary>
    FlowStatus? GetStatus(FlowTarget run);

    /// <inheritdoc cref="IFlowPlayer.GetAll" />
    IReadOnlyList<FlowStatus> GetAll(FlowTarget runs);

    /// <inheritdoc cref="IFlowPlayer.All" />
    IReadOnlyList<FlowStatus> All(FlowTarget runs, Func<FlowTarget, FlowStatus> action, bool withEnded = false);

    /// <summary>Waits until the run is paused or has ended, but not longer than this. Not for the main thread.</summary>
    FlowStatus Wait(FlowTarget run, TimeSpan patience);

    /// <summary>A copy of a layer of the grid of a run that is paused or ended: a value for each cell, in the order of <see cref="FlowGridInfo" />.</summary>
    double[] ReadGrid(FlowTarget run, string layer);

    /// <summary>
    ///     A small picture of a layer of the grid, to look at while the flow plays. It holds nothing up: while a tick is being calculated it is
    ///     the one before, and with many cells it shows only some of them.
    /// </summary>
    /// <param name="run">Which run.</param>
    /// <param name="layer">The name of the layer.</param>
    /// <param name="most">How many points it has at most in each direction.</param>
    /// <returns>Null when there is none yet, no run, no grid or no such layer. Ask again on the next frame.</returns>
    FlowPicture? Look(FlowTarget run, string layer, int most = 48);
}

/// <summary>What to run and how.</summary>
public sealed record FlowStart
{
    /// <summary>The flow, as a path in the project. Its name is also the name of the undo step.</summary>
    public required string Path
    {
        get;
        init;
    }

    /// <summary>What the run is called, so that others can say which one they mean. Null for the name of its file, with a number when that is taken.</summary>
    public string? Name
    {
        get;
        init;
    }

    /// <summary>The flow itself, when it is not saved. Otherwise it is read from <see cref="Path" />.</summary>
    public FlowDocument? Flow
    {
        get;
        init;
    }

    /// <summary>What can be set from outside, as JSON by name. What is not in it has its default.</summary>
    public PropertyMap Settings
    {
        get;
        init;
    } = PropertyMap.Empty;

    /// <summary>Decides everything that is left to chance. The same flow on the same level with the same seed does the same.</summary>
    public long Seed
    {
        get;
        init;
    }

    /// <summary>1 plays at the speed of the clock, 2 at twice that. 0 is as fast as possible.</summary>
    public double Speed
    {
        get;
        init;
    } = 1;

    /// <summary>Pause after this many ticks. 0 starts paused.</summary>
    public int? Ticks
    {
        get;
        init;
    }

    /// <summary>End when the time in the flow is past this many seconds.</summary>
    public double? Until
    {
        get;
        init;
    }

    /// <summary>What happens when a box fails: true keeps what was made up to the last whole tick, false puts the level back.</summary>
    public bool KeepOnError
    {
        get;
        init;
    }

    /// <summary>How many cores to use. Null for the setting of the person. It never changes the result.</summary>
    public int? Cores
    {
        get;
        init;
    }

    /// <summary>What the run may use. Null for the setting of the person.</summary>
    public FlowLimits? Limits
    {
        get;
        init;
    }
}

/// <summary>What a flow may use at most, so that one from somebody else can neither freeze the program nor fill the memory.</summary>
[Configuration("Flows", "What a flow may use at most, and on how many cores.", "")]
public sealed class FlowLimits : IConfiguration
{
    /// <summary>0 uses all of them.</summary>
    public int Cores
    {
        get;
        set;
    }

    /// <summary>Things that a box can send, or get at once, in one tick.</summary>
    public int ThingsPerWire
    {
        get;
        set;
    } = 20_000_000;

    /// <summary>Things that wait for a later moment, and changes to objects in one tick.</summary>
    public int WaitingThings
    {
        get;
        set;
    } = 2_000_000;

    /// <summary>Objects that a flow has made and that still exist.</summary>
    public int MadeObjects
    {
        get;
        set;
    } = 10_000;

    /// <summary>Cells of the grid, all layers together.</summary>
    public int Cells
    {
        get;
        set;
    } = 64_000_000;

    /// <summary>How long one tick may take.</summary>
    public double SecondsPerTick
    {
        get;
        set;
    } = 10;

    /// <summary>Boxes in boxes.</summary>
    public int Depth
    {
        get;
        set;
    } = 16;

    /// <summary>Pieces of one living object.</summary>
    public int Pieces
    {
        get;
        set;
    } = 20_000;

    /// <summary>How long one living object may take to grow, on this computer.</summary>
    public double SecondsToGrow
    {
        get;
        set;
    } = 30;

    /// <summary>How long it may grow when somebody only looks whether it grows at all.</summary>
    public double SecondsToTry
    {
        get;
        set;
    } = 3;

    /// <summary>In how many steps it may grow. This is what ends a flow that goes around in a circle.</summary>
    public int StepsToGrow
    {
        get;
        set;
    } = 10_000;

    /// <summary>Boxes, those inside of boxes included.</summary>
    public int Boxes
    {
        get;
        set;
    } = 5000;

    /// <summary>Rounds of loops and calls of functions in one run of an event of a script. This is what ends a loop without end.</summary>
    public int StepsPerRun
    {
        get;
        set;
    } = 10_000_000;

    /// <summary>Functions of a script inside each other. This is what ends one that calls itself without end.</summary>
    public int Calls
    {
        get;
        set;
    } = 1000;

    /// <summary>What counts for a run: its own limits, those of the person, or the defaults. A person can write anything into the file, and with 0 or less nothing would run at all.</summary>
    public static FlowLimits For(FlowLimits? own, IConfigurationManager? configuration)
    {
        var limits = own ?? configuration?.Get<FlowLimits>() ?? new FlowLimits();
        return new FlowLimits
        {
            Cores = limits.Cores, Boxes = Math.Max(1, limits.Boxes), Cells = Math.Max(1, limits.Cells), Depth = Math.Max(1, limits.Depth),
            MadeObjects = Math.Max(0, limits.MadeObjects), SecondsPerTick = limits.SecondsPerTick > 0 ? limits.SecondsPerTick : 10,
            ThingsPerWire = Math.Max(1, limits.ThingsPerWire), WaitingThings = Math.Max(1, limits.WaitingThings),
            Pieces = Math.Max(1, limits.Pieces), SecondsToGrow = limits.SecondsToGrow > 0 ? limits.SecondsToGrow : 30, SecondsToTry = limits.SecondsToTry > 0 ? limits.SecondsToTry : 3, StepsToGrow = Math.Max(1, limits.StepsToGrow),
            StepsPerRun = Math.Max(1, limits.StepsPerRun), Calls = Math.Clamp(limits.Calls, 1, 10_000)
        };
    }

    /// <summary>How many cores a run uses.</summary>
    public int CoresFor(int? wanted)
    {
        return Math.Clamp((wanted ?? Cores) is > 0 and var cores ? cores : Environment.ProcessorCount, 1, 256);
    }
}

public enum FlowState
{
    Playing,
    Paused,

    /// <summary>It has stopped, and the level is being brought up to date.</summary>
    Ending,

    /// <summary>There was nothing more to do, or the time was over.</summary>
    Finished,
    Stopped,

    /// <summary>A box failed or a limit was reached. <see cref="FlowStatus.Problem" /> says which.</summary>
    Failed
}

/// <summary>How a run is doing.</summary>
public sealed record FlowStatus
{
    /// <summary>The path of the flow.</summary>
    public required string Flow
    {
        get;
        init;
    }

    /// <summary>What the run is called.</summary>
    public string Name
    {
        get;
        init;
    } = "";

    public required FlowState State
    {
        get;
        init;
    }

    /// <summary>Who started it.</summary>
    public required string StartedBy
    {
        get;
        init;
    }

    /// <summary>The time in the flow, in seconds.</summary>
    public required double Time
    {
        get;
        init;
    }

    /// <summary>The moments at which something happened.</summary>
    public required long Ticks
    {
        get;
        init;
    }

    public required long Seed
    {
        get;
        init;
    }

    public required double Speed
    {
        get;
        init;
    }

    /// <summary>How long the last tick took, in milliseconds.</summary>
    public double LastTick
    {
        get;
        init;
    }

    /// <summary>Things that wait for a later moment.</summary>
    public long Waiting
    {
        get;
        init;
    }

    /// <summary>Objects the flow has made, changed and removed so far.</summary>
    public int Made
    {
        get;
        init;
    }

    public int Changed
    {
        get;
        init;
    }

    public int Removed
    {
        get;
        init;
    }

    /// <summary>What went wrong, or null.</summary>
    public FlowProblem? Problem
    {
        get;
        init;
    }

    /// <summary>How often the flow was changed while it ran.</summary>
    public int Changes
    {
        get;
        init;
    }

    /// <summary>What is wrong with the last change, which was therefore not taken. Empty when all is well.</summary>
    public IReadOnlyList<FlowProblem> Rejected
    {
        get;
        init;
    } = [];

    /// <summary>What to know about the result, such as objects that somebody else changed meanwhile.</summary>
    public IReadOnlyList<string> Notes
    {
        get;
        init;
    } = [];

    /// <summary>
    ///     A short text calculated from everything the flow holds: objects, grid, things that wait. Two runs with the same one are
    ///     the same to the last bit. Null while it plays.
    /// </summary>
    public string? Fingerprint
    {
        get;
        init;
    }

    public IReadOnlyList<FlowWireStatus> Wires
    {
        get;
        init;
    } = [];

    public IReadOnlyList<FlowBoxStatus> Boxes
    {
        get;
        init;
    } = [];

    /// <summary>What a script has in its variables. Empty for a flow, which has none.</summary>
    public IReadOnlyList<FlowVariableStatus> Variables
    {
        get;
        init;
    } = [];

    public bool HasEnded => State is FlowState.Finished or FlowState.Stopped or FlowState.Failed;
}

/// <summary>What went through a wire.</summary>
/// <param name="From">For example <c>count.out</c>.</param>
/// <param name="To">For example <c>three.in</c>.</param>
/// <param name="Last">In the last tick.</param>
/// <param name="Total">Since the start.</param>
public sealed record FlowWireStatus(string From, string To, long Last, long Total)
{
    /// <summary>The number that one of the last things carried, or null when they had none. Which one is left to chance: this is only to look at.</summary>
    public double? Value
    {
        get;
        init;
    }

    /// <summary>
    ///     The first few spaces that went through, to draw what the box before it does, or null when there were none. Only a flow that grows
    ///     something keeps them. Which ones is left to chance when several cores send.
    /// </summary>
    public IReadOnlyList<SpaceForm>? Forms
    {
        get;
        init;
    }
}

/// <summary>A layer of a grid from above, made smaller.</summary>
/// <param name="Width">Points from west to east.</param>
/// <param name="Height">Points from north to south.</param>
/// <param name="Values">Row by row, the largest that was found under each point.</param>
/// <param name="Ticks">After how many ticks it was made.</param>
public sealed record FlowPicture(int Width, int Height, double[] Values, long Ticks);

/// <summary>What a box has cost.</summary>
/// <param name="Box">Its name.</param>
/// <param name="Milliseconds">The time all cores together spent in it since the start.</param>
public sealed record FlowBoxStatus(string Box, double Milliseconds);
