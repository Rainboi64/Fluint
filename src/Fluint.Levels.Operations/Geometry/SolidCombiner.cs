//
// SolidCombiner.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>Joins solids, finds what they share and takes one out of another. All three are the same work.</summary>
/// <remarks>
///     <para>
///         <b>How it works.</b> <see cref="SolidMeeting" /> cuts the faces of two solids where their surfaces meet and says of every
///         piece whether it is inside or outside of the other solid. The surface of the result is some of these pieces. Joined,
///         it is what is outside of the other one. What they share has the pieces that are inside. To take the second out
///         of the first, one needs the first one's surface outside of the second, and the second one's surface inside of
///         the first, turned around: that is the wall of the hole. Where both surfaces lie on each other, one of the two is taken
///         when they face the same way, and usually none when they are back to back.
///     </para>
///     <para>
///         <b>Putting faces back together.</b> The pieces of one old face are described by their edges, and an edge between two
///         pieces appears twice, in opposite directions. Those are dropped, and the rest is the outline of the whole face, with its
///         holes. When solids are joined, two of their faces that continue each other and look the same become one in the
///         same way. Corners that are not needed in the end are taken out. So a face that the others do not touch is left as it was.
///     </para>
///     <para>
///         <b>More than two</b> are done one after the other. One that cannot be added yet, because it would hang on by nothing but
///         a line, waits for the others.
///     </para>
///     <para>
///         <b>Where it gives up.</b> The result is checked, not trusted: it must be closed if the solids were, have the volume that
///         its pieces enclose, and it may not have a kind of problem they did not have. When it fails it is tried again with less
///         tolerance, which helps where a solid has details as small as that. The usual reason to fail in the end is a result with
///         two parts joined by nothing but a line, which is no solid shape. Others are solids that pass through themselves and
///         strongly bent faces.
///     </para>
/// </remarks>
public sealed class SolidCombiner(ILevelQueries queries, ISolidTriangulator triangulator) : ISolidCombiner
{
    // Closer than this is touching. The second and third are for when that is too much for the details of a solid.
    private static readonly double[] Nears = [Solid.Tolerance, Solid.Tolerance / 5, Solid.Tolerance / 50];

    public SolidCombination Combine(Solid solid, IReadOnlyList<Solid> others, SolidCombining how, string? material = null)
    {
        ArgumentNullException.ThrowIfNull(solid);
        ArgumentNullException.ThrowIfNull(others);

        // A solid that is seen from inside encloses the same space. Only its faces look the other way.
        var isInward = solid.Orientation == SolidOrientation.Inward;
        var whole = isInward ? solid.Flipped() : solid;
        material ??= MostUsedMaterial(solid);
        var state = new State(whole, whole.Faces.ToDictionary(face => face.Id, face => (int?)face.Id),
            whole.Faces.ToDictionary(face => face.Id, _ => (IReadOnlyList<int>)[-1]));
        var waiting = Enumerable.Range(0, others.Count).ToList();
        var missed = true;
        while (waiting.Count > 0)
        {
            LevelEditException? reason = null;
            var done = waiting.FindIndex(index =>
            {
                try
                {
                    var other = others[index].Orientation == SolidOrientation.Inward ? others[index].Flipped() : others[index];
                    if (Step(state, other, index, how, material) is { } next)
                    {
                        (state, missed) = (next, false);
                    }

                    return true;
                }
                catch (LevelEditException e)
                {
                    reason ??= e;
                    return false;
                }
            });
            if (done < 0)
            {
                throw reason!;
            }

            waiting.RemoveAt(done);
            if (state.Solid.Faces.IsEmpty)
            {
                return new SolidCombination(false, [], []);
            }
        }

        if (missed && how == SolidCombining.Subtract)
        {
            return new SolidCombination(true, [solid], []);
        }

        var parts = how switch
        {
            SolidCombining.Join => [state.Solid],
            SolidCombining.Overlap => [.. PiecesOf(state.Solid).Select(piece => Part(state.Solid, piece.Faces))],
            _ => Separate(solid, state)
        };
        return new SolidCombination(false, isInward ? [.. parts.Select(part => part.Flipped())] : parts,
            how == SolidCombining.Join ? ApartIn(state, others.Count) : []);
    }

