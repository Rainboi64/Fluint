//
// Selection.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Editor.Geometry;

namespace Fluint.SDK.Commands.Base;

[Command("selection", "Reports what is selected: which meshes (by the ids the 'scene' command gives), and inside " +
                      "each mesh which vertices, edges and faces.",
    Access = CommandAccess.Read)]
public class Selection : Command<NoArguments>
{
    /// <summary>At most this many indices are listed per kind; the counts are always exact.</summary>
    private const int MaxListed = 256;

    private readonly IGeometrySystem _system;

    public Selection(IGeometrySystem system = null)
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

        var selectedMeshes = new List<int>();
        var elements = new List<object>();
        var id = 0;

        foreach (var mesh in system.Meshes)
        {
            if (mesh.Selected)
            {
                selectedMeshes.Add(id);
            }

            var vertices = mesh.Vertices.Count(vertex => vertex.Selected);
            var edges = mesh.Edges.Count(edge => edge.Selected);
            var faces = mesh.Faces.Count(face => face.Selected);

            if (vertices + edges + faces > 0)
            {
                elements.Add(new
                {
                    mesh = id,
                    vertex_count = vertices,
                    edge_count = edges,
                    face_count = faces,
                    // Positions in the mesh's own lists. Long selections are cut; the counts above are not.
                    vertices = SceneIds.Indices(mesh.Vertices, vertex => vertex.Selected, MaxListed),
                    edges = SceneIds.Indices(mesh.Edges, edge => edge.Selected, MaxListed),
                    faces = SceneIds.Indices(mesh.Faces, face => face.Selected, MaxListed)
                });
            }

            id++;
        }

        var text = selectedMeshes.Count == 0 && elements.Count == 0
            ? "Nothing is selected."
            : $"Selected meshes: {(selectedMeshes.Count == 0 ? "none" : string.Join(", ", selectedMeshes))}. " +
              $"Meshes with selected vertices, edges or faces: {elements.Count}.";

        return CommandResult.Ok(new
        {
            selection_mode = CommandNaming.ToSnakeCase(system.SelectionMode.ToString()),
            active_mesh = SceneIds.Of(system, system.ActiveMesh),
            meshes = selectedMeshes,
            elements
        }, text);
    }
}
