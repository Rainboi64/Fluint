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
using Fluint.Layer.Threading;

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
/// <param name="grower">Lets living objects grow. Null when no loaded module does.</param>
public sealed class LevelExport(ISolidTriangulator triangulator, ILevelQueries queries, IMaterialPalette palette, ModulePacket packet, IMaterials? library = null,
    IMaterialImages? images = null, IPrefabs? prefabs = null, IMaterialScripts? scripts = null, ILevelViewRenderer? renderer = null, IGrower? grower = null)
    : ILevelExport
{
    // Pictures of how rough and metallic something is have no kind of their own, because no material brings one.
    private const MaterialImageKind Reflections = (MaterialImageKind)(-1);

    private const int HashedAtOnce = 65536;

    public IReadOnlyList<LevelExportFormat> GetFormats()
    {
        return packet.GetInstances<ILevelExporter>().Select(exporter => exporter.Format)
            .OrderBy(format => format.Name, StringComparer.Ordinal).ToList();
    }

    public LevelExportResult Export(LevelDocument document, string format, LevelExportOptions? options = null)
    {
        return Begin(document, format, options, false).ToEnd();
    }

    public Steps<LevelExportResult> Begin(LevelDocument document, string format, LevelExportOptions? options = null)
    {
        return Begin(document, format, options, true);
    }

    // In one go every row of a picture is done at the same time, as many as there are threads.
    private Steps<LevelExportResult> Begin(LevelDocument document, string format, LevelExportOptions? options, bool inPieces)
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
            1 => new Steps<LevelExportResult>(Pieces()),
            0 => throw new LevelEditException("unknown_format", $"There is no exporter for \"{format}\".",
                $"There are: {string.Join(", ", GetFormats().Select(known => known.Name))}."),
            _ => throw new LevelEditException("ambiguous_format",
                $"Several modules export \"{format}\": {string.Join(", ", matches.Select(m => m.GetType().FullName))}.",
                "Deactivate all but one of them in the module manifest.")
        };

        IEnumerable<LevelExportResult?> Pieces()
        {
            var building = Build(document, options, inPieces);
            while (building.Next())
            {
                yield return null;
            }

            var scene = building.Result;
            yield return null;
            var result = matches[0].Export(scene, options);
            var problems = document.PrefabProblems().Where(item => options.IncludeHidden || !document.IsHidden(item.Copy))
                .GroupBy(item => item.Problem).Select(group => $"{group.Count()} {(group.Count() == 1 ? "copy is" : "copies are")} not complete in the file. {group.Key}").ToList();
            problems.AddRange(scene.Materials.SelectMany(name => new[] { scene.Images.ContainsKey(name) ? null : images?.Load(name)?.Problem, scene.Normals.ContainsKey(name) ? null : images?.Load(name, MaterialImageKind.Normal)?.Problem }).OfType<string>().Distinct());
            problems.AddRange(scene.Notes);
            yield return problems.Count > 0 ? result with { Warnings = [.. problems, .. result.Warnings] } : result;
        }
    }

    public ExportScene BuildScene(LevelDocument document, LevelExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Build(document, options, false).ToEnd();
    }

    private Steps<ExportScene> Build(LevelDocument document, LevelExportOptions? options, bool inPieces)
    {
        document.Sharing?.RequireSave();
        return new Steps<ExportScene>(ScenePieces(document, options, inPieces));
    }

    private IEnumerable<ExportScene?> ScenePieces(LevelDocument document, LevelExportOptions? options, bool inPieces)
    {
        // Half a tree in a file is worse than waiting for it.
        prefabs?.Update(document, inPieces ? default : TimeSpan.MaxValue);
        while (inPieces && grower != null && document.Growths.HasAny && !grower.Wait(document, TimeSpan.FromMilliseconds(5)))
        {
            yield return null;
        }

        prefabs?.Update(document, TimeSpan.MaxValue);
        var pace = new Pace();
        var includeHidden = options?.IncludeHidden ?? false;
        var nodes = new List<ExportNode>();
        var added = new HashSet<Entity>();
        var shared = new Dictionary<Solid, (Pose Texture, ExportMesh Mesh)>(ReferenceEqualityComparer.Instance);
        var grounds = new List<string>();
        var skins = new Dictionary<(string, MaterialImageKind), (MaterialImage Image, MaterialImageFile File)?>();

        // Scripts become pictures. A material that looks different on floors than on walls becomes several.
        var drawing = scripts == null || renderer == null ? null : new ScriptPictures(scripts);
        // They are drawn when it is known which are needed.
        var drawn = new Dictionary<string, (string Of, int Way, MaterialScript Script)?>(StringComparer.Ordinal);

        // Objects outside of any group first, and the members of a group right after it.
        var children = document.Objects().ToLookup(document.GroupOf);
        foreach (var _ in children[null].SelectMany(entity => Add(entity, -1, null)).Where(_ => pace.IsOver))
        {
            yield return null;
            pace.Begin();
        }

        // Groups that two users put into each other are in no list above. Export them flat rather than not at all.
        foreach (var _ in document.Objects().Where(entity => !added.Contains(entity)).SelectMany(entity => Add(entity, -1, null)).Where(_ => pace.IsOver))
        {
            yield return null;
            pace.Begin();
        }

        var made = new Dictionary<string, ScriptPicture>(StringComparer.Ordinal);
        foreach (var (name, of) in drawn)
        {
            if (of is { } one)
            {
                var steps = drawing!.Draw(one.Script, one.Of, one.Way, inPieces);
                while (steps.Next())
                {
                    yield return null;
                }

                made.Add(name, steps.Result);
            }
        }

        var materials = nodes.Where(node => node.Mesh != null).SelectMany(node => node.Mesh!.Polygons)
            .Select(polygon => polygon.Material).Distinct().Order(StringComparer.Ordinal).ToList();
        var files = new List<((string, MaterialImageKind) Of, MaterialImageFile File)>();
        foreach (var name in materials.Where(made.ContainsKey))
        {
            var picture = made[name];
            foreach (var (kind, ending, image) in new[] { (MaterialImageKind.Color, "", picture.Color), (MaterialImageKind.Normal, "-bumps", picture.Normals), (Reflections, "-reflections", picture.Reflections) })
            {
                if (image == null)
                {
                    continue;
                }

                var writing = renderer!.BeginPng(image);
                while (writing.Next())
                {
                    yield return null;
                }

                files.Add(((name, kind), new MaterialImageFile(name.Replace('/', '-') + ending, ".png", writing.Result)));
            }
        }

        files.AddRange(Enum.GetValues<MaterialImageKind>().SelectMany(kind => materials.Where(name => SkinOf(name, kind) != null).Select(name => ((name, kind), SkinOf(name, kind)!.Value.File))));
        yield return null;
        var naming = new Steps<Dictionary<(string Material, MaterialImageKind Kind), ExportImage>>(PicturesOf(files));
        while (naming.Next())
        {
            yield return null;
        }

        var pictures = naming.Result;
        var calculated = materials.Where(made.ContainsKey).ToDictionary(name => name, name => (drawn[name]!.Value.Of, Picture: made[name], drawn[name]!.Value.Script.Shader));
        yield return new ExportScene(nodes, materials)
        {
            Colors = materials.ToDictionary(name => name, name => calculated.TryGetValue(name, out var one) ? palette.TintOf(document, one.Of) : SkinOf(name) == null ? palette.ColorOf(document, name) : palette.TintOf(document, name)),
            Images = PicturesOfKind(MaterialImageKind.Color),
            Normals = PicturesOfKind(MaterialImageKind.Normal),
            Reflections = PicturesOfKind(Reflections),
            Surfaces = materials.Select(name => (Name: name, Surface: calculated.TryGetValue(name, out var one) ? one.Picture.Surface : library?.Find(name)?.Surface)).Where(one => one.Surface != null)
                .ToDictionary(one => one.Name, one => one.Surface!.Value),
            Parts = materials.Select(name => (Name: name, library?.Find(calculated.TryGetValue(name, out var one) ? one.Of : name)?.Parts)).Where(one => one.Parts?.Count > 0)
                .ToDictionary(one => one.Name, one => one.Parts!),
            Notes = NotesOn()
        };

        List<string> NotesOn()
        {
            var notes = new List<string>();
            foreach (var (material, picture, script) in calculated.Values.DistinctBy(one => one.Of).OrderBy(one => one.Of, StringComparer.Ordinal))
            {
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
            if (!drawn.TryGetValue(name, out var known))
            {
                drawn.Add(name, known = scripts!.Load(material) is { } script ? (material, way, script) : null);
            }

            return known == null ? (material, null) : (name, new MaterialImage(name, ScriptPictures.Size, ScriptPictures.Size));
        }

        Dictionary<string, ExportImage> PicturesOfKind(MaterialImageKind kind)
        {
            return pictures.Where(picture => picture.Key.Kind == kind).ToDictionary(picture => picture.Key.Material, picture => picture.Value);
        }

        // Something for each object that was added, so that there can be a pause.
        IEnumerable<int> Add(Entity entity, int parent, Pose? around)
        {
            var kind = document.KindOf(entity);
            if (!added.Add(entity) || kind is LevelObjectKind.Layer or LevelObjectKind.Joint or LevelObjectKind.Guide or LevelObjectKind.Dimension or LevelObjectKind.Material or LevelObjectKind.Other
                                   || (!includeHidden && document.IsHidden(entity)))
            {
                yield break;
            }

            var pose = kind == LevelObjectKind.Group ? Pose.Identity : document.PoseOf(entity);
            var content = document.ContentOf(entity);
            if (kind == LevelObjectKind.Piece && content is { Pieces.Length: 0 })
            {
                yield break; // Removed by hand, or lost.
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

            yield return index;
            foreach (var below in children[entity].SelectMany(member => Add(member, index, kind is LevelObjectKind.Living or LevelObjectKind.Repeat ? pose : null)))
            {
                yield return below;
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
                yield return index;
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
    private static IEnumerable<Dictionary<(string Material, MaterialImageKind Kind), ExportImage>?> PicturesOf(IEnumerable<((string, MaterialImageKind) Of, MaterialImageFile File)> files)
    {
        var (images, byContent, names) = (new Dictionary<(string, MaterialImageKind), ExportImage>(), new Dictionary<string, ExportImage>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var pace = new Pace();
        foreach (var (of, file) in files)
        {
            using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (var at = 0; at < file.Content.Length; at += HashedAtOnce)
            {
                sum.AppendData(file.Content, at, Math.Min(HashedAtOnce, file.Content.Length - at));
                if (pace.IsOver)
                {
                    yield return null;
                    pace.Begin();
                }
            }

            var hash = Convert.ToHexString(sum.GetHashAndReset());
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

        yield return images;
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
