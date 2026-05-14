using System.Linq;
using Fluint.Graphics.Base.Geometry;
using Fluint.Graphics.Base.Renderers;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class TriangulationTests
{
    private static HalfEdgeMesh BuildBox()
    {
        var mesh = new HalfEdgeMesh();
        var v000 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v100 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v110 = mesh.AddVertex(new Vector3(1, 1, 0));
        var v010 = mesh.AddVertex(new Vector3(0, 1, 0));
        var v001 = mesh.AddVertex(new Vector3(0, 0, 1));
        var v101 = mesh.AddVertex(new Vector3(1, 0, 1));
        var v111 = mesh.AddVertex(new Vector3(1, 1, 1));
        var v011 = mesh.AddVertex(new Vector3(0, 1, 1));
        mesh.AddFace(v000, v100, v110, v010);
        mesh.AddFace(v001, v011, v111, v101);
        mesh.AddFace(v000, v001, v101, v100);
        mesh.AddFace(v010, v110, v111, v011);
        mesh.AddFace(v000, v010, v011, v001);
        mesh.AddFace(v100, v101, v111, v110);
        return mesh;
    }

    [Fact]
    public void FlatTriangulation_QuadFace_EmitsTwoTriangles()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(1, 1, 0));
        var v3 = mesh.AddVertex(new Vector3(0, 1, 0));
        mesh.AddFace(v0, v1, v2, v3);

        var (verts, _) = MeshTriangulator.Triangulate(mesh, ShadingMode.Flat);

        Assert.Equal(6, verts.Length);
    }

    [Fact]
    public void FlatTriangulation_QuadFace_AllNormalsIdentical()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(1, 0, 1));
        var v3 = mesh.AddVertex(new Vector3(0, 0, 1));
        mesh.AddFace(v0, v1, v2, v3);

        var (verts, _) = MeshTriangulator.Triangulate(mesh, ShadingMode.Flat);

        var first = verts[0].Normal;
        Assert.All(verts, v => Assert.Equal(first, v.Normal));
    }

    [Fact]
    public void FlatTriangulation_BoxMesh_EmitsCorrectVertexCount()
    {
        var mesh = BuildBox();
        var (verts, _) = MeshTriangulator.Triangulate(mesh, ShadingMode.Flat);
        Assert.Equal(36, verts.Length);
    }

    [Fact]
    public void SmoothTriangulation_BoxMesh_SharedVertices()
    {
        var mesh = BuildBox();
        var (verts, indices) = MeshTriangulator.Triangulate(mesh, ShadingMode.Smooth);
        Assert.Equal(8, verts.Length);
        Assert.Equal(36, indices.Length);
    }

    [Fact]
    public void SmoothNormals_AreNormalized()
    {
        var mesh = BuildBox();
        var (verts, _) = MeshTriangulator.Triangulate(mesh, ShadingMode.Smooth);
        foreach (var v in verts)
            Assert.InRange(v.Normal.Length(), 0.99f, 1.01f);
    }
}
