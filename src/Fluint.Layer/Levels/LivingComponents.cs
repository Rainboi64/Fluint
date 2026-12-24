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

/// <summary>What a person can give a flow to grow from.</summary>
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
/// <param name="Height">How high it may become, in metres. 0 leaves that to the flow.</param>
/// <param name="IsLine">The points are a line and do not go around an area.</param>
[Component("fluint.grown-from")]
public readonly record struct GrownFrom(ImmutableArray<Vector3> Points, float Height, bool IsLine = false)
{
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

/// <summary>
///     The object stands for one piece of the living object that it is a <see cref="GroupMember" /> of. What it has itself, such as
///     a <see cref="Pose" />, a <see cref="PrefabLink" />, a <see cref="SolidShape" /> or a <see cref="PieceMaterial" />, replaces
///     that of the piece; the rest still grows.
/// </summary>
/// <param name="Piece">Which one. When nothing with this name grows any more, the object stays and is lost until it does.</param>
/// <param name="IsRemoved">There is nothing in its place.</param>
[Component("fluint.by-hand")]
public readonly record struct ByHand(PieceName Piece, bool IsRemoved = false);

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
