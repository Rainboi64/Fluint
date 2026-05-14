using System.Linq;
using Fluint.Graphics.Base.Geometry;
using Fluint.Layer.Graphics.API;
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

    [Fact]
    public void GetFaceLoop_Triangle_YieldsThreeHalfEdges()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(Vector3.Zero);
        var v1 = mesh.AddVertex(Vector3.UnitX);
        var v2 = mesh.AddVertex(Vector3.UnitY);
        var face = mesh.AddFace(v0, v1, v2);

        var loop = mesh.GetFaceLoop(face).ToList();
        Assert.Equal(3, loop.Count);
    }

    [Fact]
    public void GetFaceVertices_Quad_YieldsFourVerticesInOrder()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(1, 1, 0));
        var v3 = mesh.AddVertex(new Vector3(0, 1, 0));
        var face = mesh.AddFace(v0, v1, v2, v3);

        var verts = mesh.GetFaceVertices(face).ToList();
        Assert.Equal(new[] { v0, v1, v2, v3 }, verts);
    }

    [Fact]
    public void GetAdjacentFaces_TwoTriangles_FindsNeighbour()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(0, 1, 0));
        var v3 = mesh.AddVertex(new Vector3(1, 1, 0));
        var f0 = mesh.AddFace(v0, v1, v2);
        var f1 = mesh.AddFace(v1, v3, v2);

        var neighbours = mesh.GetAdjacentFaces(f0).ToList();
        Assert.Contains(f1, neighbours);
    }

    [Fact]
    public void GetVertexStar_IsolatedVertex_YieldsNothing()
    {
        var mesh = new HalfEdgeMesh();
        var v = mesh.AddVertex(Vector3.Zero);
        Assert.Empty(mesh.GetVertexStar(v));
    }

    [Fact]
    public void GetVertexStar_SharedVertex_YieldsBothOutgoingHalfEdges()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(0, 1, 0));
        var v3 = mesh.AddVertex(new Vector3(-1, 0, 0));
        mesh.AddFace(v0, v1, v2);
        mesh.AddFace(v0, v2, v3);

        var star = mesh.GetVertexStar(v0).ToList();
        Assert.True(star.Count >= 2);
        Assert.All(star, he => Assert.Equal(v0, he.Origin));
    }

    [Fact]
    public void RemoveFace_SingleTriangle_FaceIsGone()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(Vector3.Zero);
        var v1 = mesh.AddVertex(Vector3.UnitX);
        var v2 = mesh.AddVertex(Vector3.UnitY);
        var face = mesh.AddFace(v0, v1, v2);

        mesh.RemoveFace(face);

        Assert.Empty(mesh.Faces);
    }

    [Fact]
    public void RemoveFace_HalfEdgesBecomesBoundary()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(Vector3.Zero);
        var v1 = mesh.AddVertex(Vector3.UnitX);
        var v2 = mesh.AddVertex(Vector3.UnitY);
        var face = mesh.AddFace(v0, v1, v2);
        var he = face.HalfEdge;

        mesh.RemoveFace(face);

        Assert.Null(he.Face);
        Assert.Null(he.Next.Face);
        Assert.Null(he.Next.Next.Face);
    }

    [Fact]
    public void RemoveVertex_RemovesVertexAndAdjacentFaces()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(Vector3.Zero);
        var v1 = mesh.AddVertex(Vector3.UnitX);
        var v2 = mesh.AddVertex(Vector3.UnitY);
        mesh.AddFace(v0, v1, v2);

        mesh.RemoveVertex(v0);

        Assert.DoesNotContain(v0, mesh.Vertices);
        Assert.Empty(mesh.Faces);
    }

    [Fact]
    public void ToVertexArray_Triangle_ProducesThreeVertices()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(0, 1, 0));
        mesh.AddFace(v0, v1, v2);

        Assert.Equal(3, mesh.ToVertexArray().Length);
    }

    [Fact]
    public void ToVertexArray_Quad_ProducesSixVertices()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(1, 1, 0));
        var v3 = mesh.AddVertex(new Vector3(0, 1, 0));
        mesh.AddFace(v0, v1, v2, v3);

        Assert.Equal(6, mesh.ToVertexArray().Length);
    }

    [Fact]
    public void ToVertexArray_FlatQuad_NormalsPointUp()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(1, 0, 1));
        var v3 = mesh.AddVertex(new Vector3(0, 0, 1));
        mesh.AddFace(v0, v1, v2, v3);

        var arr = mesh.ToVertexArray();
        foreach (var vert in arr)
            Assert.True(System.Math.Abs(vert.Normal.Y) > 0.9f);
    }

    [Fact]
    public void Version_StartsAtZero()
    {
        var mesh = new HalfEdgeMesh();
        Assert.Equal(0, mesh.Version);
    }

    [Fact]
    public void VersionIncrements_OnAddVertex()
    {
        var mesh = new HalfEdgeMesh();
        var before = mesh.Version;
        mesh.AddVertex(Vector3.Zero);
        Assert.Equal(before + 1, mesh.Version);
    }

    [Fact]
    public void VersionIncrements_OnAddFace()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(Vector3.Zero);
        var v1 = mesh.AddVertex(Vector3.UnitX);
        var v2 = mesh.AddVertex(Vector3.UnitY);
        var before = mesh.Version;
        mesh.AddFace(v0, v1, v2);
        Assert.Equal(before + 1, mesh.Version);
    }

    [Fact]
    public void VersionIncrements_OnRemoveVertex()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(Vector3.Zero);
        var v1 = mesh.AddVertex(Vector3.UnitX);
        var v2 = mesh.AddVertex(Vector3.UnitY);
        mesh.AddFace(v0, v1, v2);
        var before = mesh.Version;
        mesh.RemoveVertex(v0);
        Assert.True(mesh.Version > before);
    }

    [Fact]
    public void ShadingMode_DefaultIsFlat()
    {
        var mesh = new HalfEdgeMesh();
        Assert.Equal(ShadingMode.Flat, mesh.ShadingMode);
    }

    [Fact]
    public void BaseColor_DefaultIsGray()
    {
        var mesh = new HalfEdgeMesh();
        Assert.Equal(new Vector4(0.7f, 0.7f, 0.7f, 1.0f), mesh.BaseColor);
    }
}
