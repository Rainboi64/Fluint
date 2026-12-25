//
// ScriptProgram.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>A script as machine code. It never changes and can be used by many runs at once. It holds methods of modules, see <see cref="IPlayProgram" />.</summary>
/// <param name="script">What it was made from.</param>
/// <param name="events">Sorted by name.</param>
/// <param name="functions">What the code of events and other functions calls, by the number that is in the code.</param>
/// <param name="views">The variables that boxes look at as a whole.</param>
/// <param name="labels">The boxes that can be named in a message, by the number that is in the code.</param>
internal sealed class ScriptProgram(CheckedScript script, IReadOnlyList<EventCode> events, Delegate[] functions, IReadOnlyList<CheckedValue.AllCells> views, string[] labels) : IPlayProgram
{
    public CheckedScript Script => script;

    public IReadOnlyList<EventCode> Events => events;

    public Delegate[] Functions => functions;

    public IReadOnlyList<CheckedValue.AllCells> Views => views;

    public string[] Labels => labels;
}

/// <param name="Event">What it was made from.</param>
/// <param name="Run">Does it for some of the cells or blocks: from this one up to but not including the other.</param>
/// <param name="Next">When it happens next, in seconds. Not a number for never.</param>
/// <param name="Writes">The variables of the own cell that it sets.</param>
internal sealed record EventCode(CheckedEvent Event, Action<ScriptFrame, int, int> Run, Func<ScriptFrame, ScriptClock, double> Next, IReadOnlyList<int> Writes)
{
    /// <summary>The start of all chance in it.</summary>
    public ulong Seed
    {
        get;
    } = SeededDice.Mix(1, Event.Name);

    /// <summary>How long one cell or block took so far, in nanoseconds. Only decides how many cores are worth it, never the result.</summary>
    public double Cost
    {
        get;
        set;
    } = 20;
}

/// <summary>Where a variable of the script is while it runs.</summary>
internal abstract class Slot
{
    public abstract object Boxed
    {
        get;
        set;
    }

    public static Slot For(ScriptType type, object value)
    {
        var slot = (Slot)Activator.CreateInstance(typeof(Slot<>).MakeGenericType(type.Clr))!;
        slot.Boxed = value;
        return slot;
    }

    /// <summary>For a number: adds to it.</summary>
    public abstract void Add(double by);
}

internal sealed class Slot<T> : Slot
{
    public T Value = default!;

    public override object Boxed
    {
        get => Value!;
        set => Value = (T)value;
    }

    public override void Add(double by)
    {
        Value = Value switch
        {
            double number => (T)(object)(number + by),
            int whole => (T)(object)ScriptMath.ToWhole(whole + by),
            _ => throw new InvalidOperationException("Only a number can be increased.")
        };
    }
}
