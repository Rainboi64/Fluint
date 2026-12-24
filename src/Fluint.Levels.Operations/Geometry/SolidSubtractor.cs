//
// SolidSubtractor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>Takes a shape out of a solid and leaves one solid with a hole in it.</summary>
/// <remarks>
///     <para>
///         <b>How it works.</b> The solid is sawn with each side of the cutter in turn. What is outside of a side is
///         set apart; what remains after the last one is the piece inside the cutter. Two things make up the surface
///         of the result: every part of the old surface that was set apart, and the cut surfaces of the inner piece,
///         turned around, which become the walls of the hole. The cuts between the pieces that were set apart are not
///         part of it, so the pieces are never really separate.
///     </para>
///     <para>
///         <b>A shape of several convex parts</b> is done part by part: each saws through all pieces that the ones before have
///         set apart. The surface of all removed pieces together is the walls of the hole. Where two of them touch, both have a
///         cut there, facing each other, and those cancel out. Pieces that were sawn separately have corners of their own at
///         the same places, so these are brought together first (<see cref="Weld" />).
///     </para>
///     <para>
///         <b>Putting faces back together.</b> The saw also went through faces, so a wall's side is in many
///         fragments. All fragments of one old face are described by their edges, and an edge between two fragments
///         appears twice, in opposite directions. Those are dropped, and the rest is the outline of the whole face,
///         with the new hole. For that to work both fragments must use the same corners: when a later cut put a
///         corner into an edge of only one of them, the other one gets it as well (<c>divided</c> remembers them).
///         Corners that are not needed in the end are taken out, so a face the hole does not touch is left as it was.
///     </para>
///     <para>
///         <b>Where it gives up.</b> The result is checked, not trusted: it must be closed if the solid was, its
///         volume and that of the removed piece must add up to the old one, and it may not have a kind of problem the
///         solid did not have. The usual reason to fail is a cut that leaves two parts joined by nothing but a line,
///         which is no solid shape. Others are solids that pass through themselves and strongly bent faces.
///     </para>
/// </remarks>
public sealed class SolidSubtractor(ILevelQueries queries) : ISolidSubtractor
{
    public SolidDifference Subtract(Solid solid, IReadOnlyList<IReadOnlyList<SolidPlane>> parts, string? material = null)
    {
        ArgumentNullException.ThrowIfNull(solid);
        ArgumentNullException.ThrowIfNull(parts);

        // Every face carries the name of where it came from in place of its material while it is cut up.
        List<Solid> left = [solid.WithFaces(face => face with { Material = OldFace(face.Id) })];
        var removed = new List<Solid>();
        var planes = new List<SolidPlane>();
        var divided = new Dictionary<SolidEdge, int>();
        var nextVertex = solid.NextVertexId;
        foreach (var part in parts)
        {
            var names = part.Select(side => NewFace(NumberOf(planes, side))).ToList();
            var apart = new List<Solid>();
            foreach (var piece in left)
            {
                // No two corners may get the same id, whichever piece they are in.
                var rest = new Solid(piece.Vertices, piece.Faces, piece.Orientation, nextVertex, piece.NextFaceId);
                var outsides = new List<Solid>();
                var cuts = new Dictionary<SolidEdge, int>();
                for (var i = 0; i < part.Count && rest != null; i++)
                {
                    var (outside, inside, _, _) = SolidSplitter.Split(rest, part[i], names[i], cuts);
                    if (outside != null)
                    {
                        outsides.Add(outside);
                    }

                    rest = inside;
                }

                if (rest == null)
                {
                    apart.Add(piece); // It is beside this part, so it stays in one piece.
                    continue;
                }

                foreach (var (edge, middle) in cuts)
                {
                    divided[edge] = middle;
                }

                nextVertex = rest.NextVertexId;
                removed.Add(rest);
                apart.AddRange(outsides);
            }

            left = apart;
        }

        if (removed.Count == 0)
        {
            return new SolidDifference(true, [solid]);
        }

        var fragments = new Dictionary<string, List<ImmutableArray<int>>>();
        var positions = new Dictionary<int, Double3>();
        left.ForEach(piece => Collect(piece, false));
        removed.ForEach(piece => Collect(piece, true));
        if (!fragments.Keys.Any(IsOld))
        {
            return new SolidDifference(false, []);
        }

        material ??= solid.Faces.GroupBy(face => face.Material).OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal).First().Key;
        var areas = PutTogether(fragments, positions, divided, planes, parts.Count > 1 ? solid.NextVertexId : null);
        RemoveNeedlessCorners(areas, positions, solid.NextVertexId);
        var (result, origins) = Build(solid, areas, positions, material);
        Check(solid, removed, result);
        return new SolidDifference(false, Separate(solid, result, origins));

