using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Renderers;

/// <summary>
///     Turns the faces of a mesh into triangles for the GPU.
/// </summary>
/// <remarks>
///     Which side of a face is the outside comes from the order of its vertices (counter-clockwise seen from
///     outside), never from its position: on a torus, a doorway or a room, correct faces point towards the
///     middle of the mesh. The only correction is for a closed mesh that is inside out, which is turned as a whole.
/// </remarks>
public static class MeshTriangulator
{
    // How far the faces may be from cancelling out, relative to the surface area, for a mesh to count as closed.
    private const float ClosedTolerance = 1e-3f;

    public static (PositionNormalVertex[] vertices, uint[] indices) Triangulate(
        IGeometryMesh mesh, ShadingMode mode)
    {
        var faces = OrientedFaces(mesh);

        return mode == ShadingMode.Flat
            ? TriangulateFlat(faces)
            : TriangulateSmooth(mesh, faces);
    }

    private static List<IVertex[]> OrientedFaces(IGeometryMesh mesh)
    {
        var faces = mesh.Faces
            .Select(face => mesh.GetFaceVertices(face).ToArray())
            .Where(face => face.Length >= 3)
            .ToList();

        if (IsInsideOut(faces))
        {
            // Keep the first vertex first, so the triangle fan of each face is split the same way.
            foreach (var face in faces)
                Array.Reverse(face, 1, face.Length - 1);
        }

        return faces;
    }

    // The area vectors of a closed surface add up to zero, which works even when a file repeats vertices along
    // hard edges. For a closed surface the signed volume is negative when the faces point inwards.
    private static bool IsInsideOut(List<IVertex[]> faces)
    {
        if (faces.Count == 0) return false;

        var origin = faces[0][0].Position;
        var total = Vector3.Zero;
        var area = 0f;
        var volume = 0f;

        foreach (var face in faces)
        {
            var vector = AreaVector(face);
            total += vector;
            area += vector.Length();
            volume += Vector3.Dot(face[0].Position - origin, vector);
        }

        return total.Length() <= area * ClosedTolerance && volume < 0;
    }

    // Points along the face normal; its length is twice the area. Using every vertex keeps it valid when two of
    // them coincide, as at the poles of a sphere.
    private static Vector3 AreaVector(IVertex[] face)
    {
        var sum = Vector3.Zero;
        for (var i = 1; i < face.Length - 1; i++)
        {
            sum += Vector3.Cross(
                face[i].Position - face[0].Position,
                face[i + 1].Position - face[0].Position);
        }

        return sum;
    }

    private static (PositionNormalVertex[], uint[]) TriangulateFlat(List<IVertex[]> faces)
    {
        var verts = new List<PositionNormalVertex>();

        foreach (var face in faces)
        {
            var normal = Vector3.Normalize(AreaVector(face));

            for (var i = 1; i < face.Length - 1; i++)
            {
                verts.Add(new PositionNormalVertex(face[0].Position, normal));
                verts.Add(new PositionNormalVertex(face[i].Position, normal));
                verts.Add(new PositionNormalVertex(face[i + 1].Position, normal));
            }
        }

        var indices = new uint[verts.Count];
        for (var i = 0; i < indices.Length; i++) indices[i] = (uint)i;
        return (verts.ToArray(), indices);
    }

    private static (PositionNormalVertex[], uint[]) TriangulateSmooth(IGeometryMesh mesh, List<IVertex[]> faces)
    {
        var vertexList = mesh.Vertices;
        var indexMap = new Dictionary<IVertex, int>(vertexList.Count);
        for (var i = 0; i < vertexList.Count; i++)
            indexMap[vertexList[i]] = i;

        var normals = new Vector3[vertexList.Count];
        var indices = new List<uint>();

        foreach (var face in faces)
        {
            var normal = Vector3.Normalize(AreaVector(face));
            foreach (var v in face)
                normals[indexMap[v]] += normal;

            for (var i = 1; i < face.Length - 1; i++)
            {
                indices.Add((uint)indexMap[face[0]]);
                indices.Add((uint)indexMap[face[i]]);
                indices.Add((uint)indexMap[face[i + 1]]);
            }
        }

        var verts = new PositionNormalVertex[vertexList.Count];
        for (var i = 0; i < verts.Length; i++)
            verts[i] = new PositionNormalVertex(vertexList[i].Position, Vector3.Normalize(normals[i]));

        return (verts, indices.ToArray());
    }
}
