using Fluint.Editor.Base.Geometry;
using Fluint.Graphics.Base.Geometry;
using Fluint.Graphics.RayTracer.Objects;
using Fluint.Graphics.RayTracer.Rendering;
using Fluint.Graphics.RayTracer.Scenes;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Implementation.Threading.Tests;

public class SceneSnapshotTests
{
    private static IGeometryMesh Box(float size = 1f)
    {
        return GeometryPrimitives.Box(new HalfEdgeMeshBuilder(), new Vector3(size));
    }

    [Fact]
    public void Snapshot_IsUnaffectedByLaterChangesToTheScene()
    {
        var system = new GeometrySystem();
        var box = Box();
        box.BaseColor = new Vector4(1f, 0f, 0f, 1f);
        system.Register(box);

        var snapshot = SceneSnapshot.Capture(system.Meshes, [new BlackHoleParams { SchwarzschildRadius = 1f }]);

        var mesh = Assert.Single(snapshot.Meshes);
        var trianglesBefore = mesh.Triangles.ToArray();
        Assert.Equal(12, trianglesBefore.Length); // 6 quads, 2 triangles each

        // Everything the editor can do to the scene afterwards.
        foreach (var vertex in box.Vertices)
        {
            vertex.Position += new Vector3(10f, 20f, 30f);
        }

        box.BaseColor = new Vector4(0f, 1f, 0f, 1f);
        box.Invalidate();
        system.Register(Box(5f));
        system.Purge(box);

        Assert.Same(mesh, Assert.Single(snapshot.Meshes));
        Assert.Equal(trianglesBefore, mesh.Triangles);
        Assert.Equal(new Color4(1f, 0f, 0f, 1f), mesh.Color);
        Assert.Equal(1f, Assert.Single(snapshot.BlackHoles).SchwarzschildRadius);
    }

    [Fact]
    public void BlackHoles_AreCopiedIntoTheSnapshot()
    {
        var world = new GeometryMeshWorld(new GeometrySystem());
        world.BlackHoles.Add(new BlackHoleParams { SchwarzschildRadius = 1f });

        Assert.True(world.TryCapture(out var snapshot));

        world.BlackHoles[0] = new BlackHoleParams { SchwarzschildRadius = 9f };
        world.BlackHoles.Clear();

        Assert.Equal(1f, Assert.Single(snapshot.BlackHoles).SchwarzschildRadius);
    }

    [Fact]
    public void TryCapture_OnlyCopiesWhenSomethingChanged()
    {
        var system = new GeometrySystem();
        var box = Box();
        system.Register(box);
        var world = new GeometryMeshWorld(system);

        Assert.True(world.TryCapture(out _));
        Assert.False(world.TryCapture(out var unchanged));
        Assert.Null(unchanged);

        box.Invalidate();
        Assert.True(world.TryCapture(out _));
        Assert.False(world.TryCapture(out _));

        world.Rebuild();
        Assert.True(world.TryCapture(out _));
        Assert.False(world.TryCapture(out _));

        var second = Box(2f);
        system.Register(second);
        Assert.True(world.TryCapture(out var withTwo));
        Assert.Equal(2, withTwo.Meshes.Length);

        system.Purge(second);
        Assert.True(world.TryCapture(out var withOne));
        Assert.Single(withOne.Meshes);
        Assert.False(world.TryCapture(out _));
    }

    [Fact]
    public void Renderer_KeepsTracing_WhileTheSceneChangesUnderneath()
    {
        var system = new GeometrySystem();
        system.Register(Box());
        var world = new GeometryMeshWorld(system);
        var renderer = new RayTracerRenderer(16, 16, 1, 2);

        Assert.True(world.TryCapture(out var first));
        renderer.SetScene(new SnapshotWorld(first));
        renderer.Start();

        try
        {
            // This thread plays the editor: it adds, moves and removes meshes as fast as it can and hands
            // the tracer a fresh copy each time. Reading the live meshes from the tracer threads instead
            // (what the code did before) fails here with "Collection was modified".
            var images = 0;
            var deadline = DateTime.UtcNow.AddSeconds(20);

            for (var i = 0; (i < 300 || images == 0) && DateTime.UtcNow < deadline; i++)
            {
                var extra = Box(1f + i % 3);
                system.Register(extra);

                foreach (var vertex in extra.Vertices)
                {
                    vertex.Position += new Vector3(0.01f * i);
                }

                extra.Invalidate();

                if (world.TryCapture(out var snapshot))
                {
                    renderer.SetScene(new SnapshotWorld(snapshot));
                }

                system.Purge(extra);

                if (renderer.ConsumeBuffer() is { } image)
                {
                    Assert.Equal(16 * 16 * 4, image.Length);
                    images++;
                }
            }

            Assert.Null(renderer.Failure);
            Assert.True(renderer.IsRunning);
            Assert.True(images > 0, "The tracer produced no image.");
        }
        finally
        {
            renderer.Stop();
        }

        Assert.False(renderer.IsRunning);
    }

    [Fact]
    public void Renderer_StopEndsTheThread_AndStartResumes()
    {
        var renderer = new RayTracerRenderer(16, 16, 1, 2);
        renderer.SetScene(new SnapshotWorld(SceneSnapshot.Capture([Box()], [])));

        renderer.Start();
        Assert.True(SpinWait.SpinUntil(() => renderer.ConsumeBuffer() is not null, TimeSpan.FromSeconds(20)));

        renderer.Stop();
        Assert.False(renderer.IsRunning);

        // Nothing is traced while stopped.
        renderer.ConsumeBuffer();
        Thread.Sleep(50);
        Assert.Null(renderer.ConsumeBuffer());

        renderer.Start();
        Assert.True(SpinWait.SpinUntil(() => renderer.ConsumeBuffer() is not null, TimeSpan.FromSeconds(20)));
        Assert.Null(renderer.Failure);

        renderer.Stop();
        Assert.False(renderer.IsRunning);
    }
}
