//
// ScriptChange.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Scripts;

/// <summary>One change of a drawn script, for <see cref="IScriptEditor.Change" />. As JSON it has an <c>op</c>, and names in <c>snake_case</c>.</summary>
/// <remarks>
///     <para><c>in</c> is the function that a box is in. Left out, it is one outside of functions.</para>
///     <para>
///         The end of a wire is written as in the file: <c>box.pin</c>. A wire that leads to a box without a pin is a white one, and then it comes from
///         <c>box</c>, or from <c>box.yes</c> when that has several ways out.
///     </para>
/// </remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "op")]
[JsonDerivedType(typeof(AddScriptBox), "add_box")]
[JsonDerivedType(typeof(RemoveScriptBox), "remove_box")]
[JsonDerivedType(typeof(MoveScriptBox), "move_box")]
[JsonDerivedType(typeof(RenameScriptBox), "rename_box")]
[JsonDerivedType(typeof(SetScriptBox), "set")]
[JsonDerivedType(typeof(ConnectScript), "connect")]
[JsonDerivedType(typeof(CutScript), "cut")]
[JsonDerivedType(typeof(AddScriptVariable), "add_variable")]
[JsonDerivedType(typeof(SetScriptVariable), "set_variable")]
[JsonDerivedType(typeof(RenameScriptVariable), "rename_variable")]
[JsonDerivedType(typeof(RemoveScriptVariable), "remove_variable")]
[JsonDerivedType(typeof(AddScriptFunction), "add_function")]
[JsonDerivedType(typeof(SetScriptFunction), "set_function")]
[JsonDerivedType(typeof(RenameScriptFunction), "rename_function")]
[JsonDerivedType(typeof(RenameScriptPin), "rename_pin")]
[JsonDerivedType(typeof(RemoveScriptFunction), "remove_function")]
[JsonDerivedType(typeof(GatherScript), "make_function")]
[JsonDerivedType(typeof(AddScriptNote), "add_comment")]
[JsonDerivedType(typeof(SetScriptNote), "set_comment")]
[JsonDerivedType(typeof(RemoveScriptNote), "remove_comment")]
[JsonDerivedType(typeof(SetScript), "set_script")]
[JsonDerivedType(typeof(TidyScript), "tidy")]
public abstract record ScriptChange;

/// <summary>Adds a box without wires.</summary>
/// <param name="Box">What it is: <c>if</c>, <c>set:Fire</c>, <c>call:Branch</c>.</param>
/// <param name="Name">Its name. Without one it is called after what it is; a name that is taken gets a number.</param>
/// <param name="At">Where its upper left corner is. Without it, below the others.</param>
/// <param name="Set">Typed values of its inputs.</param>
/// <param name="In">The function.</param>
public sealed record AddScriptBox(string Box, string? Name = null, Vector2? At = null, PropertyMap? Set = null, string In = "") : ScriptChange;

/// <summary>Removes a box and the wires at it.</summary>
public sealed record RemoveScriptBox(string Name, string In = "") : ScriptChange;

public sealed record MoveScriptBox(string Name, Vector2 At, string In = "") : ScriptChange;

/// <summary>Gives a box another name. The wires stay.</summary>
public sealed record RenameScriptBox(string Name, string To, string In = "") : ScriptChange;

/// <summary>Types values into inputs of a box. A wire that led there is gone.</summary>
/// <param name="Name">The box.</param>
/// <param name="Set">The new values.</param>
/// <param name="Unset">Inputs that go back to what the box has by itself.</param>
/// <param name="In">The function.</param>
public sealed record SetScriptBox(string Name, PropertyMap? Set = null, IReadOnlyList<string>? Unset = null, string In = "") : ScriptChange;

/// <summary>Lays a wire. It takes the place of the one that was there, and is refused when it does not fit.</summary>
public sealed record ConnectScript(string From, string To, string In = "") : ScriptChange;

/// <summary>Takes a wire away.</summary>
public sealed record CutScript(string From, string To, string In = "") : ScriptChange;

