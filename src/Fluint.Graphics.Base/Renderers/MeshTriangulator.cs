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

    private static Vector3 MeshCentroid(IGeometryMesh mesh)
    {
        var verts = mesh.Vertices;
        if (verts.Count == 0) return Vector3.Zero;
        var sum = Vector3.Zero;
        foreach (var v in verts) sum += v.Position;
        return sum / verts.Count;
    }

    private static Vector3 OutwardNormal(Vector3 normal, Vector3 faceCentroid, Vector3 meshCentroid)
    {
        return Vector3.Dot(normal, faceCentroid - meshCentroid) >= 0 ? normal : -normal;
    }

    private static (PositionNormalVertex[], uint[]) TriangulateFlat(IGeometryMesh mesh)
    {
        var verts = new List<PositionNormalVertex>();
        var meshCentroid = MeshCentroid(mesh);

        foreach (var face in mesh.Faces)
        {
            var faceVerts = mesh.GetFaceVertices(face).ToArray();
            if (faceVerts.Length < 3) continue;

            var raw = Vector3.Normalize(Vector3.Cross(
                faceVerts[1].Position - faceVerts[0].Position,
                faceVerts[2].Position - faceVerts[0].Position));

            var faceCentroid = Vector3.Zero;
            foreach (var fv in faceVerts) faceCentroid += fv.Position;
            faceCentroid /= faceVerts.Length;

            var normal   = OutwardNormal(raw, faceCentroid, meshCentroid);
            var needFlip = Vector3.Dot(normal, raw) < 0;

            for (var i = 1; i < faceVerts.Length - 1; i++)
            {
                var v0 = faceVerts[0].Position;
                var va = faceVerts[needFlip ? i + 1 : i].Position;
                var vb = faceVerts[needFlip ? i : i + 1].Position;
                verts.Add(new PositionNormalVertex(v0, normal));
                verts.Add(new PositionNormalVertex(va, normal));
                verts.Add(new PositionNormalVertex(vb, normal));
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

        var meshCentroid = MeshCentroid(mesh);
        var normals = new Vector3[vertexList.Count];

        foreach (var face in mesh.Faces)
        {
            var faceVerts = mesh.GetFaceVertices(face).ToArray();
            if (faceVerts.Length < 3) continue;

            var n = Vector3.Normalize(Vector3.Cross(
                faceVerts[1].Position - faceVerts[0].Position,
                faceVerts[2].Position - faceVerts[0].Position));

            var faceCentroid = Vector3.Zero;
            foreach (var fv in faceVerts) faceCentroid += fv.Position;
            faceCentroid /= faceVerts.Length;

            if (Vector3.Dot(n, faceCentroid - meshCentroid) < 0) n = -n;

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

            var raw = Vector3.Normalize(Vector3.Cross(
                faceVerts[1].Position - faceVerts[0].Position,
                faceVerts[2].Position - faceVerts[0].Position));

            var faceCentroid = Vector3.Zero;
            foreach (var fv in faceVerts) faceCentroid += fv.Position;
            faceCentroid /= faceVerts.Length;

            var needFlip = Vector3.Dot(raw, faceCentroid - meshCentroid) < 0;

            for (var i = 1; i < faceVerts.Length - 1; i++)
            {
                indices.Add((uint)indexMap[faceVerts[0]]);
                if (needFlip)
                {
                    indices.Add((uint)indexMap[faceVerts[i + 1]]);
                    indices.Add((uint)indexMap[faceVerts[i]]);
                }
                else
                {
                    indices.Add((uint)indexMap[faceVerts[i]]);
                    indices.Add((uint)indexMap[faceVerts[i + 1]]);
                }
            }
        }

        return (verts, indices.ToArray());
    }
}
