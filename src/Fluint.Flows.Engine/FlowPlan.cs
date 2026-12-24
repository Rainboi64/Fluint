//
// FlowPlan.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Flows;

namespace Fluint.Flows.Engine;

/// <summary>A flow made ready to run: flows inside of boxes are unfolded, names are numbers, and the order is fixed.</summary>
/// <remarks>
///     <para>
///         The boxes are sorted into <see cref="Stages" />. In a stage, the boxes that look at one thing at a time are run
///         together: a part of the things goes through all of them on one core, so nothing has to be collected between two boxes.
///         Boxes that need everything at once come after it, when all parts are there.
///     </para>
///     <para>It is thrown away when the flow is changed or a module is swapped. What has to stay is in <see cref="Simulation" />.</para>
/// </remarks>
internal sealed class FlowPlan(FlowDocument flow, PlanNode[] nodes, PlanWire[] wires)
{
    public FlowDocument Flow => flow;

    /// <summary>In an order in which everything arrives before it is needed.</summary>
    public PlanNode[] Nodes => nodes;

    public PlanWire[] Wires => wires;

    public PlanPort[] Ports
    {
        get;
    } = [.. nodes.SelectMany(node => node.Outputs)];

    public PlanStage[] Stages
    {
        get;
    } = [.. nodes.GroupBy(node => node.Level).OrderBy(level => level.Key)
        .Select(level => new PlanStage([.. level.Where(node => node.IsParallel)], [.. level.Where(node => !node.IsParallel)]))];

    /// <summary>A box that makes pieces of living objects, or null when the flow is for running on a level.</summary>
    public PlanNode? Grows
    {
        get;
    } = nodes.FirstOrDefault(node => node.Type.Grows);

    public long Beat
    {
        get;
    } = FlowTime.From(flow.Beat);

    /// <summary>Whether any box wants to be called on every beat.</summary>
    public bool HasBeat
    {
        get;
    } = nodes.Any(node => node.RunsOnBeat);
}

/// <summary>
///     The names in a plan. A plan knows the code of its boxes and may not stay when their module is replaced; its names may.
/// </summary>
internal sealed record PlanNames(string[] Nodes, string[] Ports)
{
    public static PlanNames Of(FlowPlan plan)
    {
        return new PlanNames([.. plan.Nodes.Select(node => node.Name)], [.. plan.Ports.Select(port => port.Label)]);
    }
}

internal sealed class PlanStage(PlanNode[] parallel, PlanNode[] whole)
{
    public PlanNode[] Parallel => parallel;

    public PlanNode[] Whole => whole;

    /// <summary>How long one thing took so far, in nanoseconds. Only decides how many cores are worth it, never the result.</summary>
    public double Cost
    {
        get;
        set;
    } = 50;
}

internal sealed class PlanNode(string name, NodeType type, object settings)
{
    /// <summary>With the boxes around it: <c>outer/inner</c>.</summary>
    public string Name => name;

    public NodeType Type => type;

    public object Settings => settings;

    /// <summary>The start of all chance in this box.</summary>
    public ulong Seed
    {
        get;
    } = Dice.Mix(0, name);

    public double Reach
    {
        get;
    } = type.ReachWith(settings);

    public bool IsParallel
    {
        get;
    } = type.Reach != null;

    public int Index
    {
        get;
        set;
    }

    public int Level
    {
        get;
        set;
    }

    /// <summary>What goes into each input, after <see cref="FlowKind.Any" /> was worked out.</summary>
    public FlowKind[] InputKinds
    {
        get;
    } = [.. type.Inputs.Select(input => input.When ? FlowKind.Number : input.Kind)]; // Of a signal only the number is left.

    public PlanPort[] Outputs
    {
        get;
        set;
    } = [];

    public bool HasWhenWire
    {
        get;
        set;
    }

    /// <summary>Whether it needs nothing to arrive.</summary>
    public bool IsSource
    {
        get;
    } = type.Inputs.All(input => input.Everything || input.When);

    public bool RunsOnBeat => IsSource && !HasWhenWire && !Type.RunsOnce;

    public bool RunsAtStart => IsSource && !HasWhenWire && Type.RunsOnce;

    public override string ToString()
    {
        return name;
    }
}

internal sealed class PlanPort(PlanNode node, FlowPort port, FlowKind kind)
{
    public PlanNode Node => node;

    public string Name => port.Name;

    public string Label
    {
        get;
    } = $"{node.Name}.{port.Name}";

    public FlowKind Kind => kind;

    public bool IsLater => port.Later;

    /// <summary>Its place in <see cref="FlowPlan.Ports" />.</summary>
    public int Index
    {
        get;
        set;
    }

    public PlanWire[] Wires
    {
        get;
        set;
    } = [];

    /// <summary>Whether what goes out has to be kept for a later stage.</summary>
    public bool IsCollected
    {
        get;
        set;
    }
}

internal sealed class PlanWire(PlanPort from, PlanNode to, int input)
{
    public PlanPort From => from;

    public PlanNode To => to;

    public int Input => input;

    public int Index
    {
        get;
        set;
    }

    /// <summary>Whether the box at the end is called with every part at once, on the same core.</summary>
    public bool IsDirect
    {
        get;
        set;
    }

    public string Target => $"{to.Name}.{to.Type.Inputs[input].Name}";
}

/// <summary>Time in a flow: whole millionths of a second, so that things that are sent to the same moment really meet there.</summary>
internal static class FlowTime
{
    private const double Unit = 1e6;

    public const double Longest = 1e9;

    /// <summary>Later is always later: nothing arrives in the moment in which it was sent.</summary>
    public static long From(double seconds)
    {
        return Math.Max(1, (long)Math.Round(seconds * Unit));
    }

    public static double ToSeconds(long time)
    {
        return time / Unit;
    }
}