        // From the pieces that are left: what there is of the old faces. From those removed: the cuts, turned around.
        void Collect(Solid piece, bool isRemoved)
        {
            foreach (var vertex in piece.Vertices)
            {
                positions[vertex.Id] = vertex.Position;
            }

            foreach (var face in piece.Faces.Where(face => IsOld(face.Material) != isRemoved))
            {
                if (!fragments.TryGetValue(face.Material, out var list))
                {
                    fragments.Add(face.Material, list = []);
                }

                list.Add(isRemoved ? [.. face.Vertices.Reverse()] : face.Vertices);
            }
        }
    }

    /// <summary>Sides that lie in one plane have one number, whichever way they face.</summary>
    private static int NumberOf(List<SolidPlane> planes, SolidPlane side)
    {
        var known = planes.FindIndex(plane => Double3.Cross(plane.Normal, side.Normal).Length < 1e-6
                                              && Math.Abs(plane.Distance - side.Distance * Math.Sign(Double3.Dot(plane.Normal, side.Normal))) < Solid.Tolerance / 2);
        if (known >= 0)
        {
            return known;
        }

        planes.Add(side);
        return planes.Count - 1;
    }

    private static string OldFace(int id)
    {
        return string.Create(CultureInfo.InvariantCulture, $"old {id}");
    }

    private static string NewFace(int side)
    {
        return string.Create(CultureInfo.InvariantCulture, $"new {side}");
    }

    private static bool IsOld(string origin)
    {
        return origin.StartsWith("old ", StringComparison.Ordinal);
    }

    /// <param name="fragments">The outlines of all fragments, by where they came from.</param>
    /// <param name="positions">Where the corners are.</param>
    /// <param name="divided">The edges that were sawn through, with the corner that is now in the middle.</param>
    /// <param name="planes">The planes of the cutter, by number.</param>
    /// <param name="firstNew">When pieces were sawn separately: the first id that is no corner of the old solid. Else null.</param>
    private static List<Area> PutTogether(Dictionary<string, List<ImmutableArray<int>>> fragments,
        Dictionary<int, Double3> positions, Dictionary<SolidEdge, int> divided, List<SolidPlane> planes, int? firstNew)
    {
        var edges = fragments.ToDictionary(pair => pair.Key,
            pair => pair.Value.SelectMany(outline => FaceRegions.EdgesOf(outline)).SelectMany(edge => Refine(edge.From, edge.To)).ToList());
        if (firstNew is { } first)
        {
            Weld(edges, positions, first);
        }

        var areas = new List<Area>();
        foreach (var (origin, outlines) in fragments.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (IsOld(origin))
            {
                Add(origin, edges[origin], outlines.Aggregate(Double3.Zero, (sum, outline) =>
                    sum + PolygonMath.AreaVector([.. outline.Select(vertex => positions[vertex])])).Normalized());
                continue;
            }

            // Two walls of a hole can lie in one plane and face each other's back.
            var normal = planes[int.Parse(origin.AsSpan(4), CultureInfo.InvariantCulture)].Normal;
            var (front, back) = FaceRegions.BySide(edges[origin], positions, normal);
            Add(origin, front, normal);
            Add(origin, back, -normal);
        }

        return areas;

        void Add(string origin, IEnumerable<(int, int)> around, Double3 normal)
        {
            areas.AddRange(FaceRegions.ToAreas(around, positions, normal)
                .Select(area => new Area(origin, normal, [area.Outline, .. area.Holes])));
        }

        IEnumerable<(int From, int To)> Refine(int from, int to)
        {
            return divided.TryGetValue(new SolidEdge(from, to), out var middle)
                ? Refine(from, middle).Concat(Refine(middle, to))
                : [(from, to)];
        }
    }

    /// <summary>Makes one corner of those at the same place, and lets every edge know all corners that lie on it.</summary>
    private static void Weld(Dictionary<string, List<(int From, int To)>> edges, Dictionary<int, Double3> positions, int firstNew)
    {
        const double near = Solid.Tolerance / 2;
        var kept = new List<int>();
        var same = new Dictionary<int, int>();
        foreach (var vertex in edges.Values.SelectMany(list => list).SelectMany(edge => (int[])[edge.From, edge.To]).Distinct().Order())
        {
            var other = vertex < firstNew ? -1 : kept.FindIndex(known => (positions[known] - positions[vertex]).LengthSquared < near * near);
            same.Add(vertex, other < 0 ? vertex : kept[other]);
            if (other < 0)
            {
                kept.Add(vertex);
            }
        }

        var parts = new Dictionary<SolidEdge, List<int>>();
        foreach (var origin in edges.Keys.ToList())
        {
            edges[origin] = [.. edges[origin].Select(edge => (From: same[edge.From], To: same[edge.To])).Where(edge => edge.From != edge.To)
                .SelectMany(edge => Divide(edge.From, edge.To))];
        }

        IEnumerable<(int, int)> Divide(int from, int to)
        {
            var edge = new SolidEdge(from, to);
            if (!parts.TryGetValue(edge, out var middles))
            {
                parts.Add(edge, middles = from < firstNew && to < firstNew ? [] : OnEdge(edge));
            }

            var previous = from;
            foreach (var middle in from == edge.A ? middles : Enumerable.Reverse(middles))
            {
                yield return (previous, middle);
                previous = middle;
            }

            yield return (previous, to);
        }

        List<int> OnEdge(SolidEdge edge)
        {
            var start = positions[edge.A];
            var line = positions[edge.B] - start;
            var length = line.Length;
            var along = line / length;
            var found = new List<(double At, int Vertex)>();
            foreach (var vertex in kept)
            {
                var offset = positions[vertex] - start;
                var at = Double3.Dot(offset, along);
                if (at > near && at < length - near && (offset - along * at).LengthSquared < near * near)
                {
                    found.Add((at, vertex));
                }
            }

            found.Sort();
            return found.ConvertAll(item => item.Vertex);
        }
    }

    /// <summary>Takes out new corners that lie on a straight edge between the same two others on both sides.</summary>
    private static void RemoveNeedlessCorners(List<Area> areas, Dictionary<int, Double3> positions, int firstNew)
    {
        var uses = new Dictionary<int, List<List<int>>>();
        foreach (var loop in areas.SelectMany(area => area.Loops))
        {
            foreach (var vertex in loop.Where(vertex => vertex >= firstNew))
            {
                if (!uses.TryGetValue(vertex, out var list))
                {
                    uses.Add(vertex, list = []);
                }

                list.Add(loop);
            }
        }

        foreach (var (vertex, loops) in uses.OrderBy(pair => pair.Key))
        {
            if (loops.Count != 2 || loops.Exists(loop => loop.Count < 4))
            {
                continue;
            }

            var (before, after) = Neighbours(loops[0]);
            if (Neighbours(loops[1]) != (after, before))
            {
                continue;
            }

            var along = (positions[after] - positions[before]).Normalized();
            var offset = positions[vertex] - positions[before];
            if (Double3.Cross(along, offset).Length < Solid.Tolerance / 4)
            {
                loops.ForEach(loop => loop.Remove(vertex));
            }

            (int Before, int After) Neighbours(List<int> loop)
            {
                var at = loop.IndexOf(vertex);
                return (loop[(at + loop.Count - 1) % loop.Count], loop[(at + 1) % loop.Count]);
            }
        }
    }

    /// <returns>The result and, for each of its faces, the old face it was a part of, if any.</returns>
    private static (Solid Solid, Dictionary<int, int> Origins) Build(Solid solid, List<Area> areas,
        Dictionary<int, Double3> positions, string material)
    {
        // The new corners are numbered again without the gaps that the ones just taken out have left.
        var numbers = new Dictionary<int, int>();
        foreach (var vertex in areas.SelectMany(area => area.Loops).SelectMany(loop => loop).Distinct().Order())
        {
            numbers.Add(vertex, vertex < solid.NextVertexId ? vertex : solid.NextVertexId + numbers.Keys.Count(id => id >= solid.NextVertexId));
        }

        var renumbered = numbers.ToDictionary(pair => pair.Value, pair => positions[pair.Key]);
        var nextFace = solid.NextFaceId;
        var faces = new List<SolidFace>();
        var origins = new Dictionary<int, int>();
        foreach (var group in areas.GroupBy(area => area.Origin))
        {
            // The areas of an old face come largest first, and the first one keeps the id.
            var old = IsOld(group.Key) ? solid.Face(int.Parse(group.Key.AsSpan(4), CultureInfo.InvariantCulture)) : null;
            var first = true;
            foreach (var area in group)
            {
                var id = old != null && first ? old.Id : nextFace++;
                var loops = area.Loops.ConvertAll(loop => loop.ConvertAll(vertex => numbers[vertex]));
                if (old == null)
                {
                    faces.Add(new SolidFace(id, [.. FaceRegions.Join(loops[0], loops.Skip(1), renumbered, area.Normal)],
                        material, TextureMapping.Default));
                }
                else
                {
                    origins.Add(id, old.Id);
                    faces.Add(first && SameLoops(loops, solid.Loops(old))
                        ? old
                        : old with { Id = id, Vertices = [.. FaceRegions.Join(loops[0], loops.Skip(1), renumbered, area.Normal)] });
                }

                first = false;
            }
        }

        return (new Solid(renumbered.Select(pair => new SolidVertex(pair.Key, pair.Value.ToVector3())), faces,
            solid.Orientation, solid.NextVertexId, nextFace), origins);
    }

    private static bool SameLoops(List<List<int>> loops, ImmutableArray<ImmutableArray<int>> others)
    {
        return loops.Count == others.Length && loops.Select(Key).Order(StringComparer.Ordinal)
            .SequenceEqual(others.Select(loop => Key(loop)).Order(StringComparer.Ordinal));

        static string Key(IReadOnlyList<int> loop)
        {
            var start = Enumerable.Range(0, loop.Count).MinBy(i => loop[i]);
            return string.Join(",", Enumerable.Range(0, loop.Count).Select(i => loop[(start + i) % loop.Count]));
        }
    }

    private void Check(Solid before, List<Solid> removed, Solid after)
    {
        if (!before.Topology.IsClosed)
        {
            return; // It was no proper solid to begin with, and the description says so.
        }

        if (!after.Topology.CrowdedEdges.IsEmpty)
        {
            throw new LevelEditException("cannot_cut", "This cut would leave parts that are joined by nothing but a line.",
                "Make the hole a little larger or smaller, so that it overlaps the other opening or leaves some material between them.");
        }

        var report = queries.Validate(before);
        var known = report.Problems.Select(problem => problem.Kind).ToHashSet();
        var area = before.Faces.Sum(face => PolygonMath.AreaVector(before.Corners(face)).Length);
        var lost = Math.Abs(before.SignedVolume()) - Math.Abs(after.SignedVolume()) - removed.Sum(piece => Math.Abs(piece.SignedVolume()));
        if (Math.Abs(lost) > 2 * Solid.Tolerance * area + 1e-6
            || queries.Validate(after).Problems.Any(problem => !known.Contains(problem.Kind)))
        {
            throw new LevelEditException("cannot_cut", "This cut would leave a broken surface.",
                report.IsPlanar
                    ? "Move the hole a little. If that does not help, the solid passes through itself: build it from simpler blocks."
                    : "The solid has bent faces, which cannot be cut everywhere. Cut them into triangles with triangulate_faces first, or move the hole.");
        }
    }

    /// <summary>Makes separate solids of what the cut has separated.</summary>
    /// <remarks>
    ///     A solid may consist of several pieces on purpose, and may have hollow spaces inside. Only when a piece that
    ///     was in one has come apart do the smaller ones become solids of their own.
    /// </remarks>
    private static ImmutableArray<Solid> Separate(Solid before, Solid after, Dictionary<int, int> origins)
    {
        if (!before.Topology.IsClosed || after.Topology.Shells.Length == 1)
        {
            return [after];
        }

        var pieceOf = new Dictionary<int, int>();
        foreach (var (piece, index) in Pieces(before).Select((piece, index) => (piece, index)))
        {
            foreach (var face in piece.Faces)
            {
                pieceOf[face] = index;
            }
        }

        var main = new HashSet<int>();
        var others = new List<(HashSet<int> Faces, double Volume)>();
        foreach (var group in Pieces(after).GroupBy(piece => piece.Faces.Where(origins.ContainsKey)
                     .Select(face => pieceOf.GetValueOrDefault(origins[face], -1)).DefaultIfEmpty(-1).First()))
        {
            main.UnionWith(group.First().Faces);
            others.AddRange(group.Skip(1));
        }

        if (others.Count == 0)
        {
            return [after];
        }

        return [Part(main), .. others.OrderByDescending(piece => piece.Volume).Select(piece => Part(piece.Faces))];

        Solid Part(HashSet<int> faces)
        {
            var kept = after.Faces.Where(face => faces.Contains(face.Id)).ToList();
            var used = kept.SelectMany(face => face.Vertices).ToHashSet();
            return new Solid(after.Vertices.Where(vertex => used.Contains(vertex.Id)), kept, after.Orientation,
                after.NextVertexId, after.NextFaceId);
        }
    }

    /// <summary>The separate pieces of a solid with the hollow spaces inside them, largest first.</summary>
    private static List<(HashSet<int> Faces, double Volume)> Pieces(Solid solid)
    {
        var sign = Math.Sign(solid.SignedVolume());
        var shells = solid.Topology.Shells.Select(ids =>
        {
            var faces = ids.Select(solid.Face).ToList();
            var volume = sign * faces.Sum(face =>
            {
                var corners = solid.Corners(face);
                return Double3.Dot(corners[0] - (Double3)solid.Vertices[0].Position, PolygonMath.AreaVector(corners));
            }) / 3;
            return (Faces: faces, Volume: volume);
        }).OrderByDescending(shell => shell.Volume).ToList();

        var pieces = shells.Where(shell => shell.Volume > 0)
            .Select(shell => (shell.Faces, Ids: shell.Faces.Select(face => face.Id).ToHashSet(), shell.Volume)).ToList();
        foreach (var hollow in shells.Where(shell => shell.Volume <= 0))
        {
            var corner = solid.Position(hollow.Faces[0].Vertices[0]);
            var around = pieces.FindLastIndex(piece => Math.Abs(solid.ViewCovered(corner, piece.Faces)) > 0.5);
            pieces[Math.Max(around, 0)].Ids.UnionWith(hollow.Faces.Select(face => face.Id));
        }

        return pieces.ConvertAll(piece => (piece.Ids, piece.Volume));
    }

    /// <summary>A connected part of a face of the result.</summary>
    /// <param name="Origin">Which old face it is a part of, or which side of the cutter made it.</param>
    /// <param name="Normal">The direction it faces.</param>
    /// <param name="Loops">The outline, then the holes.</param>
    private sealed record Area(string Origin, Double3 Normal, List<List<int>> Loops);
}
