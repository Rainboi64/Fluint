//
// FlowChange.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Playing;

/// <summary>One change of a drawn flow, for <see cref="IFlowEditor.Change" />. As JSON it has an <c>op</c>, and names in <c>snake_case</c>.</summary>
/// <remarks>The end of a wire is written as in the file: <c>box.port</c>. Without a port it is <c>out</c> or <c>in</c>.</remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "op")]
[JsonDerivedType(typeof(AddFlowBox), "add_box")]
[JsonDerivedType(typeof(RemoveFlowBox), "remove_box")]
[JsonDerivedType(typeof(MoveFlowBox), "move_box")]
[JsonDerivedType(typeof(RenameFlowBox), "rename_box")]
[JsonDerivedType(typeof(SetFlowBox), "set")]
[JsonDerivedType(typeof(ConnectFlow), "connect")]
[JsonDerivedType(typeof(CutFlow), "cut")]
[JsonDerivedType(typeof(SetFlow), "set_flow")]
[JsonDerivedType(typeof(TidyFlow), "tidy")]
public abstract record FlowChange;

/// <summary>Adds a box without wires.</summary>
/// <param name="Box">What it holds: <c>count</c> or <c>flows/spread.flow</c>.</param>
/// <param name="Name">Its name in the flow. Without one it is called after what it holds; a name that is taken gets a number.</param>
/// <param name="At">Where its upper left corner is. Without it, below the others.</param>
/// <param name="Settings">Those that are not as the box has them by itself.</param>
public sealed record AddFlowBox(string Box, string? Name = null, Vector2? At = null, PropertyMap? Settings = null) : FlowChange;

/// <summary>Removes a box and the wires at it.</summary>
public sealed record RemoveFlowBox(string Name) : FlowChange;

public sealed record MoveFlowBox(string Name, Vector2 At) : FlowChange;

/// <summary>Gives a box another name. The wires stay.</summary>
public sealed record RenameFlowBox(string Name, string To) : FlowChange;

/// <summary>Changes settings of a box.</summary>
/// <param name="Name">The box.</param>
/// <param name="Settings">The new values. <c>"$name"</c> takes the setting of the flow with this name.</param>
/// <param name="Unset">Those that go back to what the box has by itself.</param>
public sealed record SetFlowBox(string Name, PropertyMap? Settings = null, IReadOnlyList<string>? Unset = null) : FlowChange;

/// <summary>Draws a wire. It is refused when it does not fit.</summary>
public sealed record ConnectFlow(string From, string To) : FlowChange;

public sealed record CutFlow(string From, string To) : FlowChange;

/// <summary>Changes the first line of the file, which is about the flow itself. What is left out stays.</summary>
/// <param name="About">What it does.</param>
/// <param name="Beat">The time between two beats, in seconds.</param>
/// <param name="Grid">The grid as it is written in the file, or <c>false</c> for none.</param>
/// <param name="Settings">What can be set from outside, with the defaults.</param>
/// <param name="Unset">Settings that the flow should not have any more.</param>
public sealed record SetFlow(string? About = null, double? Beat = null, JsonElement? Grid = null, PropertyMap? Settings = null, IReadOnlyList<string>? Unset = null) : FlowChange;

/// <summary>Puts the boxes in order, from left to right in the direction of the wires. It changes nothing else.</summary>
public sealed record TidyFlow : FlowChange;
