//
// SolidTopology.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Fluint.Layer.Levels.Geometry;

/// <summary>An edge: the two vertices it joins, smaller id first, so both faces beside it name it the same way.</summary>
public readonly record struct SolidEdge : IComparable<SolidEdge>
{
    public SolidEdge(int a, int b)
    {
        (A, B) = a < b ? (a, b) : (b, a);
    }

    public int A
    {
        get;
    }

    public int B
    {
        get;
    }

    public int CompareTo(SolidEdge other)
    {
        return A != other.A ? A.CompareTo(other.A) : B.CompareTo(other.B);
    }

    public override string ToString()
    {
        return $"{A}-{B}";
    }
}

/// <summary>One side of an edge, as one face walks along it from <see cref="From" /> to <see cref="To" />.</summary>
/// <param name="From">Vertex id.</param>
/// <param name="To">Vertex id.</param>
/// <param name="FaceId">The face this half belongs to.</param>
/// <param name="Next">Index of the half-edge that follows in the same face.</param>
/// <param name="Twin">
///     Index of the half-edge of the neighbouring face, which runs the other way, or -1 when there is no neighbour
///     or more than one.
/// </param>
public readonly record struct SolidHalfEdge(int From, int To, int FaceId, int Next, int Twin);

/// <summary>
///     The neighbourhood of a solid's vertices, edges and faces: a <i>half-edge</i> structure.
/// </summary>
/// <remarks>
///     Every edge between two faces is stored as two half-edges in opposite directions, one per face. Following
///     <c>Next</c> walks around a face; jumping to <c>Twin</c> crosses to its neighbour. It is calculated from the
///     solid and never edited, so it cannot disagree with it. A face with a hole walks the bridge to it in both
///     directions, so there a half-edge and its twin belong to the same face.
/// </remarks>
public sealed class SolidTopology
{
    private readonly Dictionary<int, int> _firstOfFace = [];

    internal SolidTopology(Solid solid)
    {
        var halfEdges = new List<SolidHalfEdge>();
        var byDirection = new Dictionary<(int, int), List<int>>();

        foreach (var face in solid.Faces)
        {
            var first = halfEdges.Count;
            _firstOfFace.Add(face.Id, first);
            for (var i = 0; i < face.Vertices.Length; i++)
            {
                var from = face.Vertices[i];
                var to = face.Vertices[(i + 1) % face.Vertices.Length];
                if (!byDirection.TryGetValue((from, to), out var list))
                {
                    byDirection.Add((from, to), list = []);
                }

                list.Add(halfEdges.Count);
                halfEdges.Add(new SolidHalfEdge(from, to, face.Id, first + (i + 1) % face.Vertices.Length, -1));
            }
        }

        var open = new List<SolidEdge>();
        var crowded = new List<SolidEdge>();
        var inconsistent = new List<SolidEdge>();
        var edges = new SortedSet<SolidEdge>();
        foreach (var ((from, to), list) in byDirection)
        {
            var edge = new SolidEdge(from, to);
            var opposite = byDirection.TryGetValue((to, from), out var others) ? others : [];
            if (list.Count == 1 && opposite.Count == 1)
            {
                halfEdges[list[0]] = halfEdges[list[0]] with { Twin = opposite[0] };
            }

            if (list.Count == 1 && opposite.Count == 1 && halfEdges[list[0]].FaceId == halfEdges[opposite[0]].FaceId)
            {
                continue; // The bridge from the outline of a face to a hole in it is no edge of the solid.
            }

            if (!edges.Add(edge))
            {
                continue; // Seen from the other direction already.
            }

            switch (list.Count + opposite.Count)
            {
                case 1:
                    open.Add(edge);
                    break;
                case 2 when opposite.Count == 0:
                    inconsistent.Add(edge);
                    break;
                case > 2:
                    crowded.Add(edge);
                    break;
            }
        }

        HalfEdges = [.. halfEdges];
        Edges = [.. edges];
        OpenEdges = [.. open.Order()];
        CrowdedEdges = [.. crowded.Order()];
        InconsistentEdges = [.. inconsistent.Order()];
        Shells = FindShells(solid);
    }

    public ImmutableArray<SolidHalfEdge> HalfEdges
    {
        get;
    }

    /// <summary>Every edge once, sorted. The bridges between a face's outline and its holes are not edges.</summary>
    public ImmutableArray<SolidEdge> Edges
    {
        get;
    }

    /// <summary>Edges with a face on one side only: the rim of a hole. A solid without any is <i>closed</i>.</summary>
    public ImmutableArray<SolidEdge> OpenEdges
    {
        get;
    }

    /// <summary>Edges with more than two faces, where "the other side" has no single answer (<i>non-manifold</i>).</summary>
    public ImmutableArray<SolidEdge> CrowdedEdges
    {
        get;
    }

    /// <summary>Edges that both neighbours walk in the same direction, so one of the two faces is the wrong way round.</summary>
    public ImmutableArray<SolidEdge> InconsistentEdges
    {
        get;
    }

    /// <summary>The connected pieces, as lists of face ids. Two cubes in one solid are two shells.</summary>
    public ImmutableArray<ImmutableArray<int>> Shells
    {
        get;
    }

    /// <summary>Every edge has exactly two faces that agree about the outside, so the solid has a volume.</summary>
    public bool IsClosed => OpenEdges.IsEmpty && CrowdedEdges.IsEmpty && InconsistentEdges.IsEmpty && !Edges.IsEmpty;

    /// <summary>The half-edges around a face, in winding order.</summary>
    public IEnumerable<SolidHalfEdge> Around(int faceId)
    {
        var first = _firstOfFace[faceId];
        var index = first;
        do
        {
            yield return HalfEdges[index];
            index = HalfEdges[index].Next;
        } while (index != first);
    }

    /// <summary>The face on the other side of a half-edge, or null.</summary>
    public int? FaceAcross(SolidHalfEdge halfEdge)
    {
        return halfEdge.Twin < 0 ? null : HalfEdges[halfEdge.Twin].FaceId;
    }

    // Union-find: every face starts as its own piece; each shared edge joins the pieces on both sides.
    private static ImmutableArray<ImmutableArray<int>> FindShells(Solid solid)
    {
        var parent = solid.Faces.ToDictionary(face => face.Id, face => face.Id);

        int Root(int id)
        {
            while (parent[id] != id)
            {
                id = parent[id] = parent[parent[id]];
            }

            return id;
        }

        var owner = new Dictionary<SolidEdge, int>();
        foreach (var face in solid.Faces)
        {
            for (var i = 0; i < face.Vertices.Length; i++)
            {
                var edge = new SolidEdge(face.Vertices[i], face.Vertices[(i + 1) % face.Vertices.Length]);
                if (!owner.TryAdd(edge, face.Id))
                {
                    var (a, b) = (Root(owner[edge]), Root(face.Id));
                    parent[Math.Max(a, b)] = Math.Min(a, b);
                }
            }
        }

        return
        [
            .. solid.Faces.GroupBy(face => Root(face.Id)).OrderBy(group => group.Key)
                .Select(group => group.Select(face => face.Id).ToImmutableArray())
        ];
    }
}
