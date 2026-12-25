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
/// <param name="scripts">Calculates the materials that are scripts. Null when no loaded module does.</param>
/// <param name="renderer">Writes pictures of those.</param>
public sealed class LevelExport(ISolidTriangulator triangulator, ILevelQueries queries, IMaterialPalette palette, ModulePacket packet, IMaterials? library = null,
    IMaterialImages? images = null, IPrefabs? prefabs = null, IMaterialScripts? scripts = null, ILevelViewRenderer? renderer = null)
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
            problems.AddRange(scene.Notes);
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
        var grounds = new List<string>();
        var skins = new Dictionary<(string, MaterialImageKind), (MaterialImage Image, MaterialImageFile File)?>();

        // Scripts become pictures. A material that looks different on floors than on walls becomes several.
        var drawing = scripts == null || renderer == null ? null : new ScriptPictures(scripts);
        var drawn = new Dictionary<string, (string Of, ScriptPicture Picture)?>(StringComparer.Ordinal);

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
        var own = materials.Where(name => drawn.GetValueOrDefault(name) != null).SelectMany(name =>
        {
            var made = drawn[name]!.Value.Picture;
            return new[] { (MaterialImageKind.Color, "", made.Color), (MaterialImageKind.Normal, "-bumps", made.Normals), ((MaterialImageKind)(-1), "-reflections", made.Reflections) }
                .Where(one => one.Item3 != null).Select(one => ((name, one.Item1), new MaterialImageFile(name.Replace('/', '-') + one.Item2, ".png", renderer!.ToPng(one.Item3!))));
        });
        var pictures = PicturesOf(own.Concat(Enum.GetValues<MaterialImageKind>().SelectMany(kind => materials.Where(name => SkinOf(name, kind) != null).Select(name => ((name, kind), SkinOf(name, kind)!.Value.File)))));
        var calculated = materials.Where(name => drawn.GetValueOrDefault(name) != null).ToDictionary(name => name, name => drawn[name]!.Value);
        return new ExportScene(nodes, materials)
        {
            Colors = materials.ToDictionary(name => name, name => calculated.TryGetValue(name, out var made) ? palette.TintOf(document, made.Of) : SkinOf(name) == null ? palette.ColorOf(document, name) : palette.TintOf(document, name)),
            Images = PicturesOfKind(MaterialImageKind.Color),
            Normals = PicturesOfKind(MaterialImageKind.Normal),
            Reflections = PicturesOfKind((MaterialImageKind)(-1)),
            Surfaces = materials.Select(name => (Name: name, Surface: calculated.TryGetValue(name, out var made) ? made.Picture.Surface : library?.Find(name)?.Surface)).Where(one => one.Surface != null)
                .ToDictionary(one => one.Name, one => one.Surface!.Value),
            Parts = materials.Select(name => (Name: name, library?.Find(calculated.TryGetValue(name, out var made) ? made.Of : name)?.Parts)).Where(one => one.Parts?.Count > 0)
                .ToDictionary(one => one.Name, one => one.Parts!),
            Notes = NotesOn()
        };

        List<string> NotesOn()
        {
            var notes = new List<string>();
            foreach (var (material, picture) in calculated.Values.DistinctBy(made => made.Of).OrderBy(made => made.Of, StringComparer.Ordinal))
            {
                var script = scripts!.Load(material)!.Shader;
                notes.Add($"\"{material}\" is calculated by a script, which other programs cannot run. The file has pictures of {ScriptPictures.Size} x {ScriptPictures.Size} m of it instead, and they repeat."
                          + (script.UsesTime ? " It does not move in them." : "") + (picture.Surface is { Glow: > 0 } or { Transparency: > 0 } ? " How much it glows and how see-through it is, is the same everywhere." : ""));
            }

            notes.AddRange(grounds);
            foreach (var material in materials.Where(name => library?.Find(name)?.Script != null && !calculated.ContainsKey(name)))
            {
                notes.Add($"\"{material}\" is calculated by a script that does not work, so the file has only its colour. material-check says what is wrong.");
            }

            return notes;
        }

        // What a face is called in the file, and where its corners are in the pictures.
        (string Material, MaterialImage? Image) LookOf(string material, Vector3 normal)
        {
            if (drawing == null || library?.Find(material)?.Script == null)
            {
                return (material, ImageOf(material));
            }

            var way = drawing.WayOf(material, normal);
            var name = $"{material} {ScriptPictures.Ways[way].Name}".TrimEnd();
            if (!drawn.TryGetValue(name, out var made))
            {
                drawn.Add(name, made = drawing.Draw(material, way) is { } picture ? (material, picture) : null);
            }

            return made == null ? (material, null) : (name, new MaterialImage(name, ScriptPictures.Size, ScriptPictures.Size));
        }

        Dictionary<string, ExportImage> PicturesOfKind(MaterialImageKind kind)
        {
            return pictures.Where(picture => picture.Key.Kind == kind).ToDictionary(picture => picture.Key.Material, picture => picture.Value);
        }

        void Add(Entity entity, int parent, Pose? around)
        {
            var kind = document.KindOf(entity);
            if (!added.Add(entity) || kind is LevelObjectKind.Layer or LevelObjectKind.Joint or LevelObjectKind.Guide or LevelObjectKind.Dimension or LevelObjectKind.Material or LevelObjectKind.Other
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
                Mesh = content == null && document.TryGetSolid(entity, out var solid) ? BuildMesh(solid, pose, LookOf) : null
            });

            var index = nodes.Count - 1;
            if (document.Values.SurfaceOf(entity) is { } ground)
            {
                var of = document.Registry.Get<HeightSurface>(entity).Material;
                nodes[index] = nodes[index] with { Mesh = BuildGround(ground, LookOf(of, Vector3.UnitY), out var step) };
                if (step > 1)
                {
                    grounds.Add($"{document.NameOf(entity)} has {ground.East} x {ground.South} squares. The file has every {step}. corner of it.");
                }

                if (scripts?.Load(of)?.Shader.Shared.Any(value => value.IsPerCell) == true)
                {
                    grounds.Add($"\"{of}\" on {document.NameOf(entity)} looks different from cell to cell in the level. In the file it is the same everywhere.");
                }
            }

            foreach (var member in children[entity])
            {
                Add(member, index, kind is LevelObjectKind.Living or LevelObjectKind.Repeat ? pose : null);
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
                shared[solid] = known = (texture, BuildMesh(solid, texture, LookOf));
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

    // Other programs struggle with some million triangles, and so does a file made of text.
    private static ExportMesh BuildGround(HeightField ground, (string Material, MaterialImage? Image) look, out int step)
    {
        const int most = 512;
        step = (Math.Max(ground.East, ground.South) + most - 1) / most;
        var (by, polygons) = (step, new List<ExportPolygon>());
        for (var south = 0; south < ground.South; south += step)
        {
            for (var east = 0; east < ground.East; east += step)
            {
                var (a, b, c, d) = (At(east, south), At(east + by, south), At(east, south + by), At(east + by, south + by));
                Add(a, c, d);
                Add(a, d, b);
            }
        }

        return new ExportMesh(polygons, false);

        Vector3 At(int east, int south)
        {
            return ground.CornerAt(Math.Min(east, ground.East), Math.Min(south, ground.South));
        }

        void Add(Vector3 one, Vector3 two, Vector3 three)
        {
            polygons.Add(new ExportPolygon(look.Material, Vector3.Normalize(Vector3.Cross(two - one, three - one)), [Corner(one), Corner(two), Corner(three)], [0, 1, 2], false));
        }

        ExportCorner Corner(Vector3 place)
        {
            (double X, double Y) metres = (place.X, -place.Z);
            var (u, v) = look.Image?.CoordinateAt(metres) ?? metres;
            return new ExportCorner(place, new Vector2((float)u, (float)v));
        }
    }

    private ExportMesh BuildMesh(Solid solid, Pose pose, Func<string, Vector3, (string Material, MaterialImage? Image)> lookOf)
    {
        var polygons = new List<ExportPolygon>();
        var shading = SolidShading.Of(solid);
        foreach (var face in solid.Faces)
        {
            var triangles = triangulator.Triangulate(solid, face);
            var normal = solid.Normal(face);
            if (triangles.Length == 0 || normal == Double3.Zero)
            {
                continue; // A face without area.
            }

            var corners = solid.Corners(face);
            var normals = shading?.NormalsOf(face);
            var (material, image) = lookOf(face.Material, pose.DirectionToWorld(normal).ToVector3());
            polygons.Add(new ExportPolygon(material, normal.ToVector3(),
                [
                    .. corners.Select((corner, i) =>
                    {
                        var texture = face.Mapping.Project(corner, normal, pose);
                        var (u, v) = image?.CoordinateAt(texture) ?? texture;
                        return new ExportCorner(corner.ToVector3(), new Vector2((float)u, (float)v), normals?[i].ToVector3());
                    })
                ],
                [.. triangles],
                solid.Loops(face).Length > 1));
        }

        return new ExportMesh(polygons, queries.Validate(solid).IsConvex);
    }
}
