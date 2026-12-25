//
// ScriptOperations.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Fluint.Layer.Scripts;

/// <summary>What the language can do by itself. Every compiler knows all of them and makes its own code for them.</summary>
public enum ScriptOperation
{
    Plus,
    Minus,
    Times,
    DividedBy,
    Remainder,
    Power,
    SmallerOf,
    LargerOf,
    Limit,
    Absolute,
    Round,
    RoundDown,
    RoundUp,
    SquareRoot,
    Sine,
    Cosine,
    Equal,
    NotEqual,
    MoreThan,
    LessThan,
    AtLeast,
    AtMost,
    AllOf,
    AnyOf,
    Not,
    Choose,
    Mix,
    Chance,
    Random,
    Noise,
    Color,
    PartsOfColor,
    Place,
    PartsOfPlace,
    Distance,
    If,
    Repeat,
    RepeatWhile,
    ForEach,

    /// <summary>Only in a surface: see <see cref="ScriptSurfaces" />.</summary>
    Image
}

/// <summary>An operation as a box.</summary>
/// <param name="Operation">Which one.</param>
/// <param name="Name">What files call it.</param>
/// <param name="About">What it does.</param>
/// <param name="Inputs">In the order of the pins, which is also the order in <see cref="CheckedBox.Inputs" />.</param>
/// <param name="Outputs">In the order of the pins.</param>
/// <param name="Then">The names of the white outputs, for those that decide what comes next. Null for one that only calculates.</param>
public sealed record ScriptOperationInfo(ScriptOperation Operation, string Name, string About, ImmutableArray<ScriptInput> Inputs, ImmutableArray<ScriptPin> Outputs, ImmutableArray<string>? Then = null)
{
    /// <summary>The input of a loop that says how a round is called.</summary>
    public const string Called = "called";

    public bool OnlyCalculates => Then == null;
}

