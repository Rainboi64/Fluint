//
// FlowStatus.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.Flows;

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
    /// <summary>The path of what is played.</summary>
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

    /// <summary>Its time, in seconds.</summary>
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

    /// <summary>What waits for a later moment.</summary>
    public long Waiting
    {
        get;
        init;
    }

    /// <summary>Objects it has made, changed and removed so far.</summary>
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

    /// <summary>How often it was changed while it ran.</summary>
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
    ///     A short text calculated from everything there is: objects, cells, variables, what waits. Two runs with the same one are
    ///     the same to the last bit. Null while it plays.
    /// </summary>
    public string? Fingerprint
    {
        get;
        init;
    }

    public IReadOnlyList<FlowBoxStatus> Boxes
    {
        get;
        init;
    } = [];

    /// <summary>What it has in its variables.</summary>
    public IReadOnlyList<FlowVariableStatus> Variables
    {
        get;
        init;
    } = [];

    public bool HasEnded => State is FlowState.Finished or FlowState.Stopped or FlowState.Failed;
}

/// <summary>What a box has cost.</summary>
/// <param name="Box">Its name.</param>
/// <param name="Milliseconds">The time all cores together spent in it since the start.</param>
public sealed record FlowBoxStatus(string Box, double Milliseconds);
