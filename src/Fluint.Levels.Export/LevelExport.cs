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
/// <param name="prefabs">Makes sure that everything is grown.</param>
public sealed class LevelExport(ISolidTriangulator triangulator, ILevelQueries queries, IMaterialPalette palette, ModulePacket packet, IMaterials? library = null, IPrefabs? prefabs = null)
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
            1 => WithPrefabProblems(matches[0].Export(BuildScene(document, options), options)),
            0 => throw new LevelEditException("unknown_format", $"There is no exporter for \"{format}\".",
                $"There are: {string.Join(", ", GetFormats().Select(known => known.Name))}."),
            _ => throw new LevelEditException("ambiguous_format",
                $"Several modules export \"{format}\": {string.Join(", ", matches.Select(m => m.GetType().FullName))}.",
                "Deactivate all but one of them in the module manifest.")
        };

        LevelExportResult WithPrefabProblems(LevelExportResult result)
        {
            var problems = document.PrefabProblems().Where(item => options.IncludeHidden || !document.IsHidden(item.Copy))
                .GroupBy(item => item.Problem).Select(group => $"{group.Count()} {(group.Count() == 1 ? "copy is" : "copies are")} not complete in the file. {group.Key}").ToList();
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
        return new ExportScene(nodes, materials) 
        {
            Colors = materials.ToDictionary(name => name, name => palette.ColorOf(document, name)),
            Parts = materials.Select(name => library?.Find(name)).OfType<Material>().Where(material => material.Parts.Count > 0)
                .ToDictionary(material => material.Name, material => material.Parts)
        };

        void Add(Entity entity, int parent, Pose? around)
        {
            var kind = document.KindOf(entity);
            if (!added.Add(entity) || kind is LevelObjectKind.Layer or LevelObjectKind.Material or LevelObjectKind.Other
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
                Mesh = content == null && document.TryGetSolid(entity, out var solid) ? BuildMesh(solid, pose) : null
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
                    Kind = part.Solid != null ? LevelObjectKind.Solid : LevelObjectKind.Entity,
                    Pose = pose.ToWorld(part.Pose),
                    Local = part.Pose,
                    Layer = nodes[index].Layer,
                    EntityClass = part.Role?.ClassName,
                    Properties = part.Role?.Properties ?? PropertyMap.Empty,
                    Mesh = part.Solid != null ? SharedMesh(part.Solid, part.TexturePose) : null
                });
            }
        }

        ExportMesh SharedMesh(Solid solid, Pose texture)
        {
            if (!shared.TryGetValue(solid, out var known) || known.Texture != texture)
            {
                shared[solid] = known = (texture, BuildMesh(solid, texture));
            }

            return known.Mesh;
        }
    }

    private ExportMesh BuildMesh(Solid solid, Pose pose)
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
            polygons.Add(new ExportPolygon(face.Material, normal.ToVector3(),
                [
                    .. corners.Select(corner =>
                    {
                        var (u, v) = face.Mapping.Project(corner, normal, pose);
                        return new ExportCorner(corner.ToVector3(), new Vector2((float)u, (float)v));
                    })
                ],
                [.. triangles],
                solid.Loops(face).Length > 1));
        }

        return new ExportMesh(polygons, queries.Validate(solid).IsConvex);
    }
}
