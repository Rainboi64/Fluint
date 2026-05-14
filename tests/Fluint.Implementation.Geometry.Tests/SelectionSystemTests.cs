using Fluint.Editor.Base;
using Fluint.Editor.Base.Geometry;
using Fluint.Graphics.Base.Geometry;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class EditorModeManagerTests
{
    [Fact]
    public void ToggleMode_StartsObject_SwitchesToEdit()
    {
        var mgr = new EditorModeManager();
        mgr.ToggleMode();
        Assert.Equal(EditorMode.Edit, mgr.Mode);
    }

    [Fact]
    public void ToggleMode_StartsEdit_SwitchesToObject()
    {
        var mgr = new EditorModeManager();
        mgr.ToggleMode(); // → Edit
        mgr.ToggleMode(); // → Object
        Assert.Equal(EditorMode.Object, mgr.Mode);
    }

    [Fact]
    public void ToggleMode_FiresModeChangedWithNewMode()
    {
        var mgr = new EditorModeManager();
        EditorMode? fired = null;
        mgr.ModeChanged += m => fired = m;
        mgr.ToggleMode();
        Assert.Equal(EditorMode.Edit, fired);
    }
}

public class GeometrySystemSelectionTests
{
    private static GeometrySystem MakeSystem() => new();

    [Fact]
    public void SelectMesh_MarksMeshSelected_AndIncrementsSelectionVersion()
    {
        var sys    = MakeSystem();
        var mesh   = new HalfEdgeMesh();
        sys.Register(mesh);
        var before = sys.SelectionVersion;

        sys.SelectMesh(mesh);

        Assert.True(mesh.Selected);
        Assert.Equal(before + 1, sys.SelectionVersion);
    }

    [Fact]
    public void SelectMesh_NonAdditive_DeselectsOthers()
    {
        var sys = MakeSystem();
        var a   = new HalfEdgeMesh();
        var b   = new HalfEdgeMesh();
        sys.Register(a); sys.Register(b);
        sys.SelectMesh(a);
        sys.SelectMesh(b, additive: false);

        Assert.False(a.Selected);
        Assert.True(b.Selected);
    }

    [Fact]
    public void SelectMesh_Additive_KeepsOthersSelected()
    {
        var sys = MakeSystem();
        var a   = new HalfEdgeMesh();
        var b   = new HalfEdgeMesh();
        sys.Register(a); sys.Register(b);
        sys.SelectMesh(a);
        sys.SelectMesh(b, additive: true);

        Assert.True(a.Selected);
        Assert.True(b.Selected);
    }

    [Fact]
    public void DeselectAllMeshes_ClearsAll()
    {
        var sys  = MakeSystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        sys.SelectMesh(mesh);

        sys.DeselectAllMeshes();

        Assert.False(mesh.Selected);
    }

    [Fact]
    public void Select_Vertex_MarksVertexAndIncrementsVersion()
    {
        var sys    = MakeSystem();
        var mesh   = new HalfEdgeMesh();
        sys.Register(mesh);
        var v      = mesh.AddVertex(Vector3.Zero);
        var before = sys.SelectionVersion;

        sys.Select(mesh, v);

        Assert.True(v.Selected);
        Assert.Equal(before + 1, sys.SelectionVersion);
    }

    [Fact]
    public void Select_Vertex_NonAdditive_DeselectsOtherVertices()
    {
        var sys  = MakeSystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var a = mesh.AddVertex(Vector3.Zero);
        var b = mesh.AddVertex(Vector3.UnitX);
        sys.Select(mesh, a);
        sys.Select(mesh, b, additive: false);

        Assert.False(a.Selected);
        Assert.True(b.Selected);
    }

    [Fact]
    public void DeselectAll_ClearsVertexEdgeFace()
    {
        var sys  = MakeSystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var v = mesh.AddVertex(Vector3.Zero);
        sys.Select(mesh, v);

        sys.DeselectAll();

        Assert.False(v.Selected);
    }

    [Fact]
    public void SelectAll_VertexMode_SelectsAllVertices()
    {
        var sys  = MakeSystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        mesh.AddVertex(Vector3.Zero);
        mesh.AddVertex(Vector3.UnitX);
        sys.SelectionMode = SelectionMode.Vertex;

        sys.SelectAll();

        Assert.All(mesh.Vertices, v => Assert.True(v.Selected));
    }

    [Fact]
    public void InvalidateGeometry_BumpsVersionOnAllMeshes()
    {
        var sys    = MakeSystem();
        var mesh   = new HalfEdgeMesh();
        sys.Register(mesh);
        var before = mesh.Version;

        sys.InvalidateGeometry();

        Assert.True(mesh.Version > before);
    }
}
