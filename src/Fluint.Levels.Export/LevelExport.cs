//
// LevelExport.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Export;

/// <summary>Prepares a document for exporters and hands it to the one for the format.</summary>
/// <param name="triangulator">Cuts faces into triangles.</param>
/// <param name="queries">Knows whether a solid is convex.</param>
/// <param name="palette">Knows the colours of materials.</param>
/// <param name="packet">Only for looking up the exporters at the moment they are used.</param>
/// <param name="library">Has the parts of materials. Null when no loaded module reads them.</param>
/// <param name="images">Has their images. Null when no loaded module reads them.</param>
/// <param name="prefabs">Makes sure that everything is grown.</param>
public sealed class LevelExport(ISolidTriangulator triangulator, ILevelQueries queries, IMaterialPalette palette, ModulePacket packet, IMaterials? library = null,
    IMaterialImages? images = null, IPrefabs? prefabs = null)
    : ILevelExport
{
    public IReadOnlyList<LevelExportFormat> GetFormats()
    {
        return packet.GetInstances<ILevelExporter>().Select(exporter => exporter.Format)
            .OrderBy(format => format.Name, StringComparer.Ordinal).ToList();
    }

    public LevelExportResult Export(LevelDocument document, string format, LevelExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        options ??= new LevelExportOptions();
        if (string.IsNullOrWhiteSpace(options.Name) || Path.GetFileName(options.Name) != options.Name
                                                    || options.Name.Contains('\\') || options.Name.Any(char.IsControl))
        {
            throw new LevelEditException("invalid_path", $"\"{options.Name}\" is not a file name.",
                "Give a name without folder and ending, for example \"level\".");
        }

        var matches = packet.GetInstances<ILevelExporter>()
            .Where(exporter => string.Equals(exporter.Format.Name, format, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count switch
        {
            1 => Finish(BuildScene(document, options)),
            0 => throw new LevelEditException("unknown_format", $"There is no exporter for \"{format}\".",
                $"There are: {string.Join(", ", GetFormats().Select(known => known.Name))}."),
            _ => throw new LevelEditException("ambiguous_format",
                $"Several modules export \"{format}\": {string.Join(", ", matches.Select(m => m.GetType().FullName))}.",
                "Deactivate all but one of them in the module manifest.")
        };

        LevelExportResult Finish(ExportScene scene)
        {
            var result = matches[0].Export(scene, options);
            var problems = document.PrefabProblems().Where(item => options.IncludeHidden || !document.IsHidden(item.Copy))
                .GroupBy(item => item.Problem).Select(group => $"{group.Count()} {(group.Count() == 1 ? "copy is" : "copies are")} not complete in the file. {group.Key}").ToList();
            problems.AddRange(scene.Materials.SelectMany(name => new[] { scene.Images.ContainsKey(name) ? null : images?.Load(name)?.Problem, scene.Normals.ContainsKey(name) ? null : images?.Load(name, MaterialImageKind.Normal)?.Problem }).OfType<string>().Distinct());
            return problems.Count > 0 ? result with { Warnings = [.. problems, .. result.Warnings] } : result;
        }
    }

    public ExportScene BuildScene(LevelDocument document, LevelExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Sharing?.RequireSave();
        prefabs?.Update(document, TimeSpan.MaxValue); // Half a tree in a file is worse than waiting for it.
        var includeHidden = options?.IncludeHidden ?? false;
        var nodes = new List<ExportNode>();
        var added = new HashSet<Entity>();
        var shared = new Dictionary<Solid, (Pose Texture, ExportMesh Mesh)>(ReferenceEqualityComparer.Instance);
        var skins = new Dictionary<(string, MaterialImageKind), (MaterialImage Image, MaterialImageFile File)?>();

        // Objects outside of any group first, and the members of a group right after it.
        var children = document.Objects().ToLookup(document.GroupOf);
        foreach (var entity in children[null])
        {
            Add(entity, -1, null);
        }

        // Groups that two users put into each other are in no list above. Export them flat rather than not at all.
        foreach (var entity in document.Objects().Where(entity => !added.Contains(entity)))
        {
            Add(entity, -1, null);
        }

        var materials = nodes.Where(node => node.Mesh != null).SelectMany(node => node.Mesh!.Polygons)
            .Select(polygon => polygon.Material).Distinct().Order(StringComparer.Ordinal).ToList();
        var pictures = PicturesOf(Enum.GetValues<MaterialImageKind>().SelectMany(kind => materials.Where(name => SkinOf(name, kind) != null).Select(name => ((name, kind), SkinOf(name, kind)!.Value.File))));
        return new ExportScene(nodes, materials)
        {
            Colors = materials.ToDictionary(name => name, name => SkinOf(name) == null ? palette.ColorOf(document, name) : palette.TintOf(document, name)),
            Images = PicturesOfKind(MaterialImageKind.Color),
            Normals = PicturesOfKind(MaterialImageKind.Normal),
            Surfaces = materials.Select(name => library?.Find(name)).OfType<Material>().ToDictionary(material => material.Name, material => material.Surface),
            Parts = materials.Select(name => library?.Find(name)).OfType<Material>().Where(material => material.Parts.Count > 0)
                .ToDictionary(material => material.Name, material => material.Parts)
        };

        Dictionary<string, ExportImage> PicturesOfKind(MaterialImageKind kind)
        {
            return pictures.Where(picture => picture.Key.Kind == kind).ToDictionary(picture => picture.Key.Material, picture => picture.Value);
        }

        void Add(Entity entity, int parent, Pose? around)
        {
            var kind = document.KindOf(entity);
            if (!added.Add(entity) || kind is LevelObjectKind.Layer or LevelObjectKind.Joint or LevelObjectKind.Material or LevelObjectKind.Other
                                   || (!includeHidden && document.IsHidden(entity)))
            {
                return;
            }

            var pose = kind == LevelObjectKind.Group ? Pose.Identity : document.PoseOf(entity);
            var content = document.ContentOf(entity);
            if (kind == LevelObjectKind.Piece && content is { Pieces.Length: 0 })
            {
                return; // Removed by hand, or lost.
            }

            var isEntity = document.Registry.TryGet<EntityClass>(entity, out var data);
            nodes.Add(new ExportNode
            {
                Id = document.IdOf(entity),
                Name = document.NameOf(entity),
                Parent = parent,
                Kind = kind,
                Pose = pose,
                Local = around?.ToLocal(pose),
                Prefab = content is { Path.Length: > 0 } ? content.Path : null,
                Layer = document.LayerOf(entity) is { } layer ? document.NameOf(layer) : null,
                EntityClass = isEntity ? data.ClassName : null,
                Properties = isEntity ? data.Properties : PropertyMap.Empty,
                Mesh = content == null && document.TryGetSolid(entity, out var solid) ? BuildMesh(solid, pose, ImageOf) : null
            });

            var index = nodes.Count - 1;
            foreach (var member in children[entity])
            {
                Add(member, index, kind == LevelObjectKind.Living ? pose : null);
            }

            foreach (var part in content?.Pieces.Where(part => !part.IsPlaceholder && (includeHidden || !part.IsHidden)) ?? [])
            {
                nodes.Add(new ExportNode
                {
                    Id = part.Id,
                    Name = $"{document.NameOf(entity)}/{part.Name}",
                    Parent = index,
                    Kind = !part.IsPoint ? LevelObjectKind.Solid : LevelObjectKind.Entity,
                    Pose = pose.ToWorld(part.Pose),
                    Local = part.Pose,
                    Layer = nodes[index].Layer,
                    EntityClass = part.Role?.ClassName,
                    Properties = part.Role?.Properties ?? PropertyMap.Empty,
                    Mesh = part.Solid != null ? SharedMesh(part.Solid, part.TexturePose) : null
                });
            }
        }

        // Both cover the same part of a wall, so either says where the corners are.
        MaterialImage? ImageOf(string material)
        {
            return (SkinOf(material) ?? SkinOf(material, MaterialImageKind.Normal))?.Image;
        }

        (MaterialImage Image, MaterialImageFile File)? SkinOf(string material, MaterialImageKind kind = MaterialImageKind.Color)
        {
            if (!skins.TryGetValue((material, kind), out var skin))
            {
                skin = images?.FileOf(material, kind) is { } file && images.Load(material, kind) is { } image ? (image, file) : null;
                skins.Add((material, kind), skin);
            }

            return skin;
        }

        ExportMesh SharedMesh(Solid solid, Pose texture)
        {
            if (!shared.TryGetValue(solid, out var known) || known.Texture != texture)
            {
                shared[solid] = known = (texture, BuildMesh(solid, texture, ImageOf));
            }

            return known.Mesh;
        }
    }

    // In the order of the materials, so that the names stay the same as long as the materials do.
    private static Dictionary<(string Material, MaterialImageKind Kind), ExportImage> PicturesOf(IEnumerable<((string, MaterialImageKind) Of, MaterialImageFile File)> files)
    {
        var (images, byContent, names) = (new Dictionary<(string, MaterialImageKind), ExportImage>(), new Dictionary<string, ExportImage>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach (var (of, file) in files)
        {
            var hash = Convert.ToHexString(SHA256.HashData(file.Content));
            if (!byContent.TryGetValue(hash, out var image))
            {
                // Some readers of OBJ and glTF stumble over spaces and letters with accents.
                var name = string.Concat(file.Name.Select(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_' ? letter : '_'));
                var free = name;
                for (var i = 2; !names.Add(free); i++)
                {
                    free = $"{name}-{i}";
                }

                byContent.Add(hash, image = new ExportImage(free + file.Ending, file.Content));
            }

            images.Add(of, image);
        }

        return images;
    }

    private ExportMesh BuildMesh(Solid solid, Pose pose, Func<string, MaterialImage?> imageOf)
    {
        var polygons = new List<ExportPolygon>();
        foreach (var face in solid.Faces)
        {
            var triangles = triangulator.Triangulate(solid, face);
            var normal = solid.Normal(face);
            if (triangles.Length == 0 || normal == Double3.Zero)
            {
                continue; // A face without area.
            }

            var corners = solid.Corners(face);
            var image = imageOf(face.Material);
            polygons.Add(new ExportPolygon(face.Material, normal.ToVector3(),
                [
                    .. corners.Select(corner =>
                    {
                        var texture = face.Mapping.Project(corner, normal, pose);
                        var (u, v) = image?.CoordinateAt(texture) ?? texture;
                        return new ExportCorner(corner.ToVector3(), new Vector2((float)u, (float)v));
                    })
                ],
                [.. triangles],
                solid.Loops(face).Length > 1));
        }

        return new ExportMesh(polygons, queries.Validate(solid).IsConvex);
    }
}
