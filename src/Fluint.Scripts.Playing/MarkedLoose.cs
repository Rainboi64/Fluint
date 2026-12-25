//
// MarkedLoose.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Scripts.Playing;

/// <summary>What in a prefab is marked as loose, read once for all copies that are made.</summary>
internal static class MarkedLoose
{
    // The same object means the same content.
    private static readonly ConditionalWeakTable<PrefabContent, Marks> _known = [];

    /// <param name="PieceOf">The object or group that each loose object falls with.</param>
    /// <param name="Pieces">How many loose pieces there are, with those in copies inside.</param>
    /// <param name="IsWhole">All of it is one piece.</param>
    /// <param name="NeedsParts">Its parts have to be known one by one, because they go their own ways.</param>
    public sealed record Marks(IReadOnlyDictionary<Entity, Entity> PieceOf, int Pieces, bool IsWhole, bool NeedsParts);

    public static int In(PrefabContent content)
    {
        return Of(content).Pieces;
    }

    public static Marks Of(PrefabContent content)
    {
        return _known.GetValue(content, Read);
    }

    private static Marks Read(PrefabContent content)
    {
        var pieceOf = new Dictionary<Entity, Entity>();
        if (content.Source is not { } source)
        {
            return new Marks(pieceOf, 0, false, false);
        }

        var marks = new LooseMarks(source);
        var (inside, still) = (0, false);
        foreach (var entity in source.Objects())
        {
            // Points and hidden things fall with nobody, and hold nothing.
            if (source.IsHidden(entity) || !source.PiecesOf(entity).Any(piece => !piece.IsPoint))
            {
                continue;
            }

            if (marks.PieceOf(entity) is { } piece)
            {
                pieceOf.Add(entity, piece);
                continue;
            }

            still = true;
            inside += source.ContentOf(entity) is { Path.Length: > 0 } inner ? Of(inner).Pieces : 0;
        }

        var own = pieceOf.Values.Distinct().Count();
        var isWhole = own == 1 && !still;
        return new Marks(pieceOf, own + inside, isWhole, !isWhole && own + inside > 0);
    }
}
