//
// LivingComponents.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

// A living object is grown by a flow. The level has only the recipe; the pieces are in LevelGrowths and are never saved.

/// <summary>The object is alive: a flow grows it, again whenever this, the flow or a box in it changes.</summary>
/// <param name="Flow">The file, for example <c>flows/tree.flow</c>.</param>
/// <param name="Seed">Decides everything that is left to chance.</param>
/// <param name="Settings">Those of the flow that are not left at their defaults.</param>
[Component("fluint.grown")]
public readonly record struct Grown(string Flow, int Seed, PropertyMap Settings)
{
    // A file can leave out what a type says is always there.
    public string Flow
    {
        get => field ?? "";
        init;
    } = Flow;

    public PropertyMap Settings
    {
        get => field ?? PropertyMap.Empty;
        init;
    } = Settings;
}

/// <summary>What it grows from, relative to its <see cref="Pose" />, so that moving it does not grow it again.</summary>
/// <param name="Outline">One point for something like a tree, several for the ground it covers.</param>
/// <param name="Height">How high it may become, in metres. 0 leaves that to the flow.</param>
[Component("fluint.grown-from")]
public readonly record struct GrownFrom(ImmutableArray<Vector3> Outline, float Height)
{
    public ImmutableArray<Vector3> Outline
    {
        get => field.IsDefault ? [] : field;
        init;
    } = Outline;

    public static GrownFrom Point => new([Vector3.Zero], 0);

    [JsonIgnore]
    public LevelBounds Bounds => LevelBounds.Around(Outline) is not { } flat ? default : new LevelBounds(flat.Min, flat.Max + new Vector3(0, Height, 0));

    // An array compares by where it is in memory, and undo needs "exactly the value I left".
    public bool Equals(GrownFrom other)
    {
        return Height.Equals(other.Height) && Outline.Length == other.Outline.Length && Outline.Zip(other.Outline).All(pair => Exact.Same(pair.First, pair.Second));
    }

    public override int GetHashCode()
    {
        return Outline.Aggregate(Height.GetHashCode(), (hash, point) => HashCode.Combine(hash, Exact.Hash(point)));
    }
}

/// <summary>
///     The object stands for one piece of the living object that it is a <see cref="GroupMember" /> of. What it has itself, such as
///     a <see cref="Pose" />, a <see cref="PrefabLink" />, a <see cref="SolidShape" /> or a <see cref="PieceMaterial" />, replaces
///     that of the piece; the rest still grows. What grows on the piece, by its name, belongs to this object too: it goes where the
///     object goes, and is gone when the piece is removed.
/// </summary>
/// <param name="Piece">Which one. When nothing with this name grows any more, the object stays and is lost until it does.</param>
/// <param name="IsRemoved">There is nothing in its place, and nothing on it. The name can then also be one that only pieces further out begin with.</param>
[Component("fluint.by-hand")]
public readonly record struct ByHand(PieceName Piece, bool IsRemoved = false);

/// <summary>What has become of a piece that was changed by hand.</summary>
public enum ChangeState
{
    Shown,

    /// <summary>Somebody took it away.</summary>
    Removed,

    /// <summary>Somebody took away what it grows on. It comes back together with that.</summary>
    RemovedWithParent,

    /// <summary>Nothing with its name grows any more.</summary>
    Lost
}

/// <summary>What a piece is made of instead. Only together with <see cref="ByHand" />.</summary>
[Component("fluint.piece-material")]
public readonly record struct PieceMaterial(string Material)
{
    public string Material
    {
        get => field ?? "";
        init;
    } = Material;
}
