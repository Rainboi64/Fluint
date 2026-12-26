//
// ItemChange.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Properties;

/// <summary>What setting a property does to an item. Whoever has the item carries it out: an edit writes it into the level, and a level that plays only shows it.</summary>
public abstract record ItemChange
{
    private ItemChange()
    {
    }

    /// <summary>It is somewhere else, see <see cref="IItem.Place" />.</summary>
    public sealed record Put(Pose Place) : ItemChange;

    /// <summary>It is this large now, and its middle stays.</summary>
    public sealed record Grow(Vector3 Size) : ItemChange;

    public sealed record Paint(string Material) : ItemChange;

    public sealed record Hide(bool IsHidden) : ItemChange;

    /// <summary>It has another class, or other values of it.</summary>
    public sealed record Act(string Class, PropertyMap Properties) : ItemChange;

    /// <summary>It has a component with these values. Null when it no longer has it.</summary>
    /// <param name="Type">Which component.</param>
    /// <param name="Value">With its values.</param>
    /// <param name="Ends">A component that no longer counts, as long as the level plays.</param>
    public sealed record Have(Type Type, object? Value, Type? Ends = null) : ItemChange;
}
