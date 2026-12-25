//
// SceneModel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Scripts;

namespace Fluint.Levels.Rendering;

/// <param name="Owner">Index into <see cref="SceneModel.Names" />.</param>
/// <param name="Normals">Where the surface looks at each corner, when it is a part of something round.</param>
internal sealed record ScenePolygon(Double3[] Corners, int[] Triangles, Double3 Normal, Color Color, bool IsCut, int Owner, SceneSkin? Skin = null, Double3[]? Normals = null);

/// <summary>The image on a polygon.</summary>
/// <param name="Coordinates">The place in the image for each corner, in repeats.</param>
/// <param name="Script">Calculates the colour instead of a texture. Then the coordinates are metres.</param>
internal sealed record SceneSkin(Texture? Texture, Color Tint, (double U, double V)[] Coordinates, ScriptLooks? Script = null);

/// <summary>What a material looks like. The texture is null when it has no image, or it cannot be shown.</summary>
internal sealed record SceneMaterial(Color Color, Color Tint, MaterialImage? Image = null, Texture? Texture = null, ScriptLooks? Script = null, ScriptLooks? Ground = null);

/// <summary>An edge between two faces. The normals are null where a face is missing.</summary>
/// <param name="IsSoft">Whether something round goes on there, see <see cref="SolidShading" />. Then it is only seen as an outline, or as a seam.</param>
/// <param name="IsSeam">Whether that is a seam, see <see cref="SoftSolidEdge.IsSeam" />.</param>
internal sealed record SceneEdge(Double3 A, Double3 B, Double3? Left, Double3? Right, bool IsSoft = false, bool IsSeam = false);

internal sealed record SceneMarker(Double3 Position, Double3 Facing, int Owner);

/// <summary>What there is to draw: the visible objects in world space, cut open where the options ask for it.</summary>
internal sealed class SceneModel
{
    private readonly List<string> _names = [];

    public List<ScenePolygon> Polygons { get; } = [];

    public List<SceneEdge> Edges { get; } = [];

    public List<SceneMarker> Markers { get; } = [];

    /// <summary>What gets a name in the picture: groups, or objects, depending on the options.</summary>
    public IReadOnlyList<string> Names => _names;

    public LevelBounds? Bounds { get; private set; }

    /// <summary>Names of the entities that the section took away.</summary>
    public List<string> CutAway { get; } = [];

