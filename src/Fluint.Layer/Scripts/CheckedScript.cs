//
// CheckedScript.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;

namespace Fluint.Layer.Scripts;

/// <summary>
///     A script without a mistake, in the form that compilers read: every name is found, every input has a type and a value, and
///     every change of a type is written down. It is the contract between the language and whatever makes it run.
/// </summary>
/// <remarks>
///     It holds methods of modules (<see cref="CheckedBox.Method" />), so nobody keeps it longer than those stay. A
///     <see cref="ScriptDocument" /> can be kept.
/// </remarks>
public sealed record CheckedScript
{
    public required string Path
    {
        get;
        init;
    }

    public double Beat
    {
        get;
        init;
    }

    /// <summary>With a layer for every variable that cells have.</summary>
    public CellGridInfo? Grid
    {
        get;
        init;
    }

    /// <summary>See <see cref="ScriptDocument.GridName" />.</summary>
    public string GridName
    {
        get;
        init;
    } = "";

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

    /// <summary>The first box that needs the object that the script is on, or null when it can also run on a level by itself.</summary>
    public string? NeedsObject
    {
        get;
        init;
    }

    /// <summary>Sorted by name.</summary>
    public required ImmutableArray<CheckedEvent> Events
    {
        get;
        init;
    }

    /// <summary>What its boxes point at, by the number that is in the code.</summary>
    public ImmutableArray<CheckedItem> Items
    {
        get;
        init;
    } = [];

    /// <summary>The names of the properties that its boxes get and set.</summary>
    public ImmutableArray<string> Properties
    {
        get;
        init;
    } = [];

    /// <summary>Finds a property by its name. It belongs to a module, like the methods in here.</summary>
    public Func<string, ItemProperty?> FindProperty
    {
        get;
        init;
    } = _ => null;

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

    /// <summary>Whether any box sets it. Otherwise it is always what the file says.</summary>
    public bool IsSet
    {
        get;
        init;
    }

    /// <summary>See <see cref="ScriptVariable.IsShared" />. One that cells have is in no layer of the grid of the script.</summary>
    public bool IsShared
    {
        get;
        init;
    }

    /// <summary>For one that only cells of this script have: which layer of the grid. Otherwise -1.</summary>
    public int Layer
    {
        get;
        init;
    } = -1;
}

/// <summary>Something that happens, and what is done then.</summary>
/// <param name="Name">The name of its box, which is the first in the body.</param>
/// <param name="Each">For what it runs.</param>
/// <param name="Next">The method that says when, or whether.</param>
/// <param name="Gives">The method that gives its outputs, or null.</param>
/// <param name="Body">What is done.</param>
public sealed record CheckedEvent(string Name, ScriptEach Each, MethodInfo Next, MethodInfo? Gives, CheckedBody Body)
{
    /// <summary>See <see cref="ScriptEventAttribute.When" />. It also says what <see cref="Next" /> gives.</summary>
    public ScriptWhen When
    {
        get;
        init;
    }

    /// <summary>See <see cref="ScriptEventAttribute.On" />.</summary>
    public string On
    {
        get;
        init;
    } = "";

    /// <summary>See <see cref="ScriptEventAttribute.Grows" />.</summary>
    public ImmutableArray<Levels.StrokeKind> Grows
    {
        get;
        init;
    } = [];

    /// <summary>See <see cref="ScriptEventAttribute.Near" />: the variable in <see cref="CheckedScript.Variables" />, or -1 for every cell.</summary>
    public int Near
    {
        get;
        init;
    } = -1;

    /// <summary>See <see cref="ScriptEventAttribute.Way" />: which of the white outputs of its box it takes. Null when there is only one.</summary>
    public MethodInfo? Way
    {
        get;
        init;
    }

    /// <summary>See <see cref="ScriptEventAttribute.Repeats" />.</summary>
    public bool Repeats
    {
        get;
        init;
    }

    /// <summary>What <see cref="Next" /> gets, in the order of its parameters. The boxes they need are in the body.</summary>
    public required ImmutableArray<CheckedInput> Needs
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

    /// <summary>Whether anything that it does, or a function that it calls, is made in C#. Only .NET can run that.</summary>
    public bool NeedsDotNet
    {
        get;
        init;
    }

    /// <summary>Whether it can come back to itself. A compiler without a stack cannot run that.</summary>
    public bool CallsItself
    {
        get;
        init;
    }
}

