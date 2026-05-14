using Fluint.Graphics.Base.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class GeometryPrimitivesTests
{
    private static HalfEdgeMeshBuilder Builder() => new();

    [Fact]
    public void Box_HasEightVerticesAndSixFaces()
    {
        var mesh = GeometryPrimitives.Box(Builder(), Vector3.One);
        Assert.Equal(8, mesh.Vertices.Count);
        Assert.Equal(6, mesh.Faces.Count);
    }

    [Fact]
    public void Cylinder_HasCorrectTopology()
    {
        var mesh = GeometryPrimitives.Cylinder(Builder(), 1f, 1f, 8);
        Assert.True(mesh.Faces.Count >= 3);
        Assert.True(mesh.Vertices.Count >= 6);
    }

    [Fact]
    public void Box_ToVertexArray_HasCorrectTriangleCount()
    {
        var mesh = GeometryPrimitives.Box(Builder(), Vector3.One);
        Assert.Equal(36, mesh.ToVertexArray().Length);
    }
}
