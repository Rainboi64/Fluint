using System;
using System.Linq;
using Fluint.Graphics.Base.Geometry;
using Fluint.Graphics.Base.Renderers;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Geometry;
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

    private const float RingRadius = 2f;
    private const float TubeRadius = 0.7f;

    // A torus is the simplest closed shape whose inner wall faces towards the middle of the mesh.
    private static HalfEdgeMesh BuildTorus(bool insideOut)
    {
        const int rings = 24;
        const int sides = 12;
        var mesh = new HalfEdgeMesh();
        var v = new IVertex[rings, sides];

        for (var i = 0; i < rings; i++)
        for (var j = 0; j < sides; j++)
        {
            var a = 2 * MathF.PI * i / rings;
            var b = 2 * MathF.PI * j / sides;
            var distance = RingRadius + TubeRadius * MathF.Cos(b);
            v[i, j] = mesh.AddVertex(new Vector3(
                distance * MathF.Cos(a), 5 + TubeRadius * MathF.Sin(b), distance * MathF.Sin(a)));
        }

        for (var i = 0; i < rings; i++)
        for (var j = 0; j < sides; j++)
        {
            var (i2, j2) = ((i + 1) % rings, (j + 1) % sides);
            if (insideOut)
                mesh.AddFace(v[i, j], v[i2, j], v[i2, j2], v[i, j2]);
            else
                mesh.AddFace(v[i, j], v[i, j2], v[i2, j2], v[i2, j]);
        }

        return mesh;
    }

    // The direction from the centre line of the tube to the point: "outside" for a torus.
    private static Vector3 AwayFromTube(Vector3 p)
    {
        var ring = Vector3.Normalize(new Vector3(p.X, 0, p.Z)) * RingRadius;
        return p - new Vector3(ring.X, 5, ring.Z);
    }

    private static void AssertFacesPoint(HalfEdgeMesh mesh, ShadingMode mode, Func<Vector3, Vector3> outside)
    {
        var (verts, indices) = MeshTriangulator.Triangulate(mesh, mode);
        Assert.NotEmpty(indices);

        for (var i = 0; i < indices.Length; i += 3)
        {
            var (a, b, c) = (verts[indices[i]], verts[indices[i + 1]], verts[indices[i + 2]]);
            var direction = outside((a.Position + b.Position + c.Position) / 3f);

            // The winding decides what back-face culling hides; the normals decide the lighting.
            var winding = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
            Assert.True(Vector3.Dot(winding, direction) > 0, $"triangle {i / 3} is wound inwards");
            Assert.True(Vector3.Dot(a.Normal, direction) > 0, $"triangle {i / 3} is lit from the inside");
        }
    }

    [Theory]
    [InlineData(ShadingMode.Flat, false)]
    [InlineData(ShadingMode.Flat, true)]
    [InlineData(ShadingMode.Smooth, false)]
    [InlineData(ShadingMode.Smooth, true)]
    public void Torus_EveryTriangleFacesOutwards(ShadingMode mode, bool insideOut)
    {
        AssertFacesPoint(BuildTorus(insideOut), mode, AwayFromTube);
    }

    [Theory]
    [InlineData(ShadingMode.Flat)]
    [InlineData(ShadingMode.Smooth)]
    public void InsideOutBox_IsTurnedOutwards(ShadingMode mode)
    {
        AssertFacesPoint(BuildBox(), mode, p => p - new Vector3(0.5f, 0.5f, 0.5f));
    }

    [Theory]
    [InlineData(ShadingMode.Flat)]
    [InlineData(ShadingMode.Smooth)]
    public void OpenMesh_KeepsTheWindingItWasGiven(ShadingMode mode)
    {
        // A floor and one wall meeting in a corner, both facing into the room.
        var mesh = new HalfEdgeMesh();
        var a = mesh.AddVertex(new Vector3(0, 0, 0));
        var b = mesh.AddVertex(new Vector3(0, 0, 1));
        var c = mesh.AddVertex(new Vector3(1, 0, 1));
        var d = mesh.AddVertex(new Vector3(1, 0, 0));
        var e = mesh.AddVertex(new Vector3(0, 1, 0));
        var f = mesh.AddVertex(new Vector3(0, 1, 1));
        mesh.AddFace(a, b, c, d);
        mesh.AddFace(a, e, f, b);

        AssertFacesPoint(mesh, mode, _ => new Vector3(1, 1, 0));
    }
}