/// <summary>
///     The operations of the language: how they are called, what they take and what they mean. They are not methods in C#, so a
///     script that uses nothing else can also run somewhere else than in .NET, such as on the graphics card.
/// </summary>
/// <remarks>
///     <para>What does not depend on the compiler: nothing ever fails, and no number that is no number comes out of anything but itself.</para>
///     <para>
///         <see cref="ScriptOperation.Noise" /> is value noise. The place divided by the size is cut into cubes. Every corner has the
///         number <c>h / 2^32</c>, where <c>h</c> is calculated with unsigned numbers of 32 bits:
///         <c>h = x * 0x8DA6B343 ^ y * 0xD8163841 ^ z * 0xCB1AB31F; h = (h ^ h >> 15) * 0x2C1B3C6D; h = (h ^ h >> 12) * 0x297A2D39; h ^= h >> 15</c>.
///         Between the corners it is mixed in all three directions by <c>t * t * (3 - 2 * t)</c>.
///     </para>
///     <para><see cref="ScriptOperation.Image" /> repeats the picture in both directions and mixes the four pixels around the place. It gives amounts of light.</para>
/// </remarks>
public static class ScriptOperations
{
    public static ImmutableArray<ScriptOperationInfo> All
    {
        get;
    } =
    [
        new(ScriptOperation.Plus, "plus", "Adds two numbers.",
            [
                new ScriptInput("a", "number", "The first number.") { Default = "0" },
                new ScriptInput("b", "number", "The second number.") { Default = "0" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.Minus, "minus", "Takes the second number from the first.",
            [
                new ScriptInput("a", "number", "The first number.") { Default = "0" },
                new ScriptInput("b", "number", "The second number.") { Default = "0" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.Times, "times", "Multiplies two numbers.",
            [
                new ScriptInput("a", "number", "The first number.") { Default = "1" },
                new ScriptInput("b", "number", "The second number.") { Default = "1" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.DividedBy, "divided-by", "Divides the first number by the second. Divided by 0 is 0.",
            [
                new ScriptInput("a", "number", "The first number.") { Default = "1" },
                new ScriptInput("b", "number", "The second number.") { Default = "1" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.Remainder, "remainder", "What is left when the first number is divided by the second. Never less than 0 when the second is more than 0.",
            [
                new ScriptInput("a", "number", "The first number.") { Default = "1" },
                new ScriptInput("b", "number", "The second number.") { Default = "1" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.Power, "power", "The first number to the power of the second.",
            [
                new ScriptInput("a", "number", "The first number.") { Default = "1" },
                new ScriptInput("b", "number", "The second number.") { Default = "1" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.SmallerOf, "smaller-of", "The smaller of two numbers.",
            [
                new ScriptInput("a", "number", "The first number.") { Default = "0" },
                new ScriptInput("b", "number", "The second number.") { Default = "0" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.LargerOf, "larger-of", "The larger of two numbers.",
            [
                new ScriptInput("a", "number", "The first number.") { Default = "0" },
                new ScriptInput("b", "number", "The second number.") { Default = "0" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.Limit, "limit", "Keeps a number between two others.",
            [
                new ScriptInput("value", "number", "The number.") { Default = "0" },
                new ScriptInput("least", "number", "It is at least this.") { Default = "0" },
                new ScriptInput("most", "number", "It is at most this.") { Default = "1" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.Absolute, "absolute", "The number without its sign.",
            [
                new ScriptInput("a", "number", "The number.") { Default = "0" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.Round, "round", "The nearest whole number. A half goes away from 0.",
            [
                new ScriptInput("a", "number", "The number.") { Default = "0" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.RoundDown, "round-down", "The next whole number below.",
            [
                new ScriptInput("a", "number", "The number.") { Default = "0" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.RoundUp, "round-up", "The next whole number above.",
            [
                new ScriptInput("a", "number", "The number.") { Default = "0" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.SquareRoot, "square-root", "The square root. Of less than 0 it is 0.",
            [
                new ScriptInput("a", "number", "The number.") { Default = "0" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.Sine, "sine", "The sine of an angle in degrees.",
            [
                new ScriptInput("a", "number", "The angle in degrees.") { Default = "0" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.Cosine, "cosine", "The cosine of an angle in degrees.",
            [
                new ScriptInput("a", "number", "The angle in degrees.") { Default = "0" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.Equal, "equal", "Whether two things are the same.",
            [
                new ScriptInput("a", "any", "The first.") { IsNeeded = true },
                new ScriptInput("b", "any", "The second.") { IsNeeded = true }
            ], [new ScriptPin("result", "truth")]),
        new(ScriptOperation.NotEqual, "not-equal", "Whether two things are different.",
            [
                new ScriptInput("a", "any", "The first.") { IsNeeded = true },
                new ScriptInput("b", "any", "The second.") { IsNeeded = true }
            ], [new ScriptPin("result", "truth")]),
        new(ScriptOperation.MoreThan, "more-than", "Whether the first number is more than the second.",
            [
                new ScriptInput("a", "number", "The first number.") { Default = "0" },
                new ScriptInput("b", "number", "The second number.") { Default = "0" }
            ], [new ScriptPin("result", "truth")]),
        new(ScriptOperation.LessThan, "less-than", "Whether the first number is less than the second.",
            [
                new ScriptInput("a", "number", "The first number.") { Default = "0" },
                new ScriptInput("b", "number", "The second number.") { Default = "0" }
            ], [new ScriptPin("result", "truth")]),
        new(ScriptOperation.AtLeast, "at-least", "Whether the first number is at least the second.",
            [
                new ScriptInput("a", "number", "The first number.") { Default = "0" },
                new ScriptInput("b", "number", "The second number.") { Default = "0" }
            ], [new ScriptPin("result", "truth")]),
        new(ScriptOperation.AtMost, "at-most", "Whether the first number is at most the second.",
            [
                new ScriptInput("a", "number", "The first number.") { Default = "0" },
                new ScriptInput("b", "number", "The second number.") { Default = "0" }
            ], [new ScriptPin("result", "truth")]),
        new(ScriptOperation.AllOf, "all-of", "Whether all of them are true. It stops looking at the first that is not.",
            [
                .. Eight()
            ], [new ScriptPin("result", "truth")]),
        new(ScriptOperation.AnyOf, "any-of", "Whether at least one of them is true. It stops looking at the first that is.",
            [
                .. Eight()
            ], [new ScriptPin("result", "truth")]),
        new(ScriptOperation.Not, "not", "The opposite.",
            [
                new ScriptInput("a", "truth", "What to turn around.") { Default = "false" }
            ], [new ScriptPin("result", "truth")]),
        new(ScriptOperation.Choose, "choose", "One of two things. Only the one that is chosen is worked out.",
            [
                new ScriptInput("is", "truth", "Which one.") { Default = "false" },
                new ScriptInput("yes", "any", "What it is when true.") { IsNeeded = true, IsLazy = true },
                new ScriptInput("no", "any", "What it is when false.") { IsNeeded = true, IsLazy = true }
            ], [new ScriptPin("result", "any")]),
        new(ScriptOperation.Mix, "mix", "Between two numbers, colours or places: 0 is the first, 1 the second.",
            [
                new ScriptInput("a", "any", "The first.") { IsNeeded = true },
                new ScriptInput("b", "any", "The second.") { IsNeeded = true },
                new ScriptInput("by", "number", "How much of the second, from 0 to 1.") { Default = "0.5", Min = 0, Max = 1 }
            ], [new ScriptPin("result", "any")]),
        new(ScriptOperation.Chance, "chance", "True as often as it says, from never (0) to always (1).",
            [
                new ScriptInput("of", "number", "How often, from 0 to 1.") { Default = "0.5", Min = 0, Max = 1 }
            ], [new ScriptPin("result", "truth")]),
        new(ScriptOperation.Random, "random", "A number that chance decides.",
            [
                new ScriptInput("from", "number", "It is at least this.") { Default = "0" },
                new ScriptInput("to", "number", "It is less than this.") { Default = "1" }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.Noise, "noise", "A number from 0 to 1 that changes smoothly from place to place, like clouds.",
            [
                new ScriptInput("at", "place", "Where.") { IsNeeded = true },
                new ScriptInput("size", "number", "How large its spots are, in metres.") { Default = "1", Min = 0.001 }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.Color, "color", "A colour from its amounts of light.",
            [
                new ScriptInput("red", "number", "From 0 to 1.") { Default = "0", Min = 0 },
                new ScriptInput("green", "number", "From 0 to 1.") { Default = "0", Min = 0 },
                new ScriptInput("blue", "number", "From 0 to 1.") { Default = "0", Min = 0 }
            ], [new ScriptPin("result", "color")]),
        new(ScriptOperation.PartsOfColor, "parts-of-color", "The amounts of light in a colour.",
            [
                new ScriptInput("color", "color", "The colour.") { IsNeeded = true }
            ], [new ScriptPin("red", "number"), new ScriptPin("green", "number"), new ScriptPin("blue", "number")]),
        new(ScriptOperation.Place, "place", "A place from three numbers.",
            [
                new ScriptInput("east", "number", "In metres.") { Default = "0" },
                new ScriptInput("up", "number", "In metres.") { Default = "0" },
                new ScriptInput("south", "number", "In metres.") { Default = "0" }
            ], [new ScriptPin("result", "place")]),
        new(ScriptOperation.PartsOfPlace, "parts-of-place", "The three numbers of a place.",
            [
                new ScriptInput("place", "place", "The place.") { IsNeeded = true }
            ], [new ScriptPin("east", "number"), new ScriptPin("up", "number"), new ScriptPin("south", "number")]),
        new(ScriptOperation.Distance, "distance", "How far two places are from each other, in metres.",
            [
                new ScriptInput("a", "place", "The first.") { IsNeeded = true },
                new ScriptInput("b", "place", "The second.") { IsNeeded = true }
            ], [new ScriptPin("result", "number")]),
        new(ScriptOperation.If, "if", "Goes one way or the other.",
            [
                new ScriptInput("is", "truth", "Which way.") { Default = "false" }
            ], [], ["yes", "no"]),
        new(ScriptOperation.Repeat, "repeat", "Does something several times, one after the other.",
            [
                new ScriptInput("times", "whole", "How often.") { Default = "1" }
            ], [new ScriptPin("number", "whole", null, "Which round it is. The first is 1.")], ["each", "after"]),
        new(ScriptOperation.RepeatWhile, "repeat-while", "Does something as long as something is true. It looks before every round.",
            [
                new ScriptInput("is", "truth", "Whether to go on.") { Default = "false" }
            ], [new ScriptPin("number", "whole", null, "Which round it is. The first is 1.")], ["each", "after"]),
        new(ScriptOperation.ForEach, "for-each", "Does something with everything in a list, one after the other.",
            [
                new ScriptInput("list", "list of any", "The list.") { IsNeeded = true },
                new ScriptInput(ScriptOperationInfo.Called, "text", "A name for the round that is about this thing. Its chance and the names of its pieces come from that instead of its number, so they stay when others are added or gone. It can use what the round is about.") { Default = "\"\"" }
            ], [new ScriptPin("item", "any", null, "What it is about in this round."), new ScriptPin("number", "whole", null, "Which round it is. The first is 1.")], ["each", "after"]),
        new(ScriptOperation.Image, "image", "The colour of a picture at a place on a face. The picture goes on in all directions. Only for a surface.",
            [
                new ScriptInput("file", "text", "A picture in the project, such as \"textures/wood.png\".") { IsNeeded = true },
                new ScriptInput("on", "place", "Where on the face: \"on\" of the box \"point\".") { IsNeeded = true },
                new ScriptInput("width", "number", "How many metres the picture covers.") { Default = "1", Min = 0.001 },
                new ScriptInput("height", "number", "How many metres the picture covers.") { Default = "1", Min = 0.001 }
            ], [new ScriptPin("result", "color")])
    ];

    public static ScriptOperationInfo? Find(string name)
    {
        return All.FirstOrDefault(operation => operation.Name == name);
    }

    private static IEnumerable<ScriptInput> Eight()
    {
        return "abcdefgh".Select(letter => new ScriptInput(letter.ToString(), "truth", "One of up to eight. Only those that are set or have a wire count.") { IsLazy = true });
    }
}