    public static SceneModel Build(LevelDocument document, LevelViewOptions options, ISolidSplitter splitter,
        ISolidTriangulator triangulator, Func<string, SceneMaterial> findMaterial)
    {
        var scene = new SceneModel();
        var owners = new Dictionary<Entity, int>();
        var materials = new Dictionary<string, SceneMaterial>();

        // Everything in front of this plane is left out.
        SolidPlane? section = options.Section is { } at
            ? SolidPlane.FromPointNormal(options.View switch
            {
                LevelView.Front or LevelView.Back => new Double3(0, 0, at),
                LevelView.Left or LevelView.Right => new Double3(at, 0, 0),
                _ => new Double3(0, at, 0)
            }, -Camera.Axes(options.View == LevelView.Perspective ? LevelView.Top : options.View).Forward)
            : null;

        foreach (var entity in document.Objects())
        {
            var kind = document.KindOf(entity);
            if (kind == LevelObjectKind.Surface && !document.IsHidden(entity) && document.Values.SurfaceOf(entity) is { } ground)
            {
                scene.Bounds = LevelBounds.Union(scene.Bounds, ground.Bounds);
                scene.AddGround(ground, MaterialOf(document.Registry.Get<HeightSurface>(entity).Material), section, OwnerOf(entity));
                continue;
            }

            if (kind is not (LevelObjectKind.Solid or LevelObjectKind.Entity or LevelObjectKind.Copy or LevelObjectKind.Living or LevelObjectKind.Piece or LevelObjectKind.Repeat) || document.IsHidden(entity) || document.Motion.IsCovered(entity))
            {
                continue;
            }

            // While a machine runs, its parts are drawn where they are now. A texture stays on them as it is at rest.
            var moving = document.Motion.PartOf(entity);
            var bounds = document.BoundsOf(entity);
            var copies = document.Motion.CopiesOf(entity).Any() ? document.Repeats.Of(entity) : null;
            scene.Bounds = LevelBounds.Union(scene.Bounds, moving != null && bounds is { } box ? LevelBounds.Around(box.Corners().Select(corner => moving.Motion.Moved(corner).ToVector3())) : bounds);
            var number = 0;
            foreach (var piece in document.PiecesOf(entity, copies != null))
            {
                if (copies != null)
                {
                    moving = document.Motion.PartOfCopy(entity, copies.PlaceOfPiece(number++));
                    if (piece.IsHidden)
                    {
                        continue;
                    }

                    scene.Bounds = piece.Bounds() is { } around ? LevelBounds.Union(scene.Bounds, LevelBounds.Around(around.Corners().Select(corner => moving?.Motion.Moved(corner).ToVector3() ?? corner))) : scene.Bounds;
                }

                Add(piece, moving?.Motion.Moved(piece.Pose) ?? piece.Pose, () => OwnerOf(entity));
            }
        }

        // What is only there while the level runs. What is new has no owner, and all of it no name that would help anybody.
        var made = -1;
        foreach (var thing in document.Motion.Things)
        {
            foreach (var piece in thing.Pieces.Where(piece => !piece.IsHidden))
            {
                var pose = thing.Pose.ToWorld(piece.Pose);
                if (piece.Solid != null)
                {
                    scene.Bounds = LevelBounds.Union(scene.Bounds, (piece with { Pose = pose }).Bounds());
                }

                Add(piece, pose, thing.Owner is { } owner && document.Registry.IsAlive(owner) ? () => OwnerOf(owner) : NumberOfMade);
            }
        }

        return scene;

        int NumberOfMade()
        {
            if (made < 0)
            {
                made = scene._names.Count;
                scene._names.Add("made while playing");
            }

            return made;
        }

        void Add(LevelPiece piece, Pose pose, Func<int> owner)
        {
            if (piece.Solid != null)
            {
                scene.AddSolid(piece.Solid, pose, piece.TexturePose, section, owner, MaterialOf, splitter, triangulator);
            }
            else if (section is { } plane && plane.DistanceTo(pose.Position) > 0)
            {
                scene.CutAway.Add(piece.Name);
            }
            else
            {
                scene.Markers.Add(new SceneMarker(pose.Position, pose.DirectionToWorld(new Double3(0, 0, -1)), owner()));
            }
        }

        SceneMaterial MaterialOf(string name)
        {
            if (!materials.TryGetValue(name, out var material))
            {
                materials.Add(name, material = findMaterial(name));
            }

            return material;
        }

        int OwnerOf(Entity entity)
        {
            var named = entity;
            if (options.Labels != LevelLabels.All && document.KindOf(entity) != LevelObjectKind.Entity)
            {
                var seen = new HashSet<Entity> { named };
                while (document.GroupOf(named) is { } group && seen.Add(group))
                {
                    named = group;
                }
            }

            if (!owners.TryGetValue(named, out var owner))
            {
                owners.Add(named, owner = scene._names.Count);
                scene._names.Add(document.NameOf(named));
            }

            return owner;
        }
    }

