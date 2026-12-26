//
// IItemPart.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Values;

namespace Fluint.Layer.Properties;

/// <summary>
///     A component that somebody can give to something and take away again, and whose values are properties. The values themselves are described with
///     <see cref="ValueAttribute" />, as everywhere. A component that does not have this only has properties where it is there.
/// </summary>
/// <remarks>It is asked on the default of the component, so nothing here may look at its own values.</remarks>
public interface IItemPart
{
    /// <summary>What it is called on the screen, in English.</summary>
    string Title
    {
        get;
    }

    /// <summary>What it does, as a sentence.</summary>
    string About
    {
        get;
    }

    /// <summary>Whether an item can have it.</summary>
    bool Fits(IItem item);

    /// <summary>What a value is for this item, when that depends on it: a hinge counts in degrees and a slider in metres.</summary>
    ValueInfo Describe(ValueInfo value, IItem item)
    {
        return value;
    }

    /// <summary>Why a value cannot be changed while the level plays, as a sentence, or null when it can.</summary>
    /// <param name="value">Its name, or null for whether the item has the part at all.</param>
    string? WhyFixed(string? value)
    {
        return null;
    }

    /// <summary>The part that no longer counts while the level plays when this value is set: a motor that gets a speed does not go to its place any more.</summary>
    Type? Ends(string value, IItem item)
    {
        return null;
    }
}
