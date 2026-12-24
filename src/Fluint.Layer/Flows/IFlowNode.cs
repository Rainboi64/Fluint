//
// IFlowNode.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Runtime.CompilerServices;

namespace Fluint.Layer.Flows;

/// <summary>
///     A box of a flow that is written in C#. Every class that implements this is found by the module scan and can be used in
///     every flow at once.
/// </summary>
/// <remarks>
///     <para>
///         <b>How it is called.</b> Once in a tick when something arrived at one of its ports, or, with
///         <see cref="ReachAttribute" />, several times at once on different cores, each time with a part of what arrived.
///         A box without inputs is called on every beat of the flow.
///     </para>
///     <para>
///         <b>Rules.</b> Everything a box reads is as it was before this tick. It changes things only through its ports:
///         <see cref="FlowExtensions.Send{T}" />, and <see cref="IFlow.Change" /> for the level and the grid, which happens
///         when all boxes are done. It keeps nothing in fields, because one object serves every flow and every core. Chance
///         comes from <see cref="IFlow.Random" /> and time from <see cref="IFlow.Time" />, never from <c>Random</c> or the
///         clock. Then the result is the same on every number of cores.
///     </para>
/// </remarks>
/// <example>
///     <code>
///     [FlowNode("nothing-above", "Separates blocks with free space on top of them from the rest.")]
///     [Reach(1)]
///     [In&lt;Block&gt;("in", "The blocks to look at.")]
///     [Out&lt;Block&gt;("yes", "Those with nothing above them.")]
///     [Out&lt;Block&gt;("rest", "The others.")]
///     public sealed class NothingAbove : IFlowNode
///     {
///         public void Run(IFlow flow)
///         {
///             foreach (var block in flow.Read&lt;Block&gt;("in"))
///             {
///                 flow.Send(block.Above.IsEmpty ? "yes" : "rest", block);
///             }
///         }
///     }
///     </code>
/// </example>
[Initialization(InitializationMethod.Instanced)]
public interface IFlowNode : IModule
{
    void Run(IFlow flow);
}

/// <summary>The base class of a box with settings.</summary>
/// <typeparam name="TSettings">
///     A class with one property per setting, each marked with <see cref="SettingAttribute" />. Its type is <c>double</c>,
///     <c>int</c>, <c>bool</c>, <c>string</c> or an enumeration, and its initial value is the default.
/// </typeparam>
public abstract class FlowNode<TSettings> : IFlowNode where TSettings : class, new()
{
    void IFlowNode.Run(IFlow flow)
    {
        Run(flow, (TSettings)flow.Settings);
    }

    protected abstract void Run(IFlow flow, TSettings settings);
}

/// <summary>Says what a box is called in flows and what it does.</summary>
/// <param name="name">Small letters, digits and <c>-</c>. Flows are saved with it, so it stays.</param>
/// <param name="description">One or two sentences.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class FlowNodeAttribute(string name, string description) : Attribute
{
    public string Name
    {
        get;
    } = name;

    public string Description
    {
        get;
    } = description;
}

/// <summary>
///     Says how far a box looks from the thing it handles, in metres, or in cells for a box that handles cells; 0 when it only
///     looks at the thing itself. Such a box handles every thing by itself, so it gets the things in parts, on all cores.
/// </summary>
/// <remarks>
///     <para>
///         Without it a box is called once with everything, on one core. A box needs that when its answer depends on several
///         things together: counting them, or matching what arrives at two ports.
///     </para>
///     <para>
///         The distance is checked: looking further ends the run. The result does not need it, because nobody ever sees a
///         half-changed level, but it is a promise that whoever skips quiet regions or shares a run between computers has to be
///         able to rely on.
///     </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ReachAttribute : Attribute
{
    public ReachAttribute(double distance)
    {
        Distance = distance;
    }

    /// <param name="setting">The property of the settings that says how far.</param>
    public ReachAttribute(string setting)
    {
        Setting = setting;
    }

    public double Distance
    {
        get;
    }

    public string? Setting
    {
        get;
    }
}

/// <summary>The box changes the level or the grid. Without this, <see cref="IFlow.Change" /> is refused.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ChangesLevelAttribute : Attribute;

/// <summary>
///     The box makes pieces of living objects with <see cref="IFlowChanges.Grow" />. A flow with such a box does not run on a level: it
///     is what an object with <see cref="Levels.Grown" /> grows by.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class GrowsAttribute : Attribute;

/// <summary>For a box without inputs: call it only at the start, and when it asks with <see cref="IFlow.WakeAfter" />, not on every beat.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RunsOnceAttribute : Attribute;

/// <summary>A port. Use <see cref="InAttribute{T}" /> and <see cref="OutAttribute{T}" />.</summary>
public abstract class FlowPortAttribute(string name, FlowKind kind, string description, int line) : Attribute
{
    public string Name
    {
        get;
    } = name;

    public FlowKind Kind
    {
        get;
    } = kind;

    public string Description
    {
        get;
    } = description;

    /// <summary>The line in the source, which gives the ports their order.</summary>
    public int Line
    {
        get;
    } = line;
}

/// <summary>A port things come in through.</summary>
/// <typeparam name="T"><see cref="Block" />, <see cref="Cell" />, <see cref="Place" />, <see cref="Number" />, or <see cref="Thing" /> for all of them.</typeparam>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class InAttribute<T>(string name, string description = "", [CallerLineNumber] int line = 0)
    : FlowPortAttribute(name, T.PortKind, description, line), IFlowInAttribute where T : struct, IFlowThing<T>
{
    /// <summary>No wire can lead here. Instead the port gets every block of the level, or every cell of the grid, when the box is called.</summary>
    public bool Everything
    {
        get;
        set;
    }

    /// <summary>What arrives here only says when. Without a wire the box is called on every beat.</summary>
    public bool When
    {
        get;
        set;
    }
}

/// <summary>A port things go out through. With <see cref="Thing" /> they are of the kind that came in.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class OutAttribute<T>(string name, string description = "", [CallerLineNumber] int line = 0)
    : FlowPortAttribute(name, T.PortKind, description, line), IFlowOutAttribute where T : struct, IFlowThing<T>
{
    /// <summary>Everything that goes out here goes through <see cref="FlowExtensions.After" />. Only through such a port may wires lead in a circle.</summary>
    public bool Later
    {
        get;
        set;
    }
}

/// <summary>What <see cref="InAttribute{T}" /> says, for code that does not know the type.</summary>
public interface IFlowInAttribute
{
    bool Everything
    {
        get;
    }

    bool When
    {
        get;
    }
}

/// <inheritdoc cref="IFlowInAttribute" />
public interface IFlowOutAttribute
{
    bool Later
    {
        get;
    }
}

/// <summary>A setting of a box. Files and commands write its name in <c>snake_case</c>.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SettingAttribute(string description, [CallerLineNumber] int line = 0) : Attribute
{
    public string Description
    {
        get;
    } = description;

    public int Line
    {
        get;
    } = line;

    /// <summary>The smallest number allowed; NaN for none.</summary>
    public double Minimum
    {
        get;
        set;
    } = double.NaN;

    public double Maximum
    {
        get;
        set;
    } = double.NaN;

    /// <summary>The text is the name of a layer of the grid. It is checked before the flow starts.</summary>
    public bool Layer
    {
        get;
        set;
    }
}
