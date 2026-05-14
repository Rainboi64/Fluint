using System.Linq;
using Fluint.Graphics.Base.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class HalfEdgeMeshBuilderTests
{
    [Fact]
    public void Build_SingleFace_ProducesCorrectVertexAndFaceCount()
    {
        var mesh = new HalfEdgeMeshBuilder()
            .Vertex(new Vector3(0, 0, 0))
            .Vertex(new Vector3(1, 0, 0))
            .Vertex(new Vector3(0, 1, 0))
            .Face(0, 1, 2)
            .Build();

        Assert.Equal(3, mesh.Vertices.Count);
        Assert.Single(mesh.Faces);
    }

    [Fact]
    public void Build_TwoFacesSharedEdge_ProducesFiveEdges()
    {
        var mesh = new HalfEdgeMeshBuilder()
            .Vertex(new Vector3(0, 0, 0))
            .Vertex(new Vector3(1, 0, 0))
            .Vertex(new Vector3(0, 1, 0))
            .Vertex(new Vector3(1, 1, 0))
            .Face(0, 1, 2)
            .Face(1, 3, 2)
            .Build();

        Assert.Equal(2, mesh.Faces.Count);
        Assert.Equal(5, mesh.Edges.Count);
    }

    [Fact]
    public void Build_IsReusable()
    {
        var builder = new HalfEdgeMeshBuilder();
        var m1 = builder.Vertex(Vector3.Zero).Vertex(Vector3.UnitX).Vertex(Vector3.UnitY).Face(0, 1, 2).Build();
        var m2 = builder.Vertex(Vector3.Zero).Vertex(Vector3.UnitX).Vertex(Vector3.UnitY).Face(0, 1, 2).Build();

        Assert.NotSame(m1, m2);
        Assert.Single(m1.Faces);
        Assert.Single(m2.Faces);
    }
}
