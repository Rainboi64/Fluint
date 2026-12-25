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

// A living object is grown by a script. The level has only the recipe; the pieces are in LevelGrowths and are never saved.

/// <summary>The object is alive: a script grows it, again whenever this, the script or a box in it changes.</summary>
/// <param name="Script">The file, for example <c>scripts/tree.script</c>.</param>
/// <param name="Seed">Decides everything that is left to chance.</param>
/// <param name="Settings">Those of the script that are not left at their defaults.</param>
[Component("fluint.grown")]
public readonly record struct Grown(string Script, int Seed, PropertyMap Settings)
{
    // A file can leave out what a type says is always there.
    public string Script
    {
        get => field ?? "";
        init;
    } = Script;

    /// <summary>Levels from before there were scripts have the file under this name. It is only read, and never written.</summary>
    [JsonPropertyName("flow")]
    public string? FromBefore
    {
        get => null;
        init => Script = value ?? Script;
    }

    public PropertyMap Settings
    {
        get => field ?? PropertyMap.Empty;
        init;
    } = Settings;
}

/// <summary>What a person can give a script to grow from.</summary>
public enum StrokeKind
{
    Point,
    Line,

    /// <summary>An outline.</summary>
    Area,

    /// <summary>An outline with a height.</summary>
    Volume
}

/// <summary>What it grows from, relative to its <see cref="Pose" />, so that moving it does not grow it again.</summary>
/// <param name="Points">One point, the points of a line from its beginning to its end, or the corners of an area.</param>
/// <param name="Height">How high it may become, in metres. 0 leaves that to the script.</param>
/// <param name="IsLine">The points are a line and do not go around an area.</param>
[Component("fluint.grown-from")]
public readonly record struct GrownFrom(ImmutableArray<Vector3> Points, float Height, bool IsLine = false)
{
    /// <summary>It is what a person draws, and it goes to everybody in a shared level.</summary>
    public const int MostPoints = 256;

    // Files had this name before there were lines.
    [JsonPropertyName("outline")]
    public ImmutableArray<Vector3> Points
    {
        get => field.IsDefault ? [] : field;
        init;
    } = Points;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsLine
    {
        get;
        init;
    } = IsLine;

    public static GrownFrom Point => new([Vector3.Zero], 0);

    [JsonIgnore]
    public StrokeKind Kind => Points.Length < 2 ? StrokeKind.Point : IsLine ? StrokeKind.Line : Height > 0 ? StrokeKind.Volume : StrokeKind.Area;

    [JsonIgnore]
    public LevelBounds Bounds => LevelBounds.Around(Points) is not { } flat ? default : new LevelBounds(flat.Min, flat.Max + new Vector3(0, Height, 0));

    // An array compares by where it is in memory, and undo needs "exactly the value I left".
    public bool Equals(GrownFrom other)
    {
        return Height.Equals(other.Height) && IsLine == other.IsLine && Points.Length == other.Points.Length && Points.Zip(other.Points).All(pair => Exact.Same(pair.First, pair.Second));
    }

    public override int GetHashCode()
    {
        return Points.Aggregate(HashCode.Combine(Height, IsLine), (hash, point) => HashCode.Combine(hash, Exact.Hash(point)));
    }
}

/// <summary>What it grows on. When one of them gets another form or place, it grows again.</summary>
/// <param name="Things">
///     Any objects: other living ones, blocks, copies, groups. One that was deleted stays in the list, so that undo brings the link
///     back; until then <see cref="GrownOnGone" /> stands for it.
/// </param>
[Component("fluint.grown-on")]
public readonly record struct GrownOn(ImmutableArray<StableId> Things)
{
    public ImmutableArray<StableId> Things
    {
        get => field.IsDefault ? [] : field;
        init;
    } = Things;

    public bool Equals(GrownOn other)
    {
        return Things.AsSpan().SequenceEqual(other.Things.AsSpan());
    }

    public override int GetHashCode()
    {
        return Things.Aggregate(0, HashCode.Combine);
    }
}

/// <summary>What is left of things that it grew on and that were deleted. Only used as long as they are not there.</summary>
[Component("fluint.grown-on-gone")]
public readonly record struct GrownOnGone(ImmutableArray<GoneThing> Things)
{
    /// <summary>For all things together. It is saved with the level and sent to everybody.</summary>
    public const int MostPlaces = 2 * GoneThing.MostPlaces;

    public ImmutableArray<GoneThing> Things
    {
        get => field.IsDefault ? [] : field;
        init;
    } = Things;

    public bool Equals(GrownOnGone other)
    {
        return Things.AsSpan().SequenceEqual(other.Things.AsSpan());
    }

    public override int GetHashCode()
    {
        return Things.Aggregate(0, HashCode.Combine);
    }
}

/// <summary>
///     All that a script had asked about a thing before it was deleted. With the same answers it grows into the same form, also after
///     the level was saved and opened. A new question gets the answer of the nearest old one.
/// </summary>
/// <param name="Id">The thing in <see cref="GrownOn" />.</param>
/// <param name="Name">What it was called.</param>
/// <param name="Places">Relative to the object that grows. At most <see cref="MostPlaces" />.</param>
public sealed record GoneThing(StableId Id, string Name, ImmutableArray<SurfaceQuestion> Places)
{
    // It is saved, and sent to everybody in a shared level.
    public const int MostPlaces = 2000;

    public string Name
    {
        get;
        init;
    } = Name ?? "";

    public ImmutableArray<SurfaceQuestion> Places
    {
        get => field.IsDefault ? [] : field;
        init;
    } = Places;

    public bool Equals(GoneThing? other)
    {
        return other is not null && Id == other.Id && Name == other.Name && Places.AsSpan().SequenceEqual(other.Places.AsSpan());
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Id, Name, Places.Length);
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
