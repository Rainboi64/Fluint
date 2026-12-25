//
// GltfExporter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Export;

/// <summary>glTF 2.0 in one binary file.</summary>
public sealed class GlbExporter(ILevelLights? lights = null) : ILevelExporter
{
    private const uint Magic = 0x46546C67; // "glTF"
    private const uint JsonChunk = 0x4E4F534A; // "JSON"
    private const uint BinaryChunk = 0x004E4942; // "BIN\0"

    public LevelExportFormat Format => new("glb",
        "glTF 2.0 in one file. The best choice for Unity, Unreal, Godot and Blender: hierarchy, names, materials, texture coordinates and entity properties.");

    public LevelExportResult Export(ExportScene scene, LevelExportOptions options)
    {
        var (json, binary) = GltfWriter.Write(scene, lights, null, null);
        var text = Padded(Encoding.UTF8.GetBytes(json.ToJsonString()), (byte)' ');

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            // BinaryWriter is little-endian on every machine, which is what the format wants.
            writer.Write(Magic);
            writer.Write(2u);
            writer.Write((uint)(12 + 8 + text.Length + (binary.Length > 0 ? 8 + binary.Length : 0)));
            writer.Write((uint)text.Length);
            writer.Write(JsonChunk);
            writer.Write(text);
            if (binary.Length > 0)
            {
                writer.Write((uint)binary.Length);
                writer.Write(BinaryChunk);
                writer.Write(binary);
            }
        }

        return new LevelExportResult([new LevelExportFile(options.Name + ".glb", stream.ToArray())], []);
    }

    // Every chunk's length must be a multiple of four.
    private static byte[] Padded(byte[] bytes, byte filler)
    {
        var padded = new byte[(bytes.Length + 3) / 4 * 4];
        padded.AsSpan().Fill(filler);
        bytes.CopyTo(padded, 0);
        return padded;
    }
}

/// <summary>glTF 2.0 as readable JSON with a separate file for the numbers.</summary>
public sealed class GltfExporter(ILevelLights? lights = null) : ILevelExporter
{
    public LevelExportFormat Format => new("gltf",
        "glTF 2.0 as readable JSON plus a .bin file. The same content as glb, for tools and version control that prefer text.");

    public LevelExportResult Export(ExportScene scene, LevelExportOptions options)
    {
        var binaryName = options.Name + ".bin";
        var (json, binary) = GltfWriter.Write(scene, lights, Uri.EscapeDataString(binaryName), image => Uri.EscapeDataString(FileFor(image)));
        var text = Encoding.UTF8.GetBytes(json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        var files = new List<LevelExportFile> { new(options.Name + ".gltf", text) };
        if (binary.Length > 0)
        {
            files.Add(new LevelExportFile(binaryName, binary));
        }

        files.AddRange(scene.Images.Values.Concat(scene.Normals.Values).Concat(scene.Reflections.Values).Distinct().Select(image => new LevelExportFile(FileFor(image), image.Content)));
        return new LevelExportResult(files, []);

        string FileFor(ExportImage image)
        {
            return $"{options.Name}.{image.Name}";
        }
    }
}

/// <summary>
///     Builds the glTF document. glTF has the same axes, handedness and unit as a level and the same winding, so
///     positions and rotations are written as they are. Only the texture coordinate v is turned around.
/// </summary>
internal static class GltfWriter
{
    private const int Float = 5126;
    private const int UnsignedInt = 5125;
    private const int VertexData = 34962;
    private const int IndexData = 34963;

    private const string LightExtension = "KHR_lights_punctual";
    private const string GlowExtension = "KHR_materials_emissive_strength";
    private const int Linear = 9729;
    private const int LinearMipmapLinear = 9987;
    private const int Repeat = 10497;

