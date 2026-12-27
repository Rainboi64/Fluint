//
// CheckedScript.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Fluint.Layer.Scripts;

/// <summary>
///     A script without a mistake, in the form that compilers read: every name is found, every input has a type and a value, and
///     every change of a type is written down. It is the contract between the language and whatever calculates it.
/// </summary>
public sealed record CheckedScript
{
    public required string Path
    {
        get;
        init;
    }

    public required ImmutableArray<CheckedVariable> Variables
    {
        get;
        init;
    }

    /// <summary>Those of this script and those it uses of others.</summary>
    public required ImmutableArray<CheckedFunction> Functions
    {
        get;
        init;
    }

    /// <summary>
    ///     For a script that says what something looks like: the function in <see cref="Functions" /> that does. It takes
    ///     <see cref="ScriptSurfaces.Takes" /> and gives <see cref="ScriptSurfaces.Gives" />. Otherwise -1.
    /// </summary>
    public int Surface
    {
        get;
        init;
    } = -1;
}

/// <param name="Name">Its name.</param>
/// <param name="Type">Its type.</param>
/// <param name="Per">Who has one.</param>
/// <param name="Default">What it starts with, of the type in C#.</param>
public sealed record CheckedVariable(string Name, ScriptType Type, ScriptPer Per, object Default)
{
    public bool IsSetting
    {
        get;
        init;
    }

    public double? Min
    {
        get;
        init;
    }

    public double? Max
    {
        get;
        init;
    }
}

/// <param name="Name">With its script in front when that is another one.</param>
/// <param name="Takes">The outputs of the first box in the body.</param>
/// <param name="Gives">What it gives back.</param>
/// <param name="Body">What it does.</param>
public sealed record CheckedFunction(string Name, ImmutableArray<CheckedOutput> Takes, ImmutableArray<CheckedOutput> Gives, CheckedBody Body)
{
    /// <summary>
    ///     Whether it has no white wire. Then its body only consists of calculations, and what it gives are the inputs of its
    ///     only <see cref="CheckedKind.Return" />, at <see cref="Result" />.
    /// </summary>
    public bool OnlyCalculates
    {
        get;
        init;
    }

    /// <summary>For one that only calculates: the box with what it gives. Otherwise -1.</summary>
    public int Result
    {
        get;
        init;
    } = -1;
}

/// <summary>The boxes that belong together: those of the surface, or of one function.</summary>
/// <param name="Boxes">
///     All that can be reached. The first is where it begins. A box that only calculates comes after those it needs. White wires
///     never lead back.
/// </param>
public sealed record CheckedBody(ImmutableArray<CheckedBox> Boxes);

/// <summary>What a box is.</summary>
public enum CheckedKind
{
    /// <summary>Where a function begins. Its outputs are what it takes.</summary>
    Function,

    /// <summary>Its inputs are what the function gives. In a function that acts, it also ends it.</summary>
    Return,

    /// <summary><see cref="CheckedBox.Operation" />, which every compiler knows.</summary>
    Operation,

    /// <summary>Calls <see cref="CheckedBox.Function" />.</summary>
    Call,

    /// <summary>Reads <see cref="CheckedBox.Variable" />.</summary>
    Get,

    /// <summary>Sets <see cref="CheckedBox.Variable" /> to the first input.</summary>
    Set,

    /// <summary>The same, but adds the first input to it.</summary>
    Increase
}

/// <param name="Name">Its name.</param>
/// <param name="Label">With its function in front, for messages.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Inputs">What it gets. An operation has all of its inputs in their order, only <c>all-of</c> and <c>any-of</c> just those in use.</param>
/// <param name="Outputs">What it gives.</param>
/// <param name="Then">For a box that acts: what comes after each of its white outputs.</param>
public sealed record CheckedBox(string Name, string Label, CheckedKind Kind, ImmutableArray<CheckedInput> Inputs, ImmutableArray<CheckedOutput> Outputs, ImmutableArray<CheckedStep> Then)
{
    public ScriptOperation Operation
    {
        get;
        init;
    }

    /// <summary>In <see cref="CheckedScript.Functions" />.</summary>
    public int Function
    {
        get;
        init;
    } = -1;

    /// <summary>In <see cref="CheckedScript.Variables" />.</summary>
    public int Variable
    {
        get;
        init;
    } = -1;

    /// <summary>Whether it has no white wire and changes nothing.</summary>
    public required bool OnlyCalculates
    {
        get;
        init;
    }
}

public sealed record CheckedOutput(string Name, ScriptType Type);

/// <param name="Output">The name of the white output.</param>
/// <param name="Box">The next box in the body, or -1 when this is the end.</param>
public sealed record CheckedStep(string Output, int Box);

/// <param name="Name">Its name.</param>
/// <param name="Value">What it is.</param>
public sealed record CheckedInput(string Name, CheckedValue Value)
{
    /// <summary>A number that comes over a wire is brought back into these.</summary>
    public double? Min
    {
        get;
        init;
    }

    public double? Max
    {
        get;
        init;
    }
}

/// <summary>Where the value of an input comes from.</summary>
public abstract record CheckedValue(ScriptType Type)
{
    /// <summary>It was typed, or is the default.</summary>
    /// <param name="Type">Its type.</param>
    /// <param name="Value">Of the type in C#.</param>
    public sealed record Typed(ScriptType Type, object Value) : CheckedValue(Type);

    /// <summary>A wire. What a box that acts has given stays until the end of the body; before it has run, there is nothing.</summary>
    /// <param name="Type">Its type.</param>
    /// <param name="Box">Which box in the body.</param>
    /// <param name="Output">Which of its outputs.</param>
    public sealed record Wire(ScriptType Type, int Box, int Output) : CheckedValue(Type);

    /// <summary>The same as another type. Number to whole rounds, a half away from 0.</summary>
    public sealed record Converted(ScriptType Type, CheckedValue From) : CheckedValue(Type);
}

/// <summary>Finds mistakes in scripts, and makes the form that compilers read.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IScriptChecker : IModule
{
    /// <param name="path">Where it is, or will be.</param>
    /// <param name="script">The script.</param>
    /// <param name="load">Gets another script that it uses functions of. May throw a <see cref="Levels.LevelEditException" />.</param>
    /// <param name="problems">Everything that is wrong with it.</param>
    /// <returns>Null when there is an error.</returns>
    CheckedScript? Check(string path, ScriptDocument script, Func<string, ScriptDocument> load, out IReadOnlyList<ScriptProblem> problems);

    /// <summary>What is known about a script that is still being drawn: what is wrong, and which pins every box has. It takes the same work as a check.</summary>
    ScriptReading Read(string path, ScriptDocument script, Func<string, ScriptDocument> load);
}
