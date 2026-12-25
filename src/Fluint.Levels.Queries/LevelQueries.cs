//
// LevelQueries.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Queries;

/// <summary>Reads documents and answers questions about them.</summary>
public sealed class LevelQueries(ISolidTriangulator triangulator) : ILevelQueries
{
    public LevelDescription Describe(LevelDocument document, bool withGeometry = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        var objects = document.Objects().Select(entity => Describe(document, entity, withGeometry)).ToList();
        var materials = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var entity in document.Objects())
        {
            foreach (var face in document.PiecesOf(entity, true).Where(piece => !piece.IsPlaceholder).SelectMany(piece => piece.Solid?.Faces ?? []))
            {
                materials[face.Material] = materials.GetValueOrDefault(face.Material) + 1;
            }

            if (document.Registry.TryGet<HeightSurface>(entity, out var surface))
            {
                materials[surface.Material] = materials.GetValueOrDefault(surface.Material) + 1;
            }
        }

        return new LevelDescription
        {
            Bounds = Rounded(document.Bounds()),
            Objects = objects,
            Materials = materials,
            ObjectsWithProblems = objects.Where(info => info.Problems != null).Select(info => info.Name).ToList()
        };
    }

    public LevelObjectInfo Describe(LevelDocument document, Entity entity, bool withGeometry = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        var registry = document.Registry;
        var kind = document.KindOf(entity);
        var pose = document.PoseOf(entity);
        var hasPose = registry.Has<Pose>(entity) || kind == LevelObjectKind.Piece;
        var isEntity = registry.TryGet<EntityClass>(entity, out var data);
        var info = new LevelObjectInfo
        {
            Id = document.IdOf(entity),
            Name = document.NameOf(entity),
            Kind = kind,
            Group = document.GroupOf(entity) is { } group ? document.NameOf(group) : null,
            Layer = document.LayerOf(entity) is { } layer ? document.NameOf(layer) : null,
            Hidden = document.IsHidden(entity) ? true : null,
            Position = hasPose ? Rounded(pose.Position) : null,
            Rotation = hasPose && pose.Rotation != Quaternion.Identity ? Rounded(Pose.RotationToDegrees(pose.Rotation)) : null,
            Bounds = kind == LevelObjectKind.Entity ? null : Rounded(document.BoundsOf(entity)),
            Members = kind is LevelObjectKind.Group or LevelObjectKind.Repeat ? document.MembersOf(entity).Select(document.NameOf).ToList() : null,
            Class = isEntity ? data.ClassName : null,
            Properties = isEntity && data.Properties.Count > 0 ? data.Properties : null
        };

        if (kind == LevelObjectKind.Repeat)
        {
            return DescribeRepeat(document, entity, info);
        }

        if (document.ContentOf(entity) is { } content)
        {
            return DescribeCopy(document, entity, info, content);
        }

        if (!document.TryGetSolid(entity, out var solid))
        {
            return registry.TryGet<HeightSurface>(entity, out var surface) ? info with { Height = surface.Value, Materials = [surface.Material] } : info;
        }

        var report = Validate(solid);
        return info with
        {
            Materials = solid.Faces.Select(face => face.Material).Distinct().Order(StringComparer.Ordinal).ToList(),
            FaceCount = solid.Faces.Length,
            VertexCount = solid.Vertices.Length,
            Volume = report.Volume is { } volume ? Math.Round(volume, 5) : null,
            Convex = report.IsConvex,
            Problems = report.IsSound ? null : report.Problems,
            Vertices = withGeometry
                ? solid.Vertices.ToDictionary(vertex => vertex.Id, vertex => Rounded(pose.ToWorld(vertex.Position).ToVector3()))
                : null,
            Faces = withGeometry ? solid.Faces.Select(face => Describe(solid, face, pose)).ToList() : null
        };
    }

    public SolidReport Validate(Solid solid)
    {
        ArgumentNullException.ThrowIfNull(solid);
        return SolidValidator.Check(solid, triangulator);
    }

    public IReadOnlyList<LevelRayHit> Raycast(LevelDocument document, Vector3 origin, Vector3 direction,
        float maxDistance = float.PositiveInfinity)
    {
        ArgumentNullException.ThrowIfNull(document);
        var along = ((Double3)direction).Normalized();
        if (along == Double3.Zero)
        {
            throw new LevelEditException("no_direction", "The direction is [0, 0, 0].", "Use for example [0, -1, 0] for down.");
        }

        var hits = new List<LevelRayHit>();
        foreach (var entity in document.Objects())
        {
            if (document.IsHidden(entity))
            {
                continue;
            }

            if (document.Values.SurfaceOf(entity) is { } ground && ground.Raycast(origin, direction, out var away, out var facing) && away * ((Double3)direction).Length is var far && far <= maxDistance)
            {
                hits.Add(new LevelRayHit(document.IdOf(entity), document.NameOf(entity), 0, LevelAxes.Nearest(facing), Rounded(origin + direction * away), Rounded(facing), Math.Round(far, 5)));
            }

            foreach (var piece in document.PiecesOf(entity))
            {
                if (!piece.IsPoint && Meets(origin, along, maxDistance, piece.Bounds()!.Value))
                {
                    Hit(entity, piece, piece.Solid!);
                }
            }
        }

        return hits.OrderBy(hit => hit.Distance).ThenBy(hit => hit.Id).ThenBy(hit => hit.Name, StringComparer.Ordinal).ThenBy(hit => hit.Face).ToList();

        void Hit(Entity entity, LevelPiece piece, Solid solid)
        {
            var seen = new HashSet<int>(); // A ray through the line between two triangles of a face hits both.
            foreach (var triangle in Triangles(solid, piece.Pose))
            {
                var normal = triangle.AreaVector;
                var towards = Double3.Dot(normal, along);
                if (towards >= 0)
                {
                    continue; // The back of the face, or seen from the side.
                }

                var distance = Double3.Dot(normal, triangle.A - (Double3)origin) / towards;
                var point = origin + along * distance;
                if (distance >= 0 && distance <= maxDistance && SolidComparison.IsInside(point, triangle, normal)
                    && seen.Add(triangle.Face))
                {
                    var facing = normal.Normalized().ToVector3();
                    hits.Add(new LevelRayHit(document.IdOf(entity), piece.Name, triangle.Face,
                        LevelAxes.Nearest(facing), Rounded(point.ToVector3()), Rounded(facing), Math.Round(distance, 5)));
                }
            }
        }

    }

    public IReadOnlyList<Entity> InBox(LevelDocument document, LevelBounds box, bool whole = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        var boxSurface = BoxSurface(box);
        return document.Objects().Where(entity =>
        {
            if (document.IsHidden(entity)
                || document.KindOf(entity) is not (LevelObjectKind.Solid or LevelObjectKind.Entity or LevelObjectKind.Copy or LevelObjectKind.Living or LevelObjectKind.Piece or LevelObjectKind.Surface or LevelObjectKind.Repeat)
                || document.BoundsOf(entity) is not { } bounds)
            {
                return false;
            }

            if (box.Contains(bounds))
            {
                return true;
            }

            if (document.Values.SurfaceOf(entity) is { } ground)
            {
                return !whole && ground.RangeIn(box) is { } heights && heights.Least <= box.Max.Y && heights.Most >= box.Min.Y;
            }

            return !whole && box.Overlaps(bounds) && document.PiecesOf(entity).Any(ReachesIn);
        }).ToList();

        bool ReachesIn(LevelPiece piece)
        {
            if (piece.Bounds() is not { } bounds || !box.Overlaps(bounds))
            {
                return false;
            }

            // The boxes overlap; a slanted or hollow solid may still miss.
            return piece.IsPoint ? box.Contains(bounds)
                : !piece.Solid!.Topology.IsClosed || SharedSpace.Volume(Triangles(piece.Solid, piece.Pose), boxSurface) > 1e-6;
        }
    }

    public SolidRelationInfo Compare(LevelDocument document, Entity first, Entity second)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Compare(SurfaceOf(first), SurfaceOf(second), () => document.BoundsOf(first)!.Value.Intersection(document.BoundsOf(second)!.Value));

        Surface SurfaceOf(Entity entity)
        {
            var pieces = document.PiecesOf(entity).Where(piece => piece.Solid != null).ToList();
            return pieces.Count > 0
                ? new Surface(pieces.SelectMany(piece => Triangles(piece.Solid!, piece.Pose)).ToArray(), pieces.TrueForAll(piece => piece.Solid!.Topology.IsClosed))
                : throw new LevelEditException("not_a_solid", $"{document.NameOf(entity)} is not a solid.", "Only blocks can be compared.");
        }
    }

    public SolidRelationInfo Compare(Solid first, Pose firstPose, Solid second, Pose secondPose)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return Compare(new Surface(Triangles(first, firstPose), first.Topology.IsClosed), new Surface(Triangles(second, secondPose), second.Topology.IsClosed),
            () => Bounds(first, firstPose).Intersection(Bounds(second, secondPose)));

        static LevelBounds Bounds(Solid solid, Pose pose)
        {
            return LevelBounds.Around(solid.Vertices.Select(vertex => pose.ToWorld(vertex.Position).ToVector3()))!.Value;
        }
    }

    public double SharedVolume(Solid first, Pose firstPose, Solid second, Pose secondPose)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return first.Topology.IsClosed && second.Topology.IsClosed ? SharedVolume(SurfaceOf(first), firstPose, SurfaceOf(second), secondPose) : 0;
    }

    public double SharedVolume(SolidSurface first, Pose firstPose, SolidSurface second, Pose secondPose)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (!first.IsClosed || !second.IsClosed)
        {
            return 0;
        }

        var pool = ArrayPool<Triangle>.Shared;
        var (a, b) = (pool.Rent(first.Triangles.Count), pool.Rent(second.Triangles.Count));
        try
        {
            return SharedVolume(Placed(first, firstPose, a), Placed(second, secondPose, b)) is { } volume ? Math.Round(volume, 6) : 0;
        }
        finally
        {
            pool.Return(a);
            pool.Return(b);
        }
    }

    public SolidSurface SurfaceOf(Solid solid)
    {
        ArgumentNullException.ThrowIfNull(solid);
        var triangles = new List<SurfaceTriangle>();
        foreach (var face in solid.Faces)
        {
            var corners = solid.Corners(face);
            var indices = triangulator.Triangulate(solid, face);
            for (var i = 0; i < indices.Length; i += 3)
            {
                triangles.Add(new SurfaceTriangle(corners[indices[i]], corners[indices[i + 1]], corners[indices[i + 2]], face.Id));
            }
        }

        return new SolidSurface([.. triangles], solid.Topology.IsClosed);
    }

    private static double? SharedVolume(ReadOnlySpan<Triangle> a, ReadOnlySpan<Triangle> b)
    {
        var shared = SharedSpace.Volume(a, b);

        // Walls that touch can overlap by a rounding error. Spread over their whole surface that is a volume, so
        // compare with the volume of a layer as thin as the tolerance.
        var smaller = Math.Min(AreaOf(a), AreaOf(b));
        return shared > smaller / 2 * Solid.Tolerance ? shared : null;
    }

    private static double AreaOf(ReadOnlySpan<Triangle> triangles)
    {
        var area = 0.0;
        foreach (ref readonly var triangle in triangles)
        {
            area += triangle.AreaVector.Length;
        }

        return area;
    }

    private static SolidRelationInfo Compare(Surface a, Surface b, Func<LevelBounds?> common)
    {
        double? shared = null;
        if (a.Closed && b.Closed)
        {
            if (SharedVolume(a.Triangles, b.Triangles) is { } volume)
            {
                return new SolidRelationInfo(SolidRelation.Overlapping, 0, null, null, Math.Round(volume, 6),
                    Rounded(common()));
            }

            shared = 0;
        }

        var (from, to) = SolidComparison.Closest(a.Triangles, b.Triangles);
        var gap = (to - from).Length;
        var touching = gap <= Solid.Tolerance;
        return new SolidRelationInfo(touching ? SolidRelation.Touching : SolidRelation.Apart,
            touching ? 0 : Math.Round(gap, 5), Rounded(from.ToVector3()), Rounded(to.ToVector3()), shared, null);
    }

    // Of what it shows only the numbers: the names of a thousand posts help nobody.
    private static LevelObjectInfo DescribeRepeat(LevelDocument document, Entity entity, LevelObjectInfo info)
    {
        var numbers = document.Registry.Get<Repeat>(entity);
        var frame = document.PoseOf(entity);
        var axis = frame.DirectionToWorld(new Double3(0, 1, 0)).ToVector3();
        // As in set_repeat: the way of a row in the world, the distances of a grid along its own sides.
        var step = numbers.Kind == RepeatKind.Row ? frame.DirectionToWorld(numbers.Step).ToVector3() : numbers.Step;
        return info with
        {
            Repeat = new RepeatInfo(numbers.Kind, (int)Math.Min(numbers.Total, int.MaxValue))
            {
                Counts = numbers.Kind == RepeatKind.Grid ? [numbers.Count, numbers.CountY, numbers.CountZ] : null,
                Step = numbers.Kind is RepeatKind.Row or RepeatKind.Grid ? Rounded(step) : null,
                Axis = numbers.Kind is RepeatKind.Around or RepeatKind.Mirror ? Rounded(axis) : null,
                Angle = numbers.Kind == RepeatKind.Around ? Math.Round(numbers.Angle, 3) : null,
                Rise = numbers is { Kind: RepeatKind.Around, Rise: not 0 } ? Math.Round(numbers.Rise, 5) : null,
                Upright = numbers is { Kind: RepeatKind.Around, Upright: true } ? true : null
            },
            PrefabProblem = document.Repeats.Of(entity)?.Problem
        };
    }

    // Without checking every solid in it for mistakes: that is about the prefab, and there may be hundreds of copies.
    private static LevelObjectInfo DescribeCopy(LevelDocument document, Entity entity, LevelObjectInfo info, PrefabContent content)
    {
        const int mostNames = 20;
        document.Registry.TryGet<PrefabLink>(entity, out var link);
        var pieces = content.Pieces.Where(piece => !piece.IsPlaceholder).ToList();
        var solids = pieces.Select(piece => piece.Solid).OfType<Solid>().ToList();
        var names = pieces.Take(mostNames).Select(piece => piece.Name).ToList();
        if (pieces.Count > mostNames)
        {
            names.Add($"and {pieces.Count - mostNames} more");
        }

        var problems = content.Problems;
        if (document.Registry.TryGet<Grown>(entity, out var grown))
        {
            var growth = document.Growths.Of(info.Id);
            var from = document.Registry.TryGet<GrownFrom>(entity, out var own) ? own : GrownFrom.Point;
            info = info with
            {
                Living = new LivingInfo(grown.Script, grown.Seed, grown.Settings, from, growth.Pieces.Length, growth.IsGrowing ? Math.Round(growth.Progress, 2) : null,
                    growth.Lost.Count > 0 ? [.. growth.Lost.Select(name => name.Path)] : null)
                {
                    On = document.Registry.TryGet<GrownOn>(entity, out var on) && on.Things.Any(id => document.Registry.TryGetEntity(id, out _))
                        ? [.. on.Things.Where(id => document.Registry.TryGetEntity(id, out _)).Select(id => document.Registry.TryGetEntity(id, out var below) ? document.NameOf(below) : "")] : null
                }
            };
            problems = document.Growths.GoneText(entity) is { } gone ? [.. problems, gone] : problems;
            problems = document.Growths.LostText(entity) is { } lost ? [.. problems, lost] : problems;
        }
        else if (document.Registry.TryGet<ByHand>(entity, out var by))
        {
            info = info with { Piece = by.Piece.Path, PieceState = document.Growths.StateOf(entity) switch
                {
                    ChangeState.Lost => "lost",
                    ChangeState.Removed => "removed",
                    ChangeState.RemovedWithParent => "removed with what it grows on",
                    _ => null
                } };
        }

        return info with
        {
            Prefab = link.Path,
            Size = link.Size,
            Parts = names,
            PrefabProblem = problems.Count > 0 ? string.Join(" ", problems) : null,
            Materials = solids.SelectMany(solid => solid.Faces).Select(face => face.Material).Distinct().Order(StringComparer.Ordinal).ToList(),
            FaceCount = solids.Sum(solid => solid.Faces.Length),
            VertexCount = solids.Sum(solid => solid.Vertices.Length)
        };
    }


    /// <summary>Whether a ray goes through a box. Much cheaper than looking at every triangle in it.</summary>
    private static bool Meets(Double3 origin, Double3 along, double maxDistance, LevelBounds box)
    {
        const double margin = 1e-3;
        var (from, to) = (0.0, maxDistance + margin);
        Double3 min = box.Min, max = box.Max;
        for (var axis = 0; axis < 3; axis++)
        {
            if (Math.Abs(along[axis]) < 1e-12)
            {
                if (origin[axis] < min[axis] - margin || origin[axis] > max[axis] + margin)
                {
                    return false;
                }

                continue;
            }

            // The stretch of the ray between the two sides of the box on this axis.
            var (a, b) = ((min[axis] - margin - origin[axis]) / along[axis], (max[axis] + margin - origin[axis]) / along[axis]);
            (from, to) = (Math.Max(from, Math.Min(a, b)), Math.Min(to, Math.Max(a, b)));
        }

        return from <= to;
    }

    private static LevelFaceInfo Describe(Solid solid, SolidFace face, Pose pose)
    {
        var corners = solid.Corners(face);
        var normal = pose.DirectionToWorld(solid.Normal(face)).ToVector3();
        return new LevelFaceInfo(face.Id, LevelAxes.Nearest(normal), Rounded(normal),
            Rounded(pose.ToWorld(PolygonMath.Center(corners)).ToVector3()),
            Math.Round(PolygonMath.AreaVector(corners).Length, 5), face.Vertices, face.Material, face.Mapping);
    }

    // For reading only: 0.30000001 says nothing that 0.3 does not. Documents and exports keep the exact numbers.
    private static Vector3 Rounded(Vector3 v)
    {
        return new Vector3(MathF.Round(v.X, 4) + 0f, MathF.Round(v.Y, 4) + 0f, MathF.Round(v.Z, 4) + 0f);
    }

    private static LevelBounds? Rounded(LevelBounds? bounds)
    {
        return bounds is { } box ? new LevelBounds(Rounded(box.Min), Rounded(box.Max)) : null;
    }

    private static Triangle[] BoxSurface(LevelBounds box)
    {
        var c = box.Corners();
        var surface = new List<Triangle>();
        foreach (var quad in (int[][])[[0, 1, 5, 4], [2, 6, 7, 3], [0, 4, 6, 2], [1, 3, 7, 5], [0, 2, 3, 1], [4, 5, 7, 6]])
        {
            surface.Add(new Triangle(c[quad[0]], c[quad[1]], c[quad[2]], 0));
            surface.Add(new Triangle(c[quad[0]], c[quad[2]], c[quad[3]], 0));
        }

        return [.. surface];
    }

    private Triangle[] Triangles(Solid solid, Pose pose)
    {
        var surface = SurfaceOf(solid);
        var result = new Triangle[surface.Triangles.Count];
        Placed(surface, pose, result);
        return result;
    }

    private static ReadOnlySpan<Triangle> Placed(SolidSurface surface, Pose pose, Span<Triangle> result)
    {
        for (var i = 0; i < surface.Triangles.Count; i++)
        {
            var (a, b, c, face) = surface.Triangles[i];
            result[i] = new Triangle(pose.ToWorld(a), pose.ToWorld(b), pose.ToWorld(c), face);
        }

        return result[..surface.Triangles.Count];
    }

    /// <summary>What two things are compared by.</summary>
    private sealed record Surface(Triangle[] Triangles, bool Closed);
}
