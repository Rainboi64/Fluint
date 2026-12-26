//
// ItemParts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Properties;

namespace Fluint.Layer.Playing;

/// <summary>Where the components of an object are.</summary>
/// <param name="Document">The level, or the document inside of a prefab.</param>
/// <param name="Entity">What it is there.</param>
public sealed record ItemSource(LevelDocument Document, Entity Entity)
{
    private Vector3? _size;

    /// <inheritdoc cref="IItem.Size" />
    public Vector3 Size => _size ??= new LevelItem(Document, Entity).Size;

    public bool Equals(ItemSource? other)
    {
        return other != null && ReferenceEquals(Document, other.Document) && Entity == other.Entity;
    }

    public override int GetHashCode()
    {
        return Entity.GetHashCode();
    }
}

/// <summary>The components of an object that are not what they are in the level, while it plays. It never changes.</summary>
public sealed class ItemParts : IEquatable<ItemParts>
{
    private readonly ImmutableArray<(Type Type, object? Value)> _all;

    private ItemParts(ImmutableArray<(Type, object?)> all)
    {
        _all = all;
    }

    public static ItemParts None
    {
        get;
    } = new([]);

    /// <summary>In the order in which they were changed first. Without a value the object does not have it any more.</summary>
    public IReadOnlyList<(Type Type, object? Value)> All => _all;

    /// <param name="type">The type of the component.</param>
    /// <param name="value">What it is now, or null when it is gone.</param>
    public ItemParts With(Type type, object? value)
    {
        for (var i = 0; i < _all.Length; i++)
        {
            if (_all[i].Type == type)
            {
                return Equals(_all[i].Value, value) ? this : new ItemParts(_all.SetItem(i, (type, value)));
            }
        }

        return new ItemParts(_all.Add((type, value)));
    }

    /// <summary>What was changed about one component.</summary>
    /// <param name="part">Its values, when it is there.</param>
    /// <param name="isThere">Whether the object has it.</param>
    /// <returns>False when it is as in the level.</returns>
    public bool Knows<T>(out T part, out bool isThere) where T : struct
    {
        foreach (var (type, value) in _all)
        {
            if (type == typeof(T))
            {
                (part, isThere) = (value is T own ? own : default, value != null);
                return true;
            }
        }

        (part, isThere) = (default, false);
        return false;
    }

    public bool Equals(ItemParts? other)
    {
        return ReferenceEquals(this, other) || (other != null && _all.AsSpan().SequenceEqual(other._all.AsSpan()));
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as ItemParts);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var one in _all)
        {
            hash.Add(one);
        }

        return hash.ToHashCode();
    }
}
