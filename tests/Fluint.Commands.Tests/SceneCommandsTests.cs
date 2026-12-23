using System.Reflection;
using Fluint.Editor.Base.Geometry;
using Fluint.Graphics.Base.Geometry;
using Fluint.Layer.Commands;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using Fluint.SDK.Commands.Base;

namespace Fluint.Commands.Tests;

/// <summary>
///     The commands an agent "sees" with, run against the real geometry system and a real half-edge mesh.
/// </summary>
public class SceneCommandsTests
{
    private static HalfEdgeMesh Triangle(float height)
    {
        var mesh = new HalfEdgeMesh();
        var a = mesh.AddVertex(new Vector3(0, 0, 0));
        var b = mesh.AddVertex(new Vector3(2, 0, 0));
        var c = mesh.AddVertex(new Vector3(0, height, -1));
        mesh.AddFace(a, b, c);
        return mesh;
    }

    private static GeometrySystem SceneWithTwoMeshes()
    {
        var system = new GeometrySystem();
        system.Register(Triangle(3));
        system.Register(Triangle(5));
        return system;
    }

    [Fact]
    public void Scene_DescribesEveryMesh()
    {
        var system = SceneWithTwoMeshes();
        var second = system.Meshes.ElementAt(1);
        second.BaseColor = new Vector4(1, 0.5f, 0, 1);
        second.Selected = true;

        var result = new Scene(system).Run(NoArguments.Instance);
        var data = Packets.AsJson(result.Data);

        Assert.Equal(CommandStatus.Success, result.Status);
        Assert.Equal(2, data.GetProperty("mesh_count").GetInt32());

        var mesh = data.GetProperty("meshes")[1];
        Assert.Equal(1, mesh.GetProperty("id").GetInt32());
        Assert.Equal(3, mesh.GetProperty("vertices").GetInt32());
        Assert.Equal(3, mesh.GetProperty("edges").GetInt32());
        Assert.Equal(1, mesh.GetProperty("faces").GetInt32());
        Assert.True(mesh.GetProperty("selected").GetBoolean());
        Assert.Equal([1f, 0.5f, 0f, 1f], mesh.GetProperty("color").EnumerateArray().Select(part => part.GetSingle()));
        Assert.Equal([0f, 0f, -1f], mesh.GetProperty("bounds").GetProperty("min").EnumerateArray().Select(part => part.GetSingle()));
        Assert.Equal([2f, 5f, 0f], mesh.GetProperty("bounds").GetProperty("max").EnumerateArray().Select(part => part.GetSingle()));
        Assert.False(data.GetProperty("meshes")[0].GetProperty("selected").GetBoolean());
    }

    [Fact]
    public void Scene_WithNothingInIt_SaysSo()
    {
        var result = new Scene(new GeometrySystem()).Run(NoArguments.Instance);

        Assert.Equal("The scene is empty.", result.Message);
        Assert.Equal(0, Packets.AsJson(result.Data).GetProperty("mesh_count").GetInt32());
    }

    [Fact]
    public void Selection_ReportsSelectedMeshes_AndSelectedElementsInsideThem()
    {
        var system = SceneWithTwoMeshes();
        var second = system.Meshes.ElementAt(1);
        second.Selected = true;
        second.Vertices[0].Selected = true;
        second.Vertices[2].Selected = true;
        second.Faces[0].Selected = true;

        var data = Packets.AsJson(new Selection(system).Run(NoArguments.Instance).Data);

        Assert.Equal([1], data.GetProperty("meshes").EnumerateArray().Select(id => id.GetInt32()));
        Assert.Equal("vertex", data.GetProperty("selection_mode").GetString());

        var elements = Assert.Single(data.GetProperty("elements").EnumerateArray());
        Assert.Equal(1, elements.GetProperty("mesh").GetInt32());
        Assert.Equal(2, elements.GetProperty("vertex_count").GetInt32());
        Assert.Equal([0, 2], elements.GetProperty("vertices").EnumerateArray().Select(index => index.GetInt32()));
        Assert.Equal([0], elements.GetProperty("faces").EnumerateArray().Select(index => index.GetInt32()));
        Assert.Equal(0, elements.GetProperty("edge_count").GetInt32());
    }

    [Fact]
    public void Selection_WithNothingSelected_SaysSo()
    {
        Assert.Equal("Nothing is selected.", new Selection(SceneWithTwoMeshes()).Run(NoArguments.Instance).Message);
    }

