//
// TriangulateFaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>Cuts faces into triangles. The shape stays as it is.</summary>
public sealed record TriangulateFacesRequest
{
    [Description("Name or id of the solid.")]
    public required string Object
    {
        get;
        init;
    }

    [Description("Face ids, directions (\"up\", \"north\" ...) or \"all\".")]
    public FaceSelector Faces
    {
        get;
        init;
    } = FaceSelector.All;
}

/// <param name="triangulator">The one that drawing and exporting use, so a bent face keeps the crease it is shown with.</param>
public sealed class TriangulateFaces(ISolidTriangulator triangulator) : LevelOperation<TriangulateFacesRequest>
{
    public override string Name => "triangulate_faces";

    public override string Description =>
        "Cuts faces with any number of corners into triangles, the same ones they are drawn with, so the shape stays. The first triangle keeps the face's id; all keep its material and texture settings. Bent faces are fine without it.";

    protected override void Execute(TriangulateFacesRequest request, IEditContext context)
    {
        var entity = context.Find(request.Object);
        var solid = context.SolidOf(entity);
        var name = context.Document.NameOf(entity);
        var faces = context.FindFaces(entity, request.Faces).Where(id => solid.Face(id).Vertices.Length > 3).ToList();
        if (faces.Count == 0)
        {
            context.Warn($"These faces of {name} are triangles already.");
            return;
        }

        var (result, whole) = SolidEdits.Triangulate(solid, faces, triangulator);
        if (whole.Count > 0)
        {
            context.Warn($"The faces {string.Join(", ", whole)} of {name} were left whole: they have no area or an outline that crosses itself.");
        }

        if (whole.Count == faces.Count)
        {
            return;
        }

        // A new edge can run between two corners that other faces have joined already.
        if (result.Topology.CrowdedEdges.Length > solid.Topology.CrowdedEdges.Length)
        {
            throw new LevelEditException("cannot_triangulate",
                $"More than two faces of {name} would meet in the edge {result.Topology.CrowdedEdges.Except(solid.Topology.CrowdedEdges).First()}.",
                "Leave out the faces that have both of these corners.");
        }

        context.Set(entity, new SolidShape(result));
    }
}