/// <summary>The boxes that belong together: what one event does, or one function.</summary>
/// <param name="Boxes">
///     All that can be reached. The first is where it begins. A box that only calculates comes after those it needs. White wires
///     never lead back.
/// </param>
public sealed record CheckedBody(ImmutableArray<CheckedBox> Boxes);

/// <summary>What a box is.</summary>
public enum CheckedKind
{
    /// <summary>Where an event begins. Its outputs are what the event gives.</summary>
    Event,

    /// <summary>Where a function begins. Its outputs are what it takes.</summary>
    Function,

    /// <summary>Its inputs are what the function gives. In a function that acts, it also ends it.</summary>
    Return,

    /// <summary><see cref="CheckedBox.Operation" />, which every compiler knows.</summary>
    Operation,

    /// <summary><see cref="CheckedBox.Method" />, which only .NET can run.</summary>
    Method,

    /// <summary>Calls <see cref="CheckedBox.Function" />.</summary>
    Call,

    /// <summary>Reads <see cref="CheckedBox.Variable" />. If cells have it, the first input is which cell.</summary>
    Get,

    /// <summary>Sets <see cref="CheckedBox.Variable" /> to the first input. If cells have it, the second is which cell.</summary>
    Set,

    /// <summary>The same, but adds the first input to it.</summary>
    Increase
}

/// <param name="Name">Its name.</param>
/// <param name="Label">With its function in front, for messages, and as the start of its chance.</param>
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

    /// <summary>Closed: a generic one has its types.</summary>
    public MethodInfo? Method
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

    /// <summary>Whether it, or anything in the function that it calls, is made in C#.</summary>
    public bool NeedsDotNet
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
/// <param name="IsLazy">Whether it must only be worked out when it is needed. A function that calls itself relies on it.</param>
public sealed record CheckedInput(string Name, CheckedValue Value, bool IsLazy = false)
{
    /// <summary>See <see cref="ScriptInput.IsKey" />.</summary>
    public bool IsKey
    {
        get;
        init;
    }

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

    /// <summary>The same as another type. Number to whole rounds, a half away from 0; a cell or a block as a place is its middle.</summary>
    public sealed record Converted(ScriptType Type, CheckedValue From) : CheckedValue(Type);

    /// <summary>The cell or the block that the event runs for.</summary>
    /// <param name="Type">A cell or a block.</param>
    /// <param name="OrNone">Whether it is none when the event does not run for one. Otherwise that is a mistake.</param>
    public sealed record Own(ScriptType Type, bool OrNone = false) : CheckedValue(Type);

    /// <summary>One word of an enumeration in C#.</summary>
    public sealed record Choice(object Value) : CheckedValue(ScriptTypes.Text);

    /// <summary>A variable of all cells, for a <see cref="ScriptCells{T}" />.</summary>
    /// <param name="Variable">In <see cref="CheckedScript.Variables" />.</param>
    /// <param name="Clr">The type of the parameter.</param>
    public sealed record AllCells(int Variable, Type Clr) : CheckedValue(ScriptTypes.Text);
}

/// <summary>Finds mistakes in scripts, and makes the form that compilers read.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IScriptChecker : IModule
{
    /// <summary>The boxes there are now, sorted by name: the operations of the language, and those written in C#.</summary>
    IReadOnlyList<ScriptBoxInfo> GetBoxes();

    /// <param name="path">Where it is, or will be.</param>
    /// <param name="script">The script.</param>
    /// <param name="load">Gets another script that it uses functions of. May throw a <see cref="Levels.LevelEditException" />.</param>
    /// <param name="limits">How large it may be.</param>
    /// <param name="problems">Everything that is wrong with it.</param>
    /// <returns>Null when there is an error.</returns>
    CheckedScript? Check(string path, ScriptDocument script, Func<string, ScriptDocument> load, RunLimits limits, out IReadOnlyList<ScriptProblem> problems);

    /// <summary>What is known about a script that is still being drawn: what is wrong, and which pins every box has. It takes the same work as a check.</summary>
    ScriptReading Read(string path, ScriptDocument script, Func<string, ScriptDocument> load, RunLimits limits);
}

/// <summary>Something that a script points at.</summary>
/// <param name="Id">Which one, or none when only the name was typed.</param>
/// <param name="Name">What it was called when somebody pointed at it. For a script that is used where nothing has the id.</param>
/// <param name="Box">The box, for messages.</param>
public sealed record CheckedItem(StableId Id, string Name, string Box);
