//
// Scene.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Miscellaneous;

namespace Fluint.SDK.Commands.Base;

// The scene, selection, camera and editor-state commands are how an agent "sees": it cannot look at the
// window, so the editor describes itself as data. They read today's GeometrySystem; when the scene moves to
// the ECS registry, only the bodies of these commands change, and the names and the shape of the data stay.
[Command("scene", "Describes every mesh in the scene: how many vertices, edges and faces it has, the box that " +
                  "encloses it, its colour and whether it is selected. Start here to find out what exists.",
    Access = CommandAccess.Read)]
public class Scene : Command<NoArguments>
{
    private readonly IGeometrySystem _system;

    /// <param name="system">
    ///     Optional, so that a host without the editor's geometry module still gets its other commands: every
    ///     command is built in one go, and one constructor that fails would take all of them down.
    /// </param>
    public Scene(IGeometrySystem system = null)
    {
        _system = system;
    }

    public override CommandResult Run(NoArguments arguments)
    {
        if (_system is null)
        {
            return SceneIds.NoScene;
        }

        var system = _system;
        var meshes = system.Meshes.Select(Describe).ToList();

        var table = new ConsoleTable("Id", "Vertices", "Edges", "Faces", "Selected", "Colour");
        foreach (var mesh in meshes)
        {
            table.AddRow(mesh.id, mesh.vertices, mesh.edges, mesh.faces, mesh.selected ? "yes" : "no",
                string.Join(' ', mesh.color.Select(part => part.ToString("0.##", CultureInfo.InvariantCulture))));
        }

        var count = meshes.Count == 1 ? "1 mesh" : $"{meshes.Count} meshes";

        return CommandResult.Ok(
            new { mesh_count = meshes.Count, active_mesh = SceneIds.Of(system, system.ActiveMesh), meshes },
            meshes.Count == 0 ? "The scene is empty." : $"{table.ToMarkDownString()}{count}");
    }

    private static MeshInfo Describe(IGeometryMesh mesh, int index)
    {
        return new MeshInfo(
            index,
            mesh.Vertices.Count,
            mesh.Edges.Count,
            mesh.Faces.Count,
            Bounds.Of(mesh),
            [mesh.BaseColor.X, mesh.BaseColor.Y, mesh.BaseColor.Z, mesh.BaseColor.W],
            CommandNaming.ToSnakeCase(mesh.ShadingMode.ToString()),
            mesh.Selected);
    }

    // Lower-case names: these records are the JSON an agent receives.
    private sealed record MeshInfo(int id, int vertices, int edges, int faces, Bounds bounds, float[] color,
        string shading, bool selected);

    /// <summary>The smallest box, aligned with the axes, that contains every vertex. Null for an empty mesh.</summary>
    private sealed record Bounds(float[] min, float[] max)
    {
        public static Bounds Of(IGeometryMesh mesh)
        {
            if (mesh.Vertices.Count == 0)
            {
                return null;
            }

            var first = mesh.Vertices[0].Position;
            float[] min = [first.X, first.Y, first.Z];
            float[] max = [first.X, first.Y, first.Z];

            foreach (var vertex in mesh.Vertices)
            {
                float[] position = [vertex.Position.X, vertex.Position.Y, vertex.Position.Z];

                for (var axis = 0; axis < 3; axis++)
                {
                    min[axis] = System.Math.Min(min[axis], position[axis]);
                    max[axis] = System.Math.Max(max[axis], position[axis]);
                }
            }

            return new Bounds(min, max);
        }
    }
}

/// <summary>
///     Mesh ids, for the commands that describe the scene. A mesh has no identity of its own yet, so its id is
///     its position in the scene's list: 0 for the first mesh. It changes when an earlier mesh is removed.
///     Stable ids come with the ECS registry.
/// </summary>
internal static class SceneIds
{
    public static CommandResult NoScene =>
        CommandResult.Error("There is no scene: the editor module that holds the geometry is not loaded.");

    public static int? Of(IGeometrySystem system, IGeometryMesh mesh)
    {
        if (mesh is null)
        {
            return null;
        }

        var index = 0;

        foreach (var candidate in system.Meshes)
        {
            if (ReferenceEquals(candidate, mesh))
            {
                return index;
            }

            index++;
        }

        return null;
    }

    /// <summary>The positions of the items that satisfy <paramref name="selected" />, at most <paramref name="limit" />.</summary>
    public static List<int> Indices<T>(IReadOnlyList<T> items, System.Func<T, bool> selected, int limit)
    {
        var indices = new List<int>();

        for (var index = 0; index < items.Count && indices.Count < limit; index++)
        {
            if (selected(items[index]))
            {
                indices.Add(index);
            }
        }

        return indices;
    }
}
