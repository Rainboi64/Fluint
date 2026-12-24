//
// IGrower.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>Grows the living objects of a level in the background.</summary>
/// <remarks>Whoever shows a level calls <see cref="IPrefabs.Update" />, which calls this one.</remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IGrower : IModule
{
    /// <summary>
    ///     Starts to grow what is new or was changed, gives up what is out of date, and puts what is ready into
    ///     <see cref="LevelDocument.Growths" />. The level does not count as changed by it. Costs next to nothing when nothing happened.
    /// </summary>
    /// <returns>Whether something has another form now.</returns>
    bool Update(LevelDocument document);

    /// <summary>Waits until everything that <see cref="Update" /> has started is grown, but not longer than this.</summary>
    /// <returns>Whether nothing grows any more. The next <see cref="Update" /> then shows it.</returns>
    bool Wait(LevelDocument document, TimeSpan patience);
}

/// <summary>A piece as the flow has grown it: a box, or a copy of a prefab. It is no object of the level.</summary>
/// <param name="Name">No other piece of the same living object has it.</param>
/// <param name="Pose">Relative to the living object. The position is the middle of its underside, and up is its own Y axis.</param>
/// <param name="Size">In metres. For a prefab: how many times as large as the prefab.</param>
/// <param name="Prefab">The file of the prefab, or empty for a box.</param>
/// <param name="Material">The material of a box, or empty.</param>
public readonly record struct Piece(PieceName Name, Pose Pose, Vector3 Size, string Prefab, string Material)
{
    // Vector3.Equals treats nearly equal numbers as equal.
    public bool Equals(Piece other)
    {
        return Name == other.Name && Pose.Equals(other.Pose) && Exact.Same(Size, other.Size) && Prefab == other.Prefab && Material == other.Material;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Name, Pose, Exact.Hash(Size), Prefab, Material);
    }
}

/// <summary>How far a living object is.</summary>
public sealed record Growth
{
    /// <summary>The last whole form, or while it grows for the first time, what there is so far. Without what was changed by hand.</summary>
    public ImmutableArray<Piece> Pieces
    {
        get;
        init;
    } = [];

    /// <summary>From 0 to 1, which means that <see cref="Pieces" /> is what the recipe says. It is a guess: a flow does not know how long it will take.</summary>
    public double Progress
    {
        get;
        init;
    }

    /// <summary>Why it could not grow, or null. The last whole form stays.</summary>
    public string? Problem
    {
        get;
        init;
    }

    /// <summary>What was changed by hand and does not grow any more.</summary>
    public IReadOnlyList<PieceName> Lost
    {
        get;
        init;
    } = [];

    /// <summary>How many things went through every wire of the flow while it grew, to look at.</summary>
    public IReadOnlyList<FlowWireStatus> Wires
    {
        get;
        init;
    } = [];

    /// <summary>What <see cref="Pieces" /> has grown from, as a short text, or null when it was never whole.</summary>
    public string? Recipe
    {
        get;
        init;
    }

    /// <summary>What the flow asked about the things it grows on, in a fixed order. Kept for the moment when one of them is deleted.</summary>
    public ImmutableArray<SurfaceQuestion> Asked
    {
        get;
        init;
    } = [];

    public bool IsGrowing => Progress < 1 && Problem == null;

    // Worked out once for every list of pieces. An array is the same one when it is at the same place in memory.
    private (ImmutableArray<Piece> Of, Solid?[] Boxes, Dictionary<string, int> Places, IReadOnlyList<string> Files) _prepared;

    /// <summary>
    ///     Makes the shapes of all boxes. That takes longer than anything else about showing them, so the grower does it in the
    ///     background before anybody asks.
    /// </summary>
    public Growth Prepare()
    {
        if (_prepared.Of != Pieces || _prepared.Boxes == null)
        {
            var places = new Dictionary<string, int>(Pieces.Length, StringComparer.Ordinal);
            for (var i = 0; i < Pieces.Length; i++)
            {
                places.TryAdd(Pieces[i].Name.Path, i);
            }

            _prepared = (Pieces, BoxesOf(Pieces), places, [.. Pieces.Select(piece => piece.Prefab).Where(prefab => prefab.Length > 0).Distinct()]);
        }

        return this;
    }

    public bool TryFind(string name, out Piece piece)
    {
        var found = Prepare()._prepared.Places.TryGetValue(name, out var place);
        piece = found ? Pieces[place] : default;
        return found;
    }

    /// <summary>The piece that a part belongs to: a copy of a prefab consists of several, named after it. Null when there is none.</summary>
    public PieceName? PieceOf(string part)
    {
        ArgumentNullException.ThrowIfNull(part);
        while (!Has(part))
        {
            if (part.LastIndexOf('/') is not (> 0 and var slash))
            {
                return null;
            }

            part = part[..slash];
        }

        return new PieceName(part);
    }

    /// <summary>How many pieces grow on this one, on those too.</summary>
    public int CountOn(PieceName name)
    {
        var count = 0;
        foreach (var piece in Pieces)
        {
            count += piece.Name.IsOn(name) ? 1 : 0;
        }

        return count;
    }

    internal bool Has(string name)
    {
        return Prepare()._prepared.Places.ContainsKey(name);
    }

    internal IReadOnlyList<string> Files => Prepare()._prepared.Files;

    internal Solid?[] Boxes()
    {
        return Prepare()._prepared.Boxes;
    }

    /// <summary>By place in the list: the shape of a box, or null for a prefab. Those of the same size and material are one object.</summary>
    internal static Solid?[] BoxesOf(ImmutableArray<Piece> pieces)
    {
        var known = new Dictionary<(float, float, float, string), Solid>();
        var boxes = new Solid?[pieces.Length];
        for (var i = 0; i < boxes.Length; i++)
        {
            var piece = pieces[i];
            if (piece.Prefab.Length > 0)
            {
                continue;
            }

            var key = (piece.Size.X, piece.Size.Y, piece.Size.Z, piece.Material);
            if (!known.TryGetValue(key, out var box))
            {
                known.Add(key, box = BoxOf(piece));
            }

            boxes[i] = box;
        }

        return boxes;
    }

    /// <summary>The block that a piece without a prefab is.</summary>
    public static Solid BoxOf(in Piece piece)
    {
        var size = piece.Size;
        return PrefabContent.Box(new LevelBounds(new Vector3(-size.X / 2, 0, -size.Z / 2), new Vector3(size.X / 2, size.Y, size.Z / 2)), piece.Material);
    }
}
