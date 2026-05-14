using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Geometry;

public class HalfEdgeMeshBuilder : IGeometryMeshBuilder
{
    private readonly List<Vector3> _positions = new();
    private readonly List<int[]> _faceIndices = new();

    public IGeometryMeshBuilder Vertex(Vector3 position)
    {
        _positions.Add(position);
        return this;
    }

    public IGeometryMeshBuilder Face(params int[] vertexIndices)
    {
        _faceIndices.Add(vertexIndices);
        return this;
    }

    public IGeometryMesh Build()
    {
        var mesh = new HalfEdgeMesh();
        var vertices = _positions.Select(p => mesh.AddVertex(p)).ToArray();
        foreach (var face in _faceIndices)
            mesh.AddFace(face.Select(i => vertices[i]).ToArray());
        _positions.Clear();
        _faceIndices.Clear();
        return mesh;
    }
}
