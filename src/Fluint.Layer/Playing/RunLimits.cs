//
// RunLimits.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Configuration;

namespace Fluint.Layer.Playing;

/// <summary>What a script may use at most, so that one from somebody else can neither freeze the program nor fill the memory.</summary>
[Configuration("Scripts", "What a script may use at most, and on how many cores.", "", FormerName = "FlowLimits")]
public sealed class RunLimits : IConfiguration
{
    /// <summary>Where a limit can be changed, for messages.</summary>
    public const string Hint = "The limit is in the settings of scripts.";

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

    /// <summary>Objects that a run has made and that still exist.</summary>
    public int MadeObjects
    {
        get;
        set;
    } = 10_000;

    /// <summary>Pieces that scripts have made loose in a level that plays and that still exist, whether or not they lie still.</summary>
    public int LoosePieces
    {
        get;
        set;
    } = 3_000;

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

    /// <summary>In how many steps it may grow. This is what ends a script that goes around in a circle.</summary>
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
    public static RunLimits For(RunLimits? own, IConfigurationManager? configuration)
    {
        var limits = own ?? configuration?.Get<RunLimits>() ?? new RunLimits();
        return new RunLimits
        {
            Cores = limits.Cores, Boxes = Math.Max(1, limits.Boxes), Cells = Math.Max(1, limits.Cells), Depth = Math.Max(1, limits.Depth),
            MadeObjects = Math.Max(0, limits.MadeObjects), LoosePieces = Math.Max(0, limits.LoosePieces), SecondsPerTick = limits.SecondsPerTick > 0 ? limits.SecondsPerTick : 10,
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