    /// <param name="scene">What to write.</param>
    /// <param name="binaryUri">Where the numbers are, or null when they are in the same file.</param>
    /// <param name="imageUri">The same for each image.</param>
    public static (JsonObject Json, byte[] Binary) Write(ExportScene scene, ILevelLights? lights, string? binaryUri, Func<ExportImage, string>? imageUri)
    {
        var images = scene.Images.Values.Concat(scene.Normals.Values).Concat(scene.Reflections.Values).Distinct().ToList();
        var positions = new NumberBuffer();
        var normals = new NumberBuffer();
        var uvs = new NumberBuffer();
        var indices = new NumberBuffer();
        var accessors = new JsonArray();
        var meshes = new JsonArray();
        var nodes = new JsonArray();
        var shining = new JsonArray();
        var materialIndex = scene.Materials.Select((name, index) => (name, index)).ToDictionary(p => p.name, p => p.index);

        var childrenOf = Enumerable.Range(0, scene.Nodes.Count).ToLookup(child => scene.Nodes[child].Parent);
        var written = new Dictionary<ExportMesh, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < scene.Nodes.Count; i++)
        {
            var source = scene.Nodes[i];
            var node = new JsonObject { ["name"] = source.Name };
            var pose = source.Local ?? source.Pose;
            var p = pose.Position;
            if (p.X != 0 || p.Y != 0 || p.Z != 0)
            {
                node["translation"] = new JsonArray(p.X, p.Y, p.Z);
            }

            var q = pose.Rotation;
            if (q.X != 0 || q.Y != 0 || q.Z != 0)
            {
                node["rotation"] = new JsonArray(q.X, q.Y, q.Z, q.W);
            }

            var children = childrenOf[i].ToArray();
            if (children.Length > 0)
            {
                node["children"] = new JsonArray(children.Select(child => (JsonNode)child).ToArray());
            }

            if (source.Mesh is { Polygons.Count: > 0 } mesh)
            {
                // Copies of a prefab have the same mesh, which is then in the file once.
                if (!written.TryGetValue(mesh, out var index))
                {
                    written.Add(mesh, index = meshes.Count);
                    meshes.Add(new JsonObject { ["name"] = source.Name, ["primitives"] = WritePrimitives(mesh) });
                }

                node["mesh"] = index;
            }

            if (WriteLight(source, lights) is { } light)
            {
                node["extensions"] = new JsonObject { [LightExtension] = new JsonObject { ["light"] = shining.Count } };
                shining.Add(light);
            }

            node["extras"] = WriteExtras(source);
            nodes.Add(node);
        }

        // One stretch of the file per kind of number, one after the other.
        var binary = new MemoryStream();
        var views = new JsonArray();
        foreach (var (buffer, stride) in new[] { (positions, 12), (normals, 12), (uvs, 8), (indices, 0) })
        {
            if (buffer.Length == 0)
            {
                continue;
            }

            var view = new JsonObject { ["buffer"] = 0, ["byteOffset"] = binary.Length, ["byteLength"] = buffer.Length };
            if (stride > 0)
            {
                view["byteStride"] = stride;
            }

            view["target"] = stride > 0 ? VertexData : IndexData;
            views.Add(view);
            buffer.CopyTo(binary);
        }

