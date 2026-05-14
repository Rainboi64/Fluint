using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Renderers;

public static class MeshTriangulator
{
    public static (PositionNormalVertex[] vertices, uint[] indices) Triangulate(
        IGeometryMesh mesh, ShadingMode mode)
    {
        return mode == ShadingMode.Flat
            ? TriangulateFlat(mesh)
            : TriangulateSmooth(mesh);
    }

    private static (PositionNormalVertex[], uint[]) TriangulateFlat(IGeometryMesh mesh)
    {
        var verts = new List<PositionNormalVertex>();

        foreach (var face in mesh.Faces)
        {
            var faceVerts = mesh.GetFaceVertices(face).ToArray();
            if (faceVerts.Length < 3) continue;

            var normal = Vector3.Normalize(Vector3.Cross(
                faceVerts[1].Position - faceVerts[0].Position,
                faceVerts[2].Position - faceVerts[0].Position));

            for (var i = 1; i < faceVerts.Length - 1; i++)
            {
                verts.Add(new PositionNormalVertex(faceVerts[0].Position, normal));
                verts.Add(new PositionNormalVertex(faceVerts[i].Position, normal));
                verts.Add(new PositionNormalVertex(faceVerts[i + 1].Position, normal));
            }
        }

        var indices = new uint[verts.Count];
        for (var i = 0; i < indices.Length; i++) indices[i] = (uint)i;
        return (verts.ToArray(), indices);
    }

    private static (PositionNormalVertex[], uint[]) TriangulateSmooth(IGeometryMesh mesh)
    {
        var vertexList = mesh.Vertices;
        var indexMap = new Dictionary<IVertex, int>(vertexList.Count);
        for (var i = 0; i < vertexList.Count; i++)
            indexMap[vertexList[i]] = i;

        var normals = new Vector3[vertexList.Count];

        foreach (var face in mesh.Faces)
        {
            var faceVerts = mesh.GetFaceVertices(face).ToArray();
            if (faceVerts.Length < 3) continue;

            var n = Vector3.Normalize(Vector3.Cross(
                faceVerts[1].Position - faceVerts[0].Position,
                faceVerts[2].Position - faceVerts[0].Position));

            foreach (var v in faceVerts)
                normals[indexMap[v]] += n;
        }

        for (var i = 0; i < normals.Length; i++)
            normals[i] = Vector3.Normalize(normals[i]);

        var verts = new PositionNormalVertex[vertexList.Count];
        for (var i = 0; i < vertexList.Count; i++)
            verts[i] = new PositionNormalVertex(vertexList[i].Position, normals[i]);

        var indices = new List<uint>();
        foreach (var face in mesh.Faces)
        {
            var faceVerts = mesh.GetFaceVertices(face).ToArray();
            if (faceVerts.Length < 3) continue;
            for (var i = 1; i < faceVerts.Length - 1; i++)
            {
                indices.Add((uint)indexMap[faceVerts[0]]);
                indices.Add((uint)indexMap[faceVerts[i]]);
                indices.Add((uint)indexMap[faceVerts[i + 1]]);
            }
        }

        return (verts, indices.ToArray());
    }
}
