//
// ScriptSignal.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Levels;

namespace Fluint.Layer.Scripts;

/// <summary>Something that has happened and that events can wait for: a message, a touch, the brush. See <see cref="ScriptWhen.Signal" />.</summary>
/// <remarks>
///     What is told in one moment arrives in the next, for all in the same order. Whoever has news from outside, such as the brush or the module that
///     lets things fall, gives it to <see cref="ILevelScripts.Tell" />.
/// </remarks>
/// <param name="Kind">Which events it is for, as in <see cref="ScriptEventAttribute.On" />: one of the names below, or that of another module.</param>
public sealed record ScriptSignal(string Kind)
{
    /// <summary>A script says something to another one. <see cref="Text" /> is the message.</summary>
    public const string Told = "told";

    /// <summary>Something touches the object. <see cref="From" /> is what does.</summary>
    public const string Touched = "touched";

    /// <summary>The brush is held at a place.</summary>
    public const string Held = "held";

    /// <summary>A key goes down or up, for a script on what is taken over. <see cref="Text" /> is its name, and <see cref="Number" /> is 1 when it goes down and 0 when it goes up.</summary>
    public const string Key = "key";

    /// <summary>Somebody takes over what the script is on.</summary>
    public const string TakenOver = "taken-over";

    /// <summary>It is given back.</summary>
    public const string GivenBack = "given-back";

    /// <summary>One step of the clock of the level. Only those that wait for it get it.</summary>
    public const string Step = "step";

    /// <summary>For whom, or none for everybody. An object, or a copy, and then all scripts in it get it.</summary>
    public ScriptBlock To
    {
        get;
        init;
    }

    /// <summary>Who it comes from, or none.</summary>
    public ScriptBlock From
    {
        get;
        init;
    }

    /// <summary>An object that goes with it, or none.</summary>
    public ScriptBlock About
    {
        get;
        init;
    }

    public string Text
    {
        get;
        init;
    } = "";

    /// <summary>A number that goes with it: a value, how hard something hits, or the strength of the brush.</summary>
    public double Number
    {
        get;
        init;
    }

    /// <summary>How many seconds later it arrives. 0 is in the next moment.</summary>
    public double After
    {
        get;
        init;
    }

    /// <summary>Where it happens.</summary>
    public Pose Place
    {
        get;
        init;
    } = Pose.Identity;

    /// <summary>How large the place is, in metres: for the brush, how far from the middle it reaches.</summary>
    public double Size
    {
        get;
        init;
    }
}