        var pictures = new JsonArray();
        foreach (var image in images)
        {
            var type = image.Name.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg";
            if (imageUri != null)
            {
                pictures.Add(new JsonObject { ["name"] = image.Name, ["uri"] = imageUri(image), ["mimeType"] = type });
                continue;
            }

            pictures.Add(new JsonObject { ["name"] = image.Name, ["bufferView"] = views.Count, ["mimeType"] = type });
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = binary.Length, ["byteLength"] = image.Content.Length });
            binary.Write(image.Content);
            binary.Write(new byte[(4 - image.Content.Length % 4) % 4]); // Whatever follows starts at a multiple of four.
        }

        var json = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "Fluint" },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(WriteScene(scene))
        };

        // The format does not allow empty lists.
        AddIfAny("extensionsUsed", new JsonArray(new (string Name, bool IsUsed)[]
        {
            (LightExtension, shining.Count > 0), (GlowExtension, scene.Materials.Any(name => scene.Surfaces.TryGetValue(name, out var surface) && surface.Glow > 1))
        }.Where(extension => extension.IsUsed).Select(extension => (JsonNode)extension.Name).ToArray()));
        if (shining.Count > 0)
        {
            json["extensions"] = new JsonObject { [LightExtension] = new JsonObject { ["lights"] = shining } };
        }

        AddIfAny("nodes", nodes);
        AddIfAny("materials", new JsonArray(scene.Materials.Select(name => WriteMaterial(name, scene.Colors.GetValueOrDefault(name), scene.Surfaces.TryGetValue(name, out var surface) ? surface : new MaterialSurface(null),
            scene.Parts.GetValueOrDefault(name), PlaceOf(scene.Images.GetValueOrDefault(name)), PlaceOf(scene.Normals.GetValueOrDefault(name)), PlaceOf(scene.Reflections.GetValueOrDefault(name)))).ToArray<JsonNode?>()));
        AddIfAny("meshes", meshes);
        AddIfAny("accessors", accessors);
        AddIfAny("bufferViews", views);
        AddIfAny("images", pictures);
        AddIfAny("textures", new JsonArray(images.Select((_, index) => new JsonObject { ["sampler"] = 0, ["source"] = index }).ToArray<JsonNode?>()));
        AddIfAny("samplers", images.Count == 0 ? [] : new JsonArray(new JsonObject
        {
            ["magFilter"] = Linear, ["minFilter"] = LinearMipmapLinear, ["wrapS"] = Repeat, ["wrapT"] = Repeat
        }));
        if (binary.Length > 0)
        {
            var file = new JsonObject { ["byteLength"] = binary.Length };
            if (binaryUri != null)
            {
                file["uri"] = binaryUri;
            }

            json["buffers"] = new JsonArray(file);
        }

        return (json, binary.ToArray());

        int? PlaceOf(ExportImage? image)
        {
            return image == null ? null : images.IndexOf(image);
        }

        void AddIfAny(string name, JsonArray items)
        {
            if (items.Count > 0)
            {
                json[name] = items;
            }
        }

        JsonArray WritePrimitives(ExportMesh mesh)
        {
            var primitives = new JsonArray();
            foreach (var group in mesh.Polygons.GroupBy(polygon => polygon.Material)
                         .OrderBy(group => group.Key, StringComparer.Ordinal))
            {
                var (firstPosition, firstNormal) = (positions.Length, normals.Length);
                var (firstUv, firstIndex) = (uvs.Length, indices.Length);
                var count = 0;
                var min = new Vector3(float.PositiveInfinity);
                var max = new Vector3(float.NegativeInfinity);
                foreach (var polygon in group)
                {
                    foreach (var triangle in polygon.Triangles)
                    {
                        indices.Add((uint)(count + triangle));
                    }

                    // Faces do not share vertices, because each has its own normal: that is what makes edges sharp.
                    // Something round has one for each corner, and there it goes on smoothly.
                    foreach (var corner in polygon.Corners)
                    {
                        var normal = Vector3.Normalize(corner.Normal ?? polygon.Normal);
                        positions.Add(corner.Position.X, corner.Position.Y, corner.Position.Z);
                        normals.Add(normal.X, normal.Y, normal.Z);
                        uvs.Add(corner.Uv.X, -corner.Uv.Y); // glTF counts v from the top of the image down.
                        min = Vector3.Min(min, corner.Position);
                        max = Vector3.Max(max, corner.Position);
                        count++;
                    }
                }

                var position = AddAccessor(0, firstPosition, Float, count, "VEC3");
                accessors[position]!["min"] = new JsonArray(min.X, min.Y, min.Z);
                accessors[position]!["max"] = new JsonArray(max.X, max.Y, max.Z);
                primitives.Add(new JsonObject
                {
                    ["attributes"] = new JsonObject
                    {
                        ["POSITION"] = position,
                        ["NORMAL"] = AddAccessor(1, firstNormal, Float, count, "VEC3"),
                        ["TEXCOORD_0"] = AddAccessor(2, firstUv, Float, count, "VEC2")
                    },
                    ["indices"] = AddAccessor(3, firstIndex, UnsignedInt, (int)(indices.Length - firstIndex) / 4, "SCALAR"),
                    ["material"] = materialIndex[group.Key]
                });
            }

            return primitives;
        }

        int AddAccessor(int view, long offset, int type, int count, string shape)
        {
            accessors.Add(new JsonObject
            {
                ["bufferView"] = view, ["byteOffset"] = offset, ["componentType"] = type, ["count"] = count, ["type"] = shape
            });
            return accessors.Count - 1;
        }
    }

    private static JsonObject WriteScene(ExportScene scene)
    {
        var roots = Enumerable.Range(0, scene.Nodes.Count).Where(i => scene.Nodes[i].Parent < 0).ToArray();
        return roots.Length == 0 ? [] : new JsonObject { ["nodes"] = new JsonArray(roots.Select(i => (JsonNode)i).ToArray()) };
    }

    // A light of glTF looks to -Z as ours do. It counts in lux and candela: a white wall that gets pi lux is as bright as the screen can.
    private static JsonObject? WriteLight(ExportNode node, ILevelLights? lights)
    {
        if (lights == null || node.EntityClass is not (LevelLighting.SunClass or LevelLighting.LampClass))
        {
            return null;
        }

        var isSun = node.EntityClass == LevelLighting.SunClass;
        var color = isSun ? lights.SunOf(node.Properties, node.Pose).Color : lights.LampOf(node.Properties, node.Pose).Color;
        var strength = Math.Max(color.X, Math.Max(color.Y, color.Z));
        var part = strength > 0 ? color / strength : color;
        return new JsonObject
        {
            ["name"] = node.Name, ["type"] = isSun ? "directional" : "point", ["color"] = new JsonArray(part.X, part.Y, part.Z), ["intensity"] = strength * MathF.PI
        };
    }

    private static JsonNode WriteMaterial(string name, MaterialColor color, MaterialSurface surface, PropertyMap? parts, int? texture, int? bumps, int? reflections)
    {
        var (r, g, b) = color.ToLinear();
        var looks = new JsonObject
        {
            ["baseColorFactor"] = new JsonArray(r, g, b, 1 - surface.Transparency), ["metallicFactor"] = surface.Metalness, ["roughnessFactor"] = surface.Roughness
        };
        var material = new JsonObject { ["name"] = name.Length > 0 ? name : "default", ["pbrMetallicRoughness"] = looks };
        if (texture is { } index)
        {
            looks["baseColorTexture"] = new JsonObject { ["index"] = index };
        }

        if (reflections is { } both)
        {
            looks["metallicRoughnessTexture"] = new JsonObject { ["index"] = both };
            (looks["metallicFactor"], looks["roughnessFactor"]) = (1, 1);
        }

        if (bumps is { } normal)
        {
            material["normalTexture"] = new JsonObject { ["index"] = normal };
        }

        if (surface.Transparency > 0)
        {
            material["alphaMode"] = "BLEND";
        }

        if (surface.Glow > 0)
        {
            // The format itself allows no more than 1.
            var factor = Math.Min(surface.Glow, 1);
            material["emissiveFactor"] = new JsonArray(r * factor, g * factor, b * factor);
            if (texture is { } image)
            {
                material["emissiveTexture"] = new JsonObject { ["index"] = image };
            }

            if (surface.Glow > 1)
            {
                material["extensions"] = new JsonObject { [GlowExtension] = new JsonObject { ["emissiveStrength"] = surface.Glow } };
            }
        }

        if (parts != null)
        {
            // Whoever reads the file can look for "fire" without knowing Fluint, as with the properties of an entity.
            material["extras"] = new JsonObject(parts.Select(part =>
                new KeyValuePair<string, JsonNode?>(part.Key == MaterialSurface.Name ? "fluint_surface" : part.Key, JsonNode.Parse(part.Value))));
        }

        return material;
    }

    // "extras" is the place glTF has for data of the application. Unity, Godot and Blender hand it to scripts. Flat,
    // because Blender shows each entry as a custom property. Our own entries start with fluint_ to stay out of the way.
    private static JsonObject WriteExtras(ExportNode node)
    {
        var extras = new JsonObject { ["fluint_id"] = node.Id.ToString(), ["fluint_kind"] = node.Kind.ToString().ToLowerInvariant() };
        if (node.Id.IsNone)
        {
            extras.Remove("fluint_id"); // A piece of a living object is no object of the level.
        }

        if (node.EntityClass != null)
        {
            extras["fluint_class"] = node.EntityClass;
        }

        if (node.Prefab != null)
        {
            extras["fluint_prefab"] = node.Prefab;
        }

        if (node.Layer != null)
        {
            extras["fluint_layer"] = node.Layer;
        }

        foreach (var (name, value) in node.Properties)
        {
            extras[name] = JsonNode.Parse(value);
        }

        return extras;
    }

    /// <summary>Collects numbers as little-endian bytes.</summary>
    private sealed class NumberBuffer
    {
        private readonly MemoryStream _bytes = new();

        public long Length => _bytes.Length;

        public void Add(params ReadOnlySpan<float> numbers)
        {
            Span<byte> bytes = stackalloc byte[4];
            foreach (var number in numbers)
            {
                BinaryPrimitives.WriteSingleLittleEndian(bytes, number);
                _bytes.Write(bytes);
            }
        }

        public void Add(uint number)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, number);
            _bytes.Write(bytes);
        }

        public void CopyTo(Stream target)
        {
            _bytes.WriteTo(target);
        }
    }
}
