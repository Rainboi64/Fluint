using Fluint.Graphics.Base.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Implementation.Geometry.Tests.Support;

public static class Shapes
{
    /// <summary>
    ///     A 2×2 square facing +Z, centered on (<paramref name="x" />, 0, <paramref name="z" />). Every edge is a
    ///     border edge, so none of them has a twin.
    /// </summary>
    public static HalfEdgeMesh Quad(float z, float x = 0f)
    {
        var mesh = new HalfEdgeMesh();
        var a = mesh.AddVertex(new Vector3(x - 1f, -1f, z));
        var b = mesh.AddVertex(new Vector3(x + 1f, -1f, z));
        var c = mesh.AddVertex(new Vector3(x + 1f, 1f, z));
        var d = mesh.AddVertex(new Vector3(x - 1f, 1f, z));
        mesh.AddFace(a, b, c, d);
        return mesh;
    }
}
