//
// FlowNodeInfo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.Flows;

/// <summary>A box as whoever draws a flow sees it, whether it holds C# or other boxes.</summary>
/// <param name="Name">What a flow file calls it.</param>
/// <param name="Description">What it does.</param>
/// <param name="Inputs">In the order they are drawn.</param>
/// <param name="Outputs">In the order they are drawn.</param>
/// <param name="Settings">In the order they are shown.</param>
/// <param name="AllCores">Whether it can work on several cores at once.</param>
/// <param name="ChangesLevel">Whether it changes the level or the grid.</param>
/// <param name="IsFlow">Whether it holds other boxes.</param>
public sealed record FlowNodeInfo(string Name, string Description, IReadOnlyList<FlowPort> Inputs, IReadOnlyList<FlowPort> Outputs,
    IReadOnlyList<FlowSetting> Settings, bool AllCores, bool ChangesLevel, bool IsFlow);

/// <summary>A port of a box.</summary>
/// <param name="Name">Unique among the inputs, or the outputs, of the box.</param>
/// <param name="Kind">What goes through it.</param>
/// <param name="Description">What it is for.</param>
/// <param name="Everything">For an input: it gets every block or cell and takes no wire.</param>
/// <param name="When">For an input: it only says when.</param>
/// <param name="Later">For an output: what leaves it arrives later, so a wire from it may lead back.</param>
public sealed record FlowPort(string Name, FlowKind Kind, string Description, bool Everything = false, bool When = false, bool Later = false);

/// <summary>Which control a setting needs. There is one for each in <see cref="UI.Panels.IPanelUi" />.</summary>
public enum FlowSettingType
{
    /// <summary><c>Number</c> or <c>Slider</c> with a <c>double</c>.</summary>
    Number,

    /// <summary><c>Number</c> or <c>Slider</c> with an <c>int</c>.</summary>
    Whole,

    /// <summary><c>Checkbox</c>.</summary>
    Truth,

    /// <summary><c>TextField</c>.</summary>
    Text,

    /// <summary><c>Choice</c>.</summary>
    Choice,

    /// <summary><c>Choice</c> with the layers of the grid.</summary>
    Layer
}

/// <summary>A setting of a box.</summary>
/// <param name="Name">What a flow file calls it.</param>
/// <param name="Type">What it holds.</param>
/// <param name="Default">As JSON.</param>
/// <param name="Description">What it means, with the unit.</param>
/// <param name="Minimum">The smallest number allowed, or null.</param>
/// <param name="Maximum">The largest number allowed, or null.</param>
/// <param name="Choices">The words of a <see cref="FlowSettingType.Choice" />.</param>
public sealed record FlowSetting(string Name, FlowSettingType Type, string Default, string Description, double? Minimum = null, double? Maximum = null,
    IReadOnlyList<string>? Choices = null);

/// <summary>Something that is wrong in a flow.</summary>
/// <param name="Box">Where, or empty for the flow itself. In a flow inside a box: <c>outer/inner</c>.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Hint">What would be right.</param>
/// <param name="IsError">False when the flow can run, but may not do what was meant.</param>
public sealed record FlowProblem(string Box, string Message, string? Hint = null, bool IsError = true);