    private static string MostUsedMaterial(Solid solid)
    {
        return solid.Faces.GroupBy(face => face.Material).OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal).Select(group => group.Key).FirstOrDefault() ?? "";
    }

    /// <summary>Two solids become one. Null when the second one changes nothing of the first.</summary>
    private State? Step(State before, Solid other, int index, SolidCombining how, string material)
    {
        LevelEditException? reason = null;
        foreach (var near in Nears)
        {
            try
            {
                return Step(before, other, index, how, material, near);
            }
            catch (LevelEditException e)
            {
                reason ??= e;
            }
        }

        throw reason!;
    }

    private State? Step(State before, Solid other, int index, SolidCombining how, string material, double near)
    {
        var solid = before.Solid;
        var meeting = new SolidMeeting(solid, other, near, triangulator);
        var pieces = meeting.Cut();
        var kept = pieces.Where(piece => how switch
        {
            SolidCombining.Join => piece.Place == SurfacePlace.Outside || piece is { Solid: 0, Place: SurfacePlace.OnSame },
            SolidCombining.Overlap => piece.Place == SurfacePlace.Inside || piece is { Solid: 0, Place: SurfacePlace.OnSame },
            _ => piece.Solid == 0 ? piece.Place is SurfacePlace.Outside or SurfacePlace.OnOpposite : piece.Place == SurfacePlace.Inside
        }).ToList();
        if (kept.Count == pieces.Count(piece => piece.Solid == 0) && kept.TrueForAll(piece => piece.Solid == 0))
        {
            return how == SolidCombining.Subtract ? null : before;
        }

        if (kept.Count == 0)
        {
            return new State(new Solid([], []), [], []);
        }

        var areas = PutTogether(solid, other, kept, meeting.Positions, how);
        RemoveNeedlessCorners(solid, areas, meeting.Positions);
        var after = Build(before, other, index, areas, meeting.Positions, how == SolidCombining.Subtract ? material : null);
        Check(solid, other, how, after.Solid, kept, meeting.Positions);
        return after;
    }

    // ---------------------------------------------------------------------------------------------------------
    // From pieces to faces
    // ---------------------------------------------------------------------------------------------------------

    private static List<Area> PutTogether(Solid solid, Solid other, List<SurfacePiece> kept, IReadOnlyDictionary<int, Double3> positions, SolidCombining how)
    {
        var faces = kept.GroupBy(piece => (piece.Solid, piece.Face)).ToDictionary(group => group.Key, group => group.SelectMany(piece => piece.Edges).ToList());
        var alsoFrom = new Dictionary<(int, int), List<(int Solid, int Face)>>();
        foreach (var group in how == SolidCombining.Join ? Continued(solid, other, faces, positions) : [])
        {
            // The first solid comes first, and the smallest id of it stays.
            var into = group.Min();
            alsoFrom.Add(into, [.. group.Where(face => face != into)]);
            foreach (var face in alsoFrom[into])
            {
                faces[into].AddRange(faces[face]);
                faces.Remove(face);
            }
        }

        var areas = new List<Area>();
        foreach (var ((owner, face), edges) in faces.OrderBy(pair => pair.Key))
        {
            var normal = (owner == 0 ? solid : other).Normal((owner == 0 ? solid : other).Face(face));
            var turned = owner == 1 && how == SolidCombining.Subtract;
            areas.AddRange(FaceRegions.ToAreas(turned ? edges.Select(edge => (edge.To, edge.From)) : edges, positions, turned ? -normal : normal)
                .Select(area => new Area(owner, face, turned ? -normal : normal, [area.Outline, .. area.Holes])
                {
                    AlsoFrom = alsoFrom.GetValueOrDefault((owner, face)) ?? []
                }));
        }

        return areas;
    }

    /// <summary>Which faces of the two solids go on where another one ends, in the same plane and looking the same.</summary>
    /// <remarks>Two faces side by side in one solid are two because somebody wanted that. They never come together.</remarks>
    private static List<List<(int Solid, int Face)>> Continued(Solid solid, Solid other, Dictionary<(int Solid, int Face), List<(int From, int To)>> faces,
        IReadOnlyDictionary<int, Double3> positions)
    {
        var owners = new Dictionary<(int From, int To), int>();
        foreach (var ((_, face), edges) in faces.Where(pair => pair.Key.Solid == 0))
        {
            edges.ForEach(edge => owners[edge] = face);
        }

        var shared = new Dictionary<(int Face, int Into), double>();
        foreach (var ((_, face), edges) in faces.Where(pair => pair.Key.Solid == 1))
        {
            foreach (var (from, to) in edges)
            {
                if (owners.TryGetValue((to, from), out var into))
                {
                    shared[(face, into)] = shared.GetValueOrDefault((face, into)) + (positions[to] - positions[from]).Length;
                }
            }
        }

        // Those that share the longest border come first.
        var groups = new List<List<(int Solid, int Face)>>();
        foreach (var ((face, into), _) in shared.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key))
        {
            var (one, two) = (solid.Face(into), other.Face(face));
            if (one.Material != two.Material || !one.Mapping.Equals(two.Mapping) || !IsInPlane(solid, one, other, two))
            {
                continue;
            }

            var first = groups.Find(group => group.Contains((0, into))) ?? [(0, into)];
            var second = groups.Find(group => group.Contains((1, face))) ?? [(1, face)];
            if (first != second && !first.Exists(a => second.Exists(b => a.Solid == b.Solid && AreNeighbours(a.Solid == 0 ? solid : other, a.Face, b.Face))))
            {
                groups.Remove(first);
                groups.Remove(second);
                groups.Add([.. first, .. second]);
            }
        }

        return groups;

        static bool AreNeighbours(Solid solid, int face, int otherFace)
        {
            return solid.Topology.Around(face).Any(half => solid.Topology.FaceAcross(half) == otherFace);
        }
    }

    private static bool IsInPlane(Solid solid, SolidFace face, Solid other, SolidFace otherFace)
    {
        var (one, two) = (solid.Corners(face), other.Corners(otherFace));
        var normal = solid.Normal(face);
        var plane = SolidPlane.FromPointNormal(PolygonMath.Center(one), normal);
        return Double3.Dot(normal, other.Normal(otherFace)) > 0.5
               && one.Concat(two).All(corner => Math.Abs(plane.DistanceTo(corner)) <= Solid.Tolerance);
    }

    /// <summary>Takes out corners that lie on a straight edge between the same two others on both sides.</summary>
    /// <remarks>A corner of the first solid that was on a straight edge from the beginning stays: somebody put it there.</remarks>
    private static void RemoveNeedlessCorners(Solid solid, List<Area> areas, IReadOnlyDictionary<int, Double3> positions)
    {
        var uses = new Dictionary<int, List<List<int>>>();
        foreach (var loop in areas.SelectMany(area => area.Loops))
        {
            foreach (var vertex in loop)
            {
                if (!uses.TryGetValue(vertex, out var list))
                {
                    uses.Add(vertex, list = []);
                }

                list.Add(loop);
            }
        }

        HashSet<int>? straight = null;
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
            if (Double3.Cross(along, offset).Length < Solid.Tolerance / 4 && Double3.Dot(offset, along) > 0
                && !(solid.HasVertex(vertex) && (straight ??= StraightIn(solid)).Contains(vertex)))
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

    // The corners of a solid that its shape does not need.
    private static HashSet<int> StraightIn(Solid solid)
    {
        var uses = solid.Faces.SelectMany(face => solid.Loops(face)).SelectMany(loop => loop.Select((vertex, i) =>
            (Vertex: vertex, Before: loop[(i + loop.Length - 1) % loop.Length], After: loop[(i + 1) % loop.Length])));
        return
        [
            .. uses.GroupBy(use => use.Vertex).Where(group => group.Count() == 2 && group.All(use =>
            {
                Double3 before = solid.Position(use.Before), after = solid.Position(use.After), here = solid.Position(use.Vertex);
                return Double3.Cross((after - before).Normalized(), here - before).Length < Solid.Tolerance / 4;
            })).Select(group => group.Key)
        ];
    }

    private static State Build(State before, Solid other, int index, List<Area> areas, IReadOnlyDictionary<int, Double3> positions, string? material)
    {
        // The new corners are numbered again without the gaps that those just taken out have left.
        var solid = before.Solid;
        var numbers = new Dictionary<int, int>();
        var next = solid.NextVertexId;
        foreach (var vertex in areas.SelectMany(area => area.Loops).SelectMany(loop => loop).Distinct().Order())
        {
            numbers.Add(vertex, solid.HasVertex(vertex) ? vertex : next++);
        }

        var renumbered = numbers.ToDictionary(pair => pair.Value, pair => positions[pair.Key]);
        var nextFace = solid.NextFaceId;
        var faces = new List<SolidFace>();
        var origins = new Dictionary<int, int?>();
        var sources = new Dictionary<int, IReadOnlyList<int>>();
        foreach (var group in areas.GroupBy(area => (area.Solid, area.Face)))
        {
            // The areas of a face come largest first, and of the first solid the first one keeps the id.
            var isFirst = group.Key.Solid == 0;
            var old = (isFirst ? solid : other).Face(group.Key.Face);
            var keepsId = isFirst;
            foreach (var area in group)
            {
                var id = keepsId ? old.Id : nextFace++;
                var loops = area.Loops.ConvertAll(loop => loop.ConvertAll(vertex => numbers[vertex]));
                faces.Add(keepsId && SameLoops(loops, solid.Loops(old))
                    ? old
                    : new SolidFace(id, [.. FaceRegions.Join(loops[0], loops.Skip(1), renumbered, area.Normal)],
                        isFirst ? old.Material : material ?? old.Material, isFirst || material == null ? old.Mapping : TextureMapping.Default));
                origins.Add(id, isFirst ? before.Origins.GetValueOrDefault(old.Id) : null);
                sources.Add(id, [.. area.AlsoFrom.Append((area.Solid, area.Face)).SelectMany(from => from.Solid == 0 ? before.Sources[from.Face] : [index]).Distinct()]);
                keepsId = false;
            }
        }

        return new State(new Solid(renumbered.Select(pair => new SolidVertex(pair.Key, pair.Value.ToVector3())), faces,
            solid.Orientation, next, nextFace), origins, sources);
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

    // ---------------------------------------------------------------------------------------------------------
    // Is it right?
    // ---------------------------------------------------------------------------------------------------------

    private void Check(Solid solid, Solid other, SolidCombining how, Solid after, List<SurfacePiece> kept, IReadOnlyDictionary<int, Double3> positions)
    {
        if (!solid.Topology.IsClosed || !other.Topology.IsClosed)
        {
            return; // It was no proper solid to begin with, and the description says so.
        }

        if (!after.Topology.CrowdedEdges.IsEmpty)
        {
            throw new LevelEditException("cannot_cut", how == SolidCombining.Join
                    ? "They would be joined there by nothing but a line."
                    : "This would leave parts that are joined by nothing but a line.",
                how == SolidCombining.Join
                    ? "Move one of them a little, so that they overlap or touch with a whole side."
                    : "Make it a little larger or smaller, so that it overlaps the other opening or leaves some material between them.");
        }

        var area = after.Faces.Sum(face => PolygonMath.AreaVector(after.Corners(face)).Length);

        // The pieces enclose the volume that is right. Putting them together must not have changed it.
        Double3 origin = after.Vertices[0].Position;
        var expected = kept.Sum(piece => (piece.Solid == 1 && how == SolidCombining.Subtract ? -1 : 1)
                                         * Flux(piece.Edges, origin, positions));
        var volume = after.Faces.Sum(face => solid.TryGetFace(face.Id, out var old) && ReferenceEquals(face, old) ? FluxOf(after, face, origin, false) : FluxOf(after, face, origin, true));
        var (one, two) = (solid.SignedVolume(), other.SignedVolume());
        var slack = 2 * Solid.Tolerance * area + 1e-6;
        var isPossible = how switch
        {
            SolidCombining.Join => volume > Math.Max(one, two) - slack && volume < one + two + slack,
            SolidCombining.Overlap => volume < Math.Min(one, two) + slack,
            _ => volume < one + slack && volume > one - two - slack
        };
        var problems = queries.Validate(after).Problems;
        if (isPossible && Math.Abs(volume - expected) <= slack && problems.IsEmpty)
        {
            return;
        }

        SolidReport[] reports = [queries.Validate(solid), queries.Validate(other)];
        if (!isPossible || Math.Abs(volume - expected) > slack || problems.Any(problem => !reports.Any(report => report.Problems.Any(known => known.Kind == problem.Kind))))
        {
            throw new LevelEditException("cannot_cut", how == SolidCombining.Join ? "The result would have a broken surface." : "This cut would leave a broken surface.",
                reports.All(report => report.IsPlanar)
                    ? "Move one of them a little. If that does not help, one passes through itself: build it from simpler blocks."
                    : "A bent face cannot be cut everywhere. Cut it into triangles with triangulate_faces first, or move one of them.");
        }
    }

    // A bent face counts as it is drawn. When a cut has moved its crease, the volume shows it.
    private double FluxOf(Solid solid, SolidFace face, Double3 origin, bool isNew)
    {
        var corners = solid.Corners(face);
        if (!isNew || corners.Length == 3 || PolygonMath.Unevenness(corners) <= Solid.Tolerance)
        {
            return Double3.Dot(corners[0] - origin, PolygonMath.AreaVector(corners)) / 3;
        }

        return triangulator.Triangulate(solid, face).Chunk(3).Sum(triangle => Double3.Dot(corners[triangle[0]] - origin,
            Double3.Cross(corners[triangle[1]] - corners[triangle[0]], corners[triangle[2]] - corners[triangle[0]]))) / 6;
    }

    // Of an area given by the edges around it: the volume of the cone over it.
    private static double Flux(List<(int From, int To)> edges, Double3 origin, IReadOnlyDictionary<int, Double3> positions)
    {
        var start = positions[edges[0].From];
        return edges.Sum(edge => Double3.Dot(start - origin, Double3.Cross(positions[edge.From] - start, positions[edge.To] - start))) / 6;
    }

    // ---------------------------------------------------------------------------------------------------------
    // One solid or several
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Makes separate solids of what a cut has separated.</summary>
    /// <remarks>
    ///     A solid may consist of several pieces on purpose, and may have hollow spaces inside. Only when a piece that
    ///     was in one has come apart do the smaller ones become solids of their own.
    /// </remarks>
    private static ImmutableArray<Solid> Separate(Solid before, State state)
    {
        var after = state.Solid;
        if (!before.Topology.IsClosed || after.Topology.Shells.Length == 1)
        {
            return [after];
        }

        var pieceOf = new Dictionary<int, int>();
        foreach (var (piece, index) in PiecesOf(before).Select((piece, index) => (piece, index)))
        {
            foreach (var face in piece.Faces)
            {
                pieceOf[face] = index;
            }
        }

        var main = new HashSet<int>();
        var others = new List<(HashSet<int> Faces, double Volume)>();
        foreach (var group in PiecesOf(after).GroupBy(piece => piece.Faces.Select(face => state.Origins[face]).OfType<int>()
                     .Select(face => pieceOf.GetValueOrDefault(face, -1)).DefaultIfEmpty(-1).First()))
        {
            main.UnionWith(group.First().Faces);
            others.AddRange(group.Skip(1));
        }

        return others.Count == 0 ? [after] : [Part(after, main), .. others.OrderByDescending(piece => piece.Volume).Select(piece => Part(after, piece.Faces))];
    }

    private static Solid Part(Solid whole, HashSet<int> faces)
    {
        var kept = whole.Faces.Where(face => faces.Contains(face.Id)).ToList();
        var used = kept.SelectMany(face => face.Vertices).ToHashSet();
        return new Solid(whole.Vertices.Where(vertex => used.Contains(vertex.Id)), kept, whole.Orientation, whole.NextVertexId, whole.NextFaceId);
    }

    /// <summary>The solids that are in no piece together with the first one, not even by way of others.</summary>
    private static ImmutableArray<int> ApartIn(State state, int count)
    {
        if (state.Solid.Topology.Shells.Length == 1)
        {
            return [];
        }

        var pieces = PiecesOf(state.Solid).ConvertAll(piece => piece.Faces.SelectMany(face => state.Sources[face]).ToHashSet());
        var reached = new HashSet<int> { -1 };
        while (pieces.Find(piece => piece.Overlaps(reached) && !piece.IsSubsetOf(reached)) is { } more)
        {
            reached.UnionWith(more);
        }

        // One that has no face left is inside of others.
        return [.. Enumerable.Range(0, count).Where(index => !reached.Contains(index) && pieces.Exists(piece => piece.Contains(index)))];
    }

    /// <summary>The separate pieces of a solid with the hollow spaces inside them, largest first.</summary>
    private static List<(HashSet<int> Faces, double Volume)> PiecesOf(Solid solid)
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

    /// <summary>What there is after some of the solids.</summary>
    /// <param name="Solid">The shape.</param>
    /// <param name="Origins">For each face the one of the very first solid that it is a part of, if any.</param>
    /// <param name="Sources">For each face the solids it is from, by their place in the list; -1 is the first one.</param>
    private sealed record State(Solid Solid, Dictionary<int, int?> Origins, Dictionary<int, IReadOnlyList<int>> Sources);

    /// <summary>A connected part of a face of the result.</summary>
    /// <param name="Solid">0 or 1: whose face it was.</param>
    /// <param name="Face">Which one.</param>
    /// <param name="Normal">The direction it faces now.</param>
    /// <param name="Loops">The outline, then the holes.</param>
    private sealed record Area(int Solid, int Face, Double3 Normal, List<List<int>> Loops)
    {
        /// <summary>The other faces that became a part of this one.</summary>
        public IReadOnlyList<(int Solid, int Face)> AlsoFrom
        {
            get;
            init;
        } = [];
    }
}
