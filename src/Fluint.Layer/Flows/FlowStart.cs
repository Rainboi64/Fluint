//
// FlowStart.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Levels;

namespace Fluint.Layer.Flows;

/// <summary>What to run and how.</summary>
public sealed record FlowStart
{
    /// <summary>The script, as a path in the project. Its name is also the name of the undo step.</summary>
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

    /// <summary>What can be set from outside, as JSON by name. What is not in it has its default.</summary>
    public PropertyMap Settings
    {
        get;
        init;
    } = PropertyMap.Empty;

    /// <summary>Decides everything that is left to chance. The same script on the same level with the same seed does the same.</summary>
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

    /// <summary>End when its time is past this many seconds.</summary>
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