    [Fact]
    public void EditorState_ReportsWhatThereIs_AlsoWithoutAWindow()
    {
        var system = new GeometrySystem { RenderWireframe = false };

        var data = Packets.AsJson(new EditorState(system).Run(NoArguments.Instance).Data);

        Assert.Equal("vertex", data.GetProperty("selection_mode").GetString());
        Assert.True(data.GetProperty("render_surfaces").GetBoolean());
        Assert.False(data.GetProperty("render_wireframe").GetBoolean());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, data.GetProperty("active_tool").ValueKind);
        Assert.Empty(data.GetProperty("tools").EnumerateArray());
    }

    [Fact]
    public void SceneCommands_WithoutTheGeometryModule_FailPolitely()
    {
        Assert.Equal(CommandStatus.Failure, new Scene().Run(NoArguments.Instance).Status);
        Assert.Equal(CommandStatus.Failure, new Selection().Run(NoArguments.Instance).Status);
        Assert.Equal(CommandStatus.Failure, new EditorState().Run(NoArguments.Instance).Status);
    }

    // ---- camera ----

    [Fact]
    public void Camera_WithoutAViewport_ExplainsWhy()
    {
        var result = new Camera().Run(new Camera.Arguments());

        Assert.Equal(CommandStatus.Failure, result.Status);
        Assert.Equal("There is no viewport: no camera view is open. In the editor, open one with Tools > Camera.", result.Message);
    }

    [Fact]
    public void CameraSet_ChangesOnlyWhatWasGiven_AndCameraReadsItBack()
    {
        var camera = new FakeCamera { Position = new Vector3(1, 2, 3), Pitch = 10, Yaw = 20, Zoom = 0.5f, Fov = 60 };
        var viewports = new FakeViewports(camera);

        var set = new CameraSet(viewports).Run(new CameraSet.Arguments { Y = 9, Yaw = -45, Projection = ProjectionMode.Orthogonal });

        Assert.Equal(CommandStatus.Success, set.Status);
        Assert.Equal(new Vector3(1, 9, 3), camera.Position);
        Assert.Equal((10f, -45f, 0.5f, 60f), (camera.Pitch, camera.Yaw, camera.Zoom, camera.Fov));
        Assert.Equal(ProjectionMode.Orthogonal, camera.ProjectionMode);
        Assert.Equal(1, camera.VectorUpdates);

        var data = Packets.AsJson(new Camera(viewports).Run(new Camera.Arguments()).Data);
        Assert.Equal([1f, 9f, 3f], data.GetProperty("position").EnumerateArray().Select(part => part.GetSingle()));
        Assert.Equal(-45f, data.GetProperty("yaw").GetSingle());
        Assert.Equal("orthogonal", data.GetProperty("projection").GetString());
        Assert.Equal(0, data.GetProperty("viewport").GetInt32());
    }

    [Fact]
    public void Camera_ForAViewportThatDoesNotExist_SaysWhichOnesDo()
    {
        var result = new Camera(new FakeViewports(new FakeCamera())).Run(new Camera.Arguments { Viewport = 3 });

        Assert.Equal("There is no viewport 3. The viewports are numbered 0 to 0.", result.Message);
    }

    [Fact]
    public void CameraIsRead_AndCameraSetIsWrite()
    {
        Assert.Equal(CommandAccess.Read, new Camera().Descriptor.Access);
        Assert.Equal(CommandAccess.Read, new Scene().Descriptor.Access);
        Assert.Equal(CommandAccess.Read, new Selection().Descriptor.Access);
        Assert.Equal(CommandAccess.Read, new EditorState().Descriptor.Access);
        Assert.Equal(CommandAccess.Write, new CameraSet().Descriptor.Access);
    }

    private sealed class FakeCamera : ICamera
    {
        public int VectorUpdates
        {
            get;
            private set;
        }

        public float Zoom { get; set; }
        public Vector3 Position { get; set; }
        public Viewport Viewport { get; set; }
        public Vector3 Front => new(0, 0, -1);
        public Vector3 Up => new(0, 1, 0);
        public Vector3 Right => new(1, 0, 0);
        public float Pitch { get; set; }
        public float Yaw { get; set; }
        public float Fov { get; set; }
        public ProjectionMode ProjectionMode { get; set; }

        public Matrix GetViewMatrix() => default;
        public Matrix GetProjectionMatrix() => default;

        public void UpdateVectors()
        {
            VectorUpdates++;
        }
    }

    /// <summary>One viewport whose only working member is its camera.</summary>
    private sealed class FakeViewports : IViewportRegistry
    {
        public FakeViewports(ICamera camera)
        {
            // IViewportContext has many members the commands never touch. A DispatchProxy builds an object
            // that implements an interface at run time and sends every call to one method.
            var viewport = DispatchProxy.Create<IViewportContext, CameraOnly>();
            ((CameraOnly)(object)viewport).Camera = camera;
            Viewports = [viewport];
        }

        public IReadOnlyList<IViewportContext> Viewports
        {
            get;
        }

        public IViewportContext Current => null;

        public void Register(IViewportContext viewport)
        {
        }

        public void MarkCurrent(IViewportContext viewport)
        {
        }
    }

    public class CameraOnly : DispatchProxy
    {
        public ICamera Camera
        {
            get;
            set;
        }

        protected override object Invoke(MethodInfo method, object[] args)
        {
            return method?.Name == "get_Camera" ? Camera : null;
        }
    }
}
