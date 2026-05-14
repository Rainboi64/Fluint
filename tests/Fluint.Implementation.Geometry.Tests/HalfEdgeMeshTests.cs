using System.Linq;
using Fluint.Graphics.Base.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class HalfEdgeMeshTests
{
    [Fact]
    public void AddVertex_IncreasesVertexCount()
    {
        var mesh = new HalfEdgeMesh();
        mesh.AddVertex(Vector3.Zero);
        Assert.Single(mesh.Vertices);
    }

    [Fact]
    public void AddFace_Triangle_CreatesFaceAndEdgesAndHalfEdges()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(0, 1, 0));
        mesh.AddFace(v0, v1, v2);

        Assert.Single(mesh.Faces);
        Assert.Equal(3, mesh.Edges.Count);
    }

    [Fact]
    public void AddFace_SharedEdge_WiresTwins()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(0, 1, 0));
        var v3 = mesh.AddVertex(new Vector3(1, 1, 0));

        mesh.AddFace(v0, v1, v2);
        mesh.AddFace(v1, v3, v2);

        var he = mesh.Faces[0].HalfEdge;
        var loop = new[] { he, he.Next, he.Next.Next };
        var sharedHe = loop.FirstOrDefault(h => h.Origin == v1 && h.Next.Origin == v2);
        Assert.NotNull(sharedHe);
        Assert.NotNull(sharedHe.Twin);
        Assert.Equal(v2, sharedHe.Twin.Origin);
    }

    [Fact]
    public void AddFace_BoundaryEdge_HasNullTwin()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(Vector3.Zero);
        var v1 = mesh.AddVertex(Vector3.UnitX);
        var v2 = mesh.AddVertex(Vector3.UnitY);
        mesh.AddFace(v0, v1, v2);

        var he = mesh.Faces[0].HalfEdge;
        Assert.Null(he.Twin);
        Assert.Null(he.Next.Twin);
        Assert.Null(he.Next.Next.Twin);
    }

    [Fact]
    public void AddFace_NextPrevChainIsConsistent()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(Vector3.Zero);
        var v1 = mesh.AddVertex(Vector3.UnitX);
        var v2 = mesh.AddVertex(Vector3.UnitY);
        var face = mesh.AddFace(v0, v1, v2);

        var h0 = face.HalfEdge;
        Assert.Equal(h0, h0.Next.Next.Next);
        Assert.Equal(h0, h0.Prev.Prev.Prev);
        Assert.Equal(h0, h0.Next.Prev);
    }
}
