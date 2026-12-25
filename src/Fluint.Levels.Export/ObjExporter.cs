//
// ObjExporter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;

namespace Fluint.Levels.Export;

/// <summary>
///     Wavefront OBJ with an MTL file: old, simple text that almost every 3D program reads. It has no hierarchy, no
///     positions of objects and no properties, so everything is written in world space and entities are left out.
/// </summary>
public sealed class ObjExporter : ILevelExporter
{
    public LevelExportFormat Format => new("obj",
        "Wavefront OBJ plus an MTL file, for simple tools. Geometry, names and materials only: no hierarchy, no entities.");

    public LevelExportResult Export(ExportScene scene, LevelExportOptions options)
    {
        var materialNames = MaterialNames(scene.Materials);
        var text = new StringBuilder();
        text.Append("# Fluint level. Metres, Y up, right-handed.\n");
        text.Append("mtllib ").Append(Word(options.Name)).Append(".mtl\n");

        // OBJ counts from 1 and through the whole file, not per object.
        var (positionCount, uvCount, normalCount) = (0, 0, 0);
        var cut = 0;
        foreach (var node in scene.Nodes)
        {
            if (node.Mesh is not { } mesh)
            {
                continue;
            }

            text.Append("o ").Append(Word(node.Name)).Append('\n');
            if (Groups(scene, node) is { Length: > 0 } groups)
            {
                text.Append("g ").Append(groups).Append('\n');
            }

            // Faces share their corners here, so that the solid is still closed when it is imported.
            var positions = new Dictionary<(float, float, float), int>();
            string? material = null;
            foreach (var polygon in mesh.Polygons)
            {
                var corners = new string[polygon.Corners.Length];
                var isRound = polygon.Corners[0].Normal != null;
                if (!isRound)
                {
                    normalCount++;
                    Line(text, "vn", node.Pose.DirectionToWorld(polygon.Normal));
                }

                for (var i = 0; i < corners.Length; i++)
                {
                    var corner = polygon.Corners[i];
                    var key = (corner.Position.X, corner.Position.Y, corner.Position.Z);
                    if (!positions.TryGetValue(key, out var position))
                    {
                        positions.Add(key, position = ++positionCount);
                        Line(text, "v", node.Pose.ToWorld(corner.Position));
                    }

                    if (isRound)
                    {
                        normalCount++;
                        Line(text, "vn", node.Pose.DirectionToWorld(corner.Normal ?? polygon.Normal));
                    }

                    text.Append(CultureInfo.InvariantCulture, $"vt {corner.Uv.X} {corner.Uv.Y}\n");
                    corners[i] = string.Create(CultureInfo.InvariantCulture, $"{position}/{++uvCount}/{normalCount}");
                }

                if (polygon.Material != material)
                {
                    material = polygon.Material;
                    text.Append("usemtl ").Append(materialNames[material]).Append('\n');
                }

                // A face stays the one face that the person made, also when it is bent or concave.
                if (!polygon.HasHoles && !options.Triangulate)
                {
                    text.Append("f ").AppendJoin(' ', corners).Append('\n');
                    continue;
                }

                cut++;

                for (var i = 0; i < polygon.Triangles.Length; i += 3)
                {
                    text.Append("f ").AppendJoin(' ', polygon.Triangles.Skip(i).Take(3).Select(corner => corners[corner])).Append('\n');
                }
            }
        }

        var library = new StringBuilder(scene.Images.Count > 0 ? "# Fluint materials.\n" : "# Fluint materials. The colours stand in for textures.\n");
        foreach (var name in scene.Materials)
        {
            var color = scene.Colors.GetValueOrDefault(name);
            library.Append(CultureInfo.InvariantCulture, $"newmtl {materialNames[name]}\nKd {color.R / 255.0:0.####} {color.G / 255.0:0.####} {color.B / 255.0:0.####}\nillum 1\n");
            if (scene.Images.TryGetValue(name, out var image))
            {
                library.Append("map_Kd ").Append(FileFor(image)).Append('\n');
            }

            if (scene.Normals.TryGetValue(name, out var bumps))
            {
                library.Append("norm ").Append(FileFor(bumps)).Append('\n');
            }

            if (scene.Surfaces.TryGetValue(name, out var surface))
            {
                WriteSurface(library, surface, color);
            }
        }

        var entities = scene.Nodes.Count(node => node.Kind == LevelObjectKind.Entity);
        var warnings = new List<string>();
        if (entities > 0)
        {
            warnings.Add($"OBJ cannot hold entities; {entities} were left out. Use glb to keep them.");
        }

        if (cut > 0 && !options.Triangulate)
        {
            warnings.Add($"OBJ cannot hold a face with a hole in it, such as a wall around a doorway; {cut} {(cut == 1 ? "face was" : "faces were")} cut into triangles.");
        }

        if (scene.Reflections.Count > 0)
        {
            warnings.Add($"OBJ cannot hold how rough and metallic a material is at each place, so these are the same everywhere: {string.Join(", ", scene.Reflections.Keys.Order(StringComparer.Ordinal))}. Use glb to keep it.");
        }

        return new LevelExportResult(
            [
                new LevelExportFile(options.Name + ".obj", Encoding.UTF8.GetBytes(text.ToString())),
                new LevelExportFile(options.Name + ".mtl", Encoding.UTF8.GetBytes(library.ToString())),
                .. scene.Images.Values.Concat(scene.Normals.Values).Distinct().Select(image => new LevelExportFile(FileFor(image), image.Content))
            ],
            warnings);

        string FileFor(ExportImage image)
        {
            return $"{Word(options.Name)}.{image.Name}";
        }
    }

    // Only what is not the default. The names are those that Blender and others have added to the format.
    private static void WriteSurface(StringBuilder library, MaterialSurface surface, MaterialColor color)
    {
        if (surface.Roughness < 1 || surface.Metalness > 0)
        {
            library.Append(CultureInfo.InvariantCulture, $"Pr {surface.Roughness:0.####}\nPm {surface.Metalness:0.####}\n");
        }

        if (surface.Transparency > 0)
        {
            library.Append(CultureInfo.InvariantCulture, $"d {1 - surface.Transparency:0.####}\n");
        }

        if (surface.Glow > 0)
        {
            library.Append(CultureInfo.InvariantCulture, $"Ke {color.R / 255.0 * surface.Glow:0.####} {color.G / 255.0 * surface.Glow:0.####} {color.B / 255.0 * surface.Glow:0.####}\n");
        }
    }

    private static void Line(StringBuilder text, string kind, Double3 value)
    {
        var v = value.ToVector3();
        text.Append(CultureInfo.InvariantCulture, $"{kind} {v.X} {v.Y} {v.Z}\n");
    }

    private static string Groups(ExportScene scene, ExportNode node)
    {
        var names = new List<string>();
        for (var parent = node.Parent; parent >= 0; parent = scene.Nodes[parent].Parent)
        {
            names.Insert(0, Word(scene.Nodes[parent].Name));
        }

        return string.Join(' ', names);
    }

    private static Dictionary<string, string> MaterialNames(IReadOnlyList<string> materials)
    {
        var names = new Dictionary<string, string>();
        foreach (var material in materials)
        {
            var name = material.Length > 0 ? Word(material) : "default";
            while (names.ContainsValue(name))
            {
                name += "_"; // "red brick" and "red_brick" must not become the same material.
            }

            names.Add(material, name);
        }

        return names;
    }

    // Names end at a space in this format.
    private static string Word(string name)
    {
        return string.Concat(name.Select(letter => char.IsWhiteSpace(letter) ? '_' : letter));
    }
}