    // A picture has only so many pixels, so of a large ground every second, third or fourth corner is enough.
    private void AddGround(HeightField ground, SceneMaterial material, SolidPlane? section, int owner)
    {
        const int most = 320;
        var step = (Math.Max(ground.East, ground.South) + most - 1) / most;
        var (width, depth) = ((ground.East + step - 1) / step, (ground.South + step - 1) / step);
        var corners = new Double3[(width + 1) * (depth + 1)];
        for (var i = 0; i < corners.Length; i++)
        {
            corners[i] = ground.CornerAt(Math.Min(i % (width + 1) * step, ground.East), Math.Min(i / (width + 1) * step, ground.South));
        }

        for (var square = 0; square < width * depth; square++)
        {
            var a = square % width + (width + 1) * (square / width);
            var (b, c, d) = (a + 1, a + width + 1, a + width + 2);
            Triangle(a, c, d);
            Triangle(a, d, b);
            if (square % width == 0)
            {
                Border(a, c);
            }

            if (square % width == width - 1)
            {
                Border(b, d);
            }

            if (square / width == 0)
            {
                Border(a, b);
            }

            if (square / width == depth - 1)
            {
                Border(c, d);
            }
        }

        return;

        void Triangle(int one, int two, int three)
        {
            Double3[] at = [corners[one], corners[two], corners[three]];
            if (section is { } plane && plane.DistanceTo((at[0] + at[1] + at[2]) / 3) > 0)
            {
                return;
            }

            var skin = material.Texture == null && material.Ground == null ? null
                : new SceneSkin(material.Texture, material.Tint, Array.ConvertAll(at, corner => material.Image?.CoordinateAt((corner.X, -corner.Z)) ?? (corner.X, -corner.Z)), material.Ground);
            Polygons.Add(new ScenePolygon(at, [0, 1, 2], Double3.Cross(at[1] - at[0], at[2] - at[0]).Normalized(), material.Color, false, owner, skin));
        }

        void Border(int from, int to)
        {
            if (section is not { } plane || plane.DistanceTo((corners[from] + corners[to]) / 2) <= 0)
            {
                Edges.Add(new SceneEdge(corners[from], corners[to], null, null));
            }
        }
    }

    private void AddSolid(Solid solid, Pose pose, Pose texturePose, SolidPlane? section, Func<int> findOwner, Func<string, SceneMaterial> materialOf,
        ISolidSplitter splitter, ISolidTriangulator triangulator)
    {
        var cut = new HashSet<int>();
        if (section is { } plane)
        {
            // The splitter works relative to the solid's own origin.
            var normal = pose.DirectionToLocal(plane.Normal);
            var split = splitter.Split(solid, SolidPlane.FromPointNormal(pose.ToLocal(plane.Normal * plane.Distance), normal));
            if (split.Back == null)
            {
                return;
            }

            solid = split.Back;
            cut = split.BackCap.IsDefault ? [] : split.BackCap.ToHashSet();
        }

        var owner = findOwner();
        var shading = SolidShading.Of(solid);
        var normals = new Dictionary<int, Double3>();
        foreach (var face in solid.Faces)
        {
            var normal = pose.DirectionToWorld(solid.Normal(face)).Normalized();
            normals.Add(face.Id, normal);
            var isCut = cut.Contains(face.Id);
            var material = materialOf(face.Material);
            var skin = (material.Texture == null && material.Script == null) || isCut ? null
                : new SceneSkin(material.Texture, material.Tint, solid.Corners(face)
                    .Select(corner => face.Mapping.Project(corner, solid.Normal(face), texturePose)).Select(at => material.Image?.CoordinateAt(at) ?? at).ToArray(), material.Script);
            Polygons.Add(new ScenePolygon(solid.Corners(face).Select(pose.ToWorld).ToArray(),
                triangulator.Triangulate(solid, face), normal, material.Color, isCut, owner, skin,
                shading?.NormalsOf(face)?.Select(pose.DirectionToWorld).ToArray()));
        }

        var halfEdges = solid.Topology.HalfEdges;
        for (var i = 0; i < halfEdges.Length; i++)
        {
            var edge = halfEdges[i];
            if (edge.Twin >= 0 && halfEdges[edge.Twin].FaceId == edge.FaceId)
            {
                continue; // The line that joins a hole to the outline of its face is not to be seen.
            }

            if (edge.Twin < 0 || edge.Twin > i)
            {
                var line = new SolidEdge(edge.From, edge.To);
                Edges.Add(new SceneEdge(pose.ToWorld(solid.Position(edge.From)), pose.ToWorld(solid.Position(edge.To)),
                    normals[edge.FaceId], edge.Twin < 0 ? null : normals[halfEdges[edge.Twin].FaceId],
                    shading?.IsSoft(line) == true, shading?.IsSeam(line) == true));
            }
        }
    }
}