/// <param name="Name">Its name.</param>
/// <param name="Type">See <see cref="ScriptTypes" />.</param>
/// <param name="Per">Who has one.</param>
/// <param name="Default">What it starts with.</param>
/// <param name="Setting">Whether it can be set from outside.</param>
/// <param name="Min">For a number: the lowest it can be.</param>
/// <param name="Max">And the highest.</param>
/// <param name="About">What it is for.</param>
/// <param name="Shared">Whether it belongs to the level, see <see cref="ScriptVariable.IsShared" />.</param>
public sealed record AddScriptVariable(string Name, string Type, ScriptPer Per = ScriptPer.Script, JsonElement? Default = null, bool Setting = false, double? Min = null, double? Max = null,
    string? About = null, bool Shared = false) : ScriptChange;

/// <summary>Changes a variable. What is left out stays. A default that the new type cannot have is gone.</summary>
/// <param name="Unset">Any of <c>default</c>, <c>min</c> and <c>max</c>.</param>
public sealed record SetScriptVariable(string Name, string? Type = null, ScriptPer? Per = null, JsonElement? Default = null, bool? Setting = null, double? Min = null, double? Max = null,
    string? About = null, IReadOnlyList<string>? Unset = null, bool? Shared = null) : ScriptChange;

/// <summary>Gives a variable another name, everywhere it is used.</summary>
public sealed record RenameScriptVariable(string Name, string To) : ScriptChange;

/// <summary>Removes a variable. The boxes that use it stay, and say that it is gone.</summary>
public sealed record RemoveScriptVariable(string Name) : ScriptChange;

/// <summary>Adds a function, with the box where it begins.</summary>
public sealed record AddScriptFunction(string Name, IReadOnlyList<ScriptPinChange>? Takes = null, IReadOnlyList<ScriptPinChange>? Gives = null, string? About = null) : ScriptChange;

/// <summary>Changes what a function takes and gives. What is left out stays.</summary>
public sealed record SetScriptFunction(string Name, IReadOnlyList<ScriptPinChange>? Takes = null, IReadOnlyList<ScriptPinChange>? Gives = null, string? About = null) : ScriptChange;

/// <summary>Gives a function another name, everywhere it is called, in other scripts too.</summary>
public sealed record RenameScriptFunction(string Name, string To) : ScriptChange;

/// <summary>Gives something that a function takes or gives another name. The wires stay.</summary>
public sealed record RenameScriptPin(string Function, string Name, string To) : ScriptChange;

/// <summary>Removes a function with all that is in it. The boxes that call it stay, and say that it is gone.</summary>
public sealed record RemoveScriptFunction(string Name) : ScriptChange;

/// <summary>Moves boxes into a new function, and puts one box that calls it in their place.</summary>
/// <param name="Boxes">Which.</param>
/// <param name="Into">The name of the function.</param>
/// <param name="In">Where they are now.</param>
public sealed record GatherScript(IReadOnlyList<string> Boxes, string Into, string In = "") : ScriptChange;

/// <summary>Adds a comment: a frame with a text, behind the boxes.</summary>
public sealed record AddScriptNote(string Text, Vector2 At, Vector2 Size, string? Name = null, string In = "") : ScriptChange;

/// <summary>Changes a comment. What is left out stays.</summary>
public sealed record SetScriptNote(string Name, string? Text = null, Vector2? At = null, Vector2? Size = null, string In = "") : ScriptChange;

public sealed record RemoveScriptNote(string Name, string In = "") : ScriptChange;

/// <summary>Changes the first line of the file, which is about the script itself. What is left out stays.</summary>
/// <param name="About">What it does.</param>
/// <param name="Beat">The time between two beats, in seconds.</param>
/// <param name="Grid">The grid as it is written in the file, or <c>false</c> for none.</param>
public sealed record SetScript(string? About = null, double? Beat = null, JsonElement? Grid = null) : ScriptChange;

/// <summary>Puts the boxes in order. It changes nothing else.</summary>
public sealed record TidyScript(string In = "") : ScriptChange;

/// <summary>Adds what was copied. Names that are taken get a number. Not for JSON: an agent adds the boxes themselves.</summary>
/// <param name="Piece">What was copied.</param>
/// <param name="At">Where the upper left corner of all of it is.</param>
/// <param name="In">The function.</param>
public sealed record PasteScript(ScriptPiece Piece, Vector2 At, string In = "") : ScriptChange;

/// <param name="Name">Its name.</param>
/// <param name="Type">See <see cref="ScriptTypes" />.</param>
/// <param name="Default">For something a function takes: what it is when nothing is said.</param>
/// <param name="About">What it is.</param>
public sealed record ScriptPinChange(string Name, string Type, JsonElement? Default = null, string About = "");
