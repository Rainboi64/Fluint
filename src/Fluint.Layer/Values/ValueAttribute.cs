//
// ValueAttribute.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Runtime.CompilerServices;

namespace Fluint.Layer.Values;

/// <summary>
///     Says what one value of a record or class means and what it may be. It is the one way in Fluint to describe a value that
///     somebody can set: a part of a material, the setting of a box in a flow, the setting of a tool.
/// </summary>
/// <remarks>
///     It goes on a property, or on the parameter of a record, which is the same thing. The type and the default are those in
///     the code; <see cref="DescribedValues" /> reads all of it. Types: every kind of number, <c>bool</c>, <c>string</c>,
///     enumerations and <see cref="Levels.MaterialColor" />. With a <c>?</c>, or a text that is null, the value may be missing.
/// </remarks>
/// <example>
///     <code>
///     public record struct Burnable(
///         [Value("How well it burns.", Min = 0, Max = 1, Step = 0.01)] float Burns = 0,
///         [Value("How long it burns.", Min = 1, Unit = "s")] int Seconds = 3);
///     </code>
/// </example>
/// <param name="description">One or two sentences, shown as a hint and told to agents.</param>
/// <param name="line">Leave it out. The compiler fills in the line in the source, which gives properties their order.</param>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class ValueAttribute(string description, [CallerLineNumber] int line = 0) : Attribute
{
    public string Description
    {
        get;
    } = description;

    public int Line
    {
        get;
    } = line;

    /// <summary>What it is called on the screen. Without it, the name in words: <c>MaxHeat</c> is "Max heat".</summary>
    public string? Title
    {
        get;
        set;
    }

    /// <summary>The smallest number allowed. NaN, as when it is left out, for none.</summary>
    public double Min
    {
        get;
        set;
    } = double.NaN;

    /// <summary>The largest number allowed. NaN, as when it is left out, for none.</summary>
    public double Max
    {
        get;
        set;
    } = double.NaN;

    /// <summary>How much one point of a drag changes the number. Without it the number is only typed.</summary>
    public double Step
    {
        get;
        set;
    } = double.NaN;

    /// <summary>Of a number, such as "m" or "s". A person may type it after the number.</summary>
    public string? Unit
    {
        get;
        set;
    }

    /// <summary>For a text that is the path of a file in the project: the endings it may have, such as <c>".png"</c>.</summary>
    public string[]? Files
    {
        get;
        set;
    }

    /// <summary>For a text: how many characters it may have.</summary>
    public int Longest
    {
        get;
        set;
    } = DescribedValues.LongestText;

    /// <summary>
    ///     For a text that names something only the owner of the value knows, such as <c>"layer"</c> for a layer of a flow. The
    ///     owner tells <see cref="DescribedValues.Of" /> what there is at the moment.
    /// </summary>
    public string? ChoicesFrom
    {
        get;
        set;
    }
}
