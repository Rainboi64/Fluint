using System.Linq;
using Fluint.Editor.Base;
using Fluint.Editor.Base.Geometry;
using Fluint.Editor.Base.Transform;
using Fluint.Editor.Base.Viewport;
using Fluint.Graphics.Base;
using Fluint.Graphics.Base.Geometry;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Transform;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class NearestHitPickingTests
{
    // A camera at z = 10 looking down -Z, straight through the middle of both quads.
    private static readonly Ray ThroughCenter = new(new Vector3(0.2f, 0.1f, 10f), -Vector3.UnitZ);

    private static (GeometrySystem sys, HalfEdgeMesh near, HalfEdgeMesh far) TwoOverlappingQuads(bool farFirst)
    {
        var sys = new GeometrySystem();
        var near = Shapes.Quad(z: 0f);
        var far = Shapes.Quad(z: -5f);

        if (farFirst)
        {
            sys.Register(far);
            sys.Register(near);
        }
        else
        {
            sys.Register(near);
            sys.Register(far);
        }

        return (sys, near, far);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PickMesh_ReturnsTheMeshInFront_WhateverTheRegistrationOrder(bool farFirst)
    {
        var (sys, near, _) = TwoOverlappingQuads(farFirst);

        Assert.True(sys.PickMesh(ThroughCenter, out var picked));
        Assert.Same(near, picked);
    }

    [Fact]
    public void PickMesh_ReturnsTheMeshTheRayActuallyHits_NotTheFirstInTheList()
    {
        var sys = new GeometrySystem();
        var left = Shapes.Quad(z: 0f, x: -10f);
        var right = Shapes.Quad(z: 0f, x: 10f);
        sys.Register(left);
        sys.Register(right);

        var ray = new Ray(new Vector3(10f, 0f, 10f), -Vector3.UnitZ);

        Assert.True(sys.PickMesh(ray, out var picked));
        Assert.Same(right, picked);
    }

    [Fact]
    public void PickMesh_MissesWhenTheRayHitsNothing()
    {
        var (sys, _, _) = TwoOverlappingQuads(farFirst: true);
        var ray = new Ray(new Vector3(50f, 50f, 10f), -Vector3.UnitZ);

        Assert.False(sys.PickMesh(ray, out var picked));
        Assert.Null(picked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PickFace_ReturnsTheNearestFace(bool farFirst)
    {
        var (sys, near, _) = TwoOverlappingQuads(farFirst);

        Assert.True(sys.Pick(ThroughCenter, out IFace face));
        Assert.Same(near.Faces[0], face);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PickVertex_ReturnsTheNearestVertex(bool farFirst)
    {
        var (sys, near, _) = TwoOverlappingQuads(farFirst);
        var throughCorner = new Ray(new Vector3(1f, 1f, 10f), -Vector3.UnitZ);

        Assert.True(sys.Pick(throughCorner, out IVertex vertex));
        Assert.Contains(vertex, near.Vertices);
        Assert.Equal(new Vector3(1f, 1f, 0f), vertex.Position);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PickEdge_ReturnsTheNearestEdge_EvenOnABorderWithNoTwin(bool farFirst)
    {
        var (sys, near, _) = TwoOverlappingQuads(farFirst);
        var throughRightEdge = new Ray(new Vector3(1f, 0.3f, 10f), -Vector3.UnitZ);

        Assert.True(sys.Pick(throughRightEdge, out IEdge edge));
        Assert.Contains(edge, near.Edges);
        Assert.Null(edge.HalfEdge.Twin); // a border edge: the old code collapsed these to a point

        var ends = new[] { edge.HalfEdge.Origin.Position, edge.HalfEdge.Next.Origin.Position };
        Assert.All(ends, end => Assert.Equal(1f, end.X));
    }

    [Fact]
    public void PickEdge_MissesWhenTheRayPassesTheMiddleOfAFace()
    {
        var (sys, _, _) = TwoOverlappingQuads(farFirst: true);

        Assert.False(sys.Pick(ThroughCenter, out IEdge _));
    }

    [Fact]
    public void PickInsideOneMesh_IgnoresOtherMeshes_EvenIfTheyAreCloser()
    {
        var (sys, _, far) = TwoOverlappingQuads(farFirst: false);

        Assert.True(sys.Pick(ThroughCenter, far, out IFace face));
        Assert.Same(far.Faces[0], face);

        Assert.False(sys.Pick(ThroughCenter, null, out IFace none));
        Assert.Null(none);
    }
}

public class RaySegmentDistanceTests
{
    [Fact]
    public void RayCrossingAboveTheMiddleOfASegment()
    {
        var ray = new Ray(new Vector3(0f, 0.5f, 10f), -Vector3.UnitZ);
        var a = new Vector3(-1f, 0f, 0f);
        var b = new Vector3(1f, 0f, 0f);

        var distance = Collision.DistanceRayToSegment(ref ray, ref a, ref b, out var along);

        Assert.Equal(0.5f, distance, 4);
        Assert.Equal(10f, along, 4);
    }

    [Fact]
    public void RayPassingBeyondTheEndOfASegment_MeasuresToThatEnd()
    {
        var ray = new Ray(new Vector3(3f, 0f, 10f), -Vector3.UnitZ);
        var a = new Vector3(-1f, 0f, 0f);
        var b = new Vector3(1f, 0f, 0f);

        var distance = Collision.DistanceRayToSegment(ref ray, ref a, ref b, out var along);

        Assert.Equal(2f, distance, 4);
        Assert.Equal(10f, along, 4);
    }

    [Fact]
    public void SegmentBehindTheRay_MeasuresFromTheRayOrigin()
    {
        var ray = new Ray(new Vector3(0f, 0f, 10f), -Vector3.UnitZ);
        var a = new Vector3(-1f, 0f, 12f);
        var b = new Vector3(1f, 0f, 12f);

        var distance = Collision.DistanceRayToSegment(ref ray, ref a, ref b, out var along);

        Assert.Equal(2f, distance, 4);
        Assert.Equal(0f, along, 4);
    }

    [Fact]
    public void SegmentThatIsASinglePoint()
    {
        var ray = new Ray(new Vector3(0f, 0f, 10f), -Vector3.UnitZ);
        var a = new Vector3(0f, 3f, 4f);
        var b = a;

        var distance = Collision.DistanceRayToSegment(ref ray, ref a, ref b, out var along);

        Assert.Equal(3f, distance, 4);
        Assert.Equal(6f, along, 4);
    }
}

public class ViewportPickingTests
{
    private static Camera MakeCamera(ProjectionMode mode)
    {
        var viewport = new Viewport(0, 0, 800, 600, 0.1f, 100f);
        var camera = new Camera
        {
            Viewport = viewport,
            ProjectionMode = mode,
            Position = new Vector3(3f, 4f, 10f),
            Zoom = 0.02f
        };
        camera.Fov = 60f;
        camera.Pitch = -20f;
        camera.Yaw = -100f;
        return camera;
    }

    private static float DistanceToRay(Ray ray, Vector3 point)
    {
        var along = Vector3.Dot(point - ray.Position, ray.Direction);
        return (point - (ray.Position + ray.Direction * along)).Length();
    }

    [Theory]
    [InlineData(ProjectionMode.Prespective)]
    [InlineData(ProjectionMode.Orthogonal)]
    public void RayThroughTheSpotWhereAPointIsDrawn_PassesThroughThatPoint(ProjectionMode mode)
    {
        var camera = MakeCamera(mode);
        var size = new Vector2(800, 600);
        var viewProjection = camera.GetViewMatrix() * camera.GetProjectionMatrix();
        var world = new Vector3(1.5f, 0.5f, -2f);

        var pointer = ViewportPicking.WorldToPointer(world, size, viewProjection);
        var ray = ViewportPicking.RayThrough(pointer, size, viewProjection);

        Assert.InRange(pointer.X, 0f, size.X); // the point is on screen, so this is a real test
        Assert.InRange(pointer.Y, 0f, size.Y);
        Assert.True(DistanceToRay(ray, world) < 0.01f);
    }

    [Fact]
    public void PointsHigherInTheWorld_AreDrawnHigherOnScreen()
    {
        // Screen Y grows downward, world Y grows upward. Getting this flip wrong mirrors every pick.
        var camera = MakeCamera(ProjectionMode.Prespective);
        var size = new Vector2(800, 600);
        var viewProjection = camera.GetViewMatrix() * camera.GetProjectionMatrix();

        var low = ViewportPicking.WorldToPointer(new Vector3(0f, 0f, 0f), size, viewProjection);
        var high = ViewportPicking.WorldToPointer(new Vector3(0f, 2f, 0f), size, viewProjection);

        Assert.True(high.Y < low.Y);
    }
}

public class ActiveMeshTests
{
    [Fact]
    public void SelectMesh_MakesItTheActiveMesh()
    {
        var sys = new GeometrySystem();
        var a = new HalfEdgeMesh();
        var b = new HalfEdgeMesh();
        sys.Register(a);
        sys.Register(b);

        Assert.Null(sys.ActiveMesh);

        sys.SelectMesh(a);
        Assert.Same(a, sys.ActiveMesh);

        sys.SelectMesh(b, additive: true);
        Assert.Same(b, sys.ActiveMesh); // the one selected last
    }

    [Fact]
    public void DeselectAllMeshes_KeepsTheActiveMesh()
    {
        var sys = new GeometrySystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        sys.SelectMesh(mesh);

        sys.DeselectAllMeshes();

        Assert.Same(mesh, sys.ActiveMesh);
    }

    [Fact]
    public void Purge_ClearsTheActiveMesh_WhenItIsTheOneRemoved()
    {
        var sys = new GeometrySystem();
        var a = new HalfEdgeMesh();
        var b = new HalfEdgeMesh();
        sys.Register(a);
        sys.Register(b);
        sys.SelectMesh(a);

        sys.Purge(b);
        Assert.Same(a, sys.ActiveMesh);

        sys.Purge(a);
        Assert.Null(sys.ActiveMesh);
    }

    [Fact]
    public void Select_WithNoActiveMesh_DoesNotThrow()
    {
        // The plain-click crash: Select(ActiveMesh, ...) with ActiveMesh == null.
        var sys = new GeometrySystem();
        var mesh = Shapes.Quad(z: 0f);
        sys.Register(mesh);

        sys.Select(null, mesh.Vertices[0]);
        sys.Select(null, mesh.Edges[0]);
        sys.Select(null, mesh.Faces[0]);

        Assert.True(mesh.Vertices[0].Selected);
        Assert.True(mesh.Edges[0].Selected);
        Assert.True(mesh.Faces[0].Selected);
    }

    [Fact]
    public void EnterEdit_UsesTheActiveMesh_AndDropsTheObjectSelection()
    {
        var sys = new GeometrySystem();
        var modes = new EditorModeManager();
        var mesh = Shapes.Quad(z: 0f);
        var other = Shapes.Quad(z: -5f);
        sys.Register(other);
        sys.Register(mesh);
        sys.SelectMesh(mesh);

        Assert.True(EditorModeTransitions.EnterEdit(modes, sys));

        Assert.Equal(EditorMode.Edit, modes.Mode);
        Assert.Same(mesh, sys.ActiveMesh);
        Assert.False(mesh.Selected);
    }

    [Fact]
    public void EnterEdit_WithNothingEverSelected_FallsBackToTheFirstMesh()
    {
        var sys = new GeometrySystem();
        var modes = new EditorModeManager();
        var mesh = Shapes.Quad(z: 0f);
        sys.Register(mesh);

        Assert.True(EditorModeTransitions.EnterEdit(modes, sys));

        Assert.Same(mesh, sys.ActiveMesh);
        Assert.Equal(EditorMode.Edit, modes.Mode);
    }

    [Fact]
    public void EnterEdit_InAnEmptyScene_StaysInObjectMode()
    {
        var sys = new GeometrySystem();
        var modes = new EditorModeManager();

        Assert.False(EditorModeTransitions.EnterEdit(modes, sys));

        Assert.Equal(EditorMode.Object, modes.Mode);
        Assert.Null(sys.ActiveMesh);
    }

    [Fact]
    public void ExitEdit_ReselectsTheMesh_AndClearsWhatWasSelectedInsideIt()
    {
        var sys = new GeometrySystem();
        var modes = new EditorModeManager();
        var mesh = Shapes.Quad(z: 0f);
        sys.Register(mesh);
        sys.SelectMesh(mesh);
        EditorModeTransitions.EnterEdit(modes, sys);
        sys.Select(mesh, mesh.Vertices[0]);

        Assert.True(EditorModeTransitions.ExitEdit(modes, sys));

        Assert.Equal(EditorMode.Object, modes.Mode);
        Assert.True(mesh.Selected);
        Assert.False(mesh.Vertices[0].Selected);
    }

    [Fact]
    public void Toggle_GoesThereAndBack()
    {
        var sys = new GeometrySystem();
        var modes = new EditorModeManager();
        sys.Register(Shapes.Quad(z: 0f));

        EditorModeTransitions.Toggle(modes, sys);
        Assert.Equal(EditorMode.Edit, modes.Mode);

        EditorModeTransitions.Toggle(modes, sys);
        Assert.Equal(EditorMode.Object, modes.Mode);
    }

    [Fact]
    public void InEditMode_ATransformMovesOnlyTheSelectedVertices()
    {
        var sys = new GeometrySystem();
        var modes = new EditorModeManager();
        var mesh = Shapes.Quad(z: 0f);
        sys.Register(mesh);
        sys.SelectMesh(mesh);

        var wholeMesh = new TransformSession(TransformType.Translate, AxisConstraint.Free, sys, new UndoStack());
        Assert.Equal(4, wholeMesh.TargetCount);

        EditorModeTransitions.EnterEdit(modes, sys);
        sys.Select(mesh, mesh.Vertices[0]);

        var oneVertex = new TransformSession(TransformType.Translate, AxisConstraint.Free, sys, new UndoStack());
        Assert.Equal(1, oneVertex.TargetCount);
    }
}
