//
// JointKeys.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;

namespace Fluint.Layer.Machines;

/// <summary>What a key does to a joint.</summary>
public enum KeyDoes
{
    /// <summary>Its motor runs at a speed: turns per minute for a hinge, metres per second for a slider.</summary>
    Speed,

    /// <summary>Its motor goes to a place and holds it: degrees for a hinge, metres for a slider.</summary>
    Place,

    /// <summary>It gets friction, as from a brake: N·m for a hinge, N for a slider.</summary>
    Friction
}

/// <summary>One key of a joint.</summary>
/// <param name="Key">Which one. It does something as long as it is held.</param>
/// <param name="Does">What it changes.</param>
/// <param name="Value">To what. What several held keys want of the same thing is added up, so A and D together steer straight on.</param>
public readonly record struct JointKey(Key Key, KeyDoes Does, float Value)
{
    /// <summary>Whether a level can have this key. Esc always gives the keyboard back, and what is pressed with Cmd or Ctrl belongs to the program.</summary>
    public static bool IsFree(Key key)
    {
        return key is not (Key.Unknown or Key.Escape or Key.LeftControl or Key.RightControl or Key.LeftSuper or Key.RightSuper);
    }
}

/// <summary>
///     Which keys move a hinge or a slider while the level plays and somebody has taken its machine over, see <see cref="ILevelKeys" />. When none of them is held, the
///     joint does what the level says.
/// </summary>
/// <param name="Items">Each pair of a key and what it does is there once.</param>
[Component("fluint.joint_keys")]
public readonly record struct JointKeys(ImmutableArray<JointKey> Items)
{
    public const int Most = 32;

    // A file can leave out what a type says is always there.
    public ImmutableArray<JointKey> Items
    {
        get => field.IsDefault ? [] : field;
        init;
    } = Items;

    // An array compares by where it is in memory, and undo needs "exactly the value I left".
    public bool Equals(JointKeys other)
    {
        return Items.AsSpan().SequenceEqual(other.Items.AsSpan());
    }

    public override int GetHashCode()
    {
        return Items.Aggregate(0, HashCode.Combine);
    }

    /// <summary>The same with one key more, or with another value for it.</summary>
    public JointKeys With(JointKey key)
    {
        for (var i = 0; i < Items.Length; i++)
        {
            if (Items[i].Key == key.Key && Items[i].Does == key.Does)
            {
                return new JointKeys(Items.SetItem(i, key));
            }
        }

        return new JointKeys(Items.Add(key));
    }

    /// <summary>The same without a key.</summary>
    /// <param name="key">Which one.</param>
    /// <param name="does">Only what it does there, or null for all that it does.</param>
    public JointKeys Without(Key key, KeyDoes? does = null)
    {
        return new JointKeys(Items.RemoveAll(item => item.Key == key && (does == null || item.Does == does)));
    }
}
