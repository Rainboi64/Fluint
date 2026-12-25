//
// ObjectScripts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Scripts;

/// <summary>The scripts that an object or a group has. They run while the level plays, see <see cref="ILevelScripts" />.</summary>
/// <remarks>
///     A prefab is an actor by this alone: scripts on what is in it run for every copy, each with variables of its own.
/// </remarks>
/// <param name="Items">In the order in which they run.</param>
[Component("fluint.scripts")]
public readonly record struct ObjectScripts(ImmutableArray<ObjectScript> Items)
{
    public const int Most = 16;

    // A file can leave out what a type says is always there.
    public ImmutableArray<ObjectScript> Items
    {
        get => field.IsDefault ? [] : field;
        init;
    } = Items;

    // An array compares by where it is in memory, and undo needs "exactly the value I left".
    public bool Equals(ObjectScripts other)
    {
        return Items.AsSpan().SequenceEqual(other.Items.AsSpan());
    }

    public override int GetHashCode()
    {
        return Items.Aggregate(0, HashCode.Combine);
    }
}

/// <param name="Path">The file, for example <c>scripts/door.script</c>.</param>
/// <param name="Settings">Those of the script that are not left at their defaults.</param>
public sealed record ObjectScript(string Path, PropertyMap Settings)
{
    public string Path
    {
        get => field ?? "";
        init;
    } = Path;

    public PropertyMap Settings
    {
        get => field ?? PropertyMap.Empty;
        init;
    } = Settings;
}

/// <summary>On a copy of a prefab: what it sets differently from the prefab, for the scripts in it.</summary>
/// <param name="Values">
///     By the name of the setting, which counts for every script in the copy that has one, or by the name of an object in the prefab and that of the setting: <c>leaf/Speed</c>.
///     That one goes first.
/// </param>
[Component("fluint.copy-settings")]
public readonly record struct CopySettings(PropertyMap Values)
{
    public PropertyMap Values
    {
        get => field ?? PropertyMap.Empty;
        init;
    } = Values;
}
