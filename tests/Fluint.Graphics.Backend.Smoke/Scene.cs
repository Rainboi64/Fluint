//
// Scene.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Linq;
using Fluint.Editor.Base.Geometry;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.Common.UI;
using Fluint.Graphics.Base;
using Fluint.Graphics.Base.Geometry;
using Fluint.Graphics.Base.Renderers;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Mathematics;
using ImGuiNET;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Fluint.Graphics.Backend.Smoke;

/// <summary>
///     Draws what the editor draws, with the editor's own renderers, and saves the picture. Run it with two
///     backends to compare them.
/// </summary>
internal static class Scene
{
    private const int Width = 960;
    private const int Height = 640;

    /// <param name="frames">At least 6. A large number shows whether memory use stays level.</param>
    public static void Save(GraphicsDeviceBase device, IGraphicsFactory factory, ILogger logger, string path,
        int frames)
    {
        var viewport = new Viewport(0, 0, Width - 40, Height - 80, 0.01f, 100000f);
        var camera = new Camera { Position = new Vector3(5f, 4f, 7f), Viewport = viewport, Fov = 60 };
        camera.Pitch = -24;
        camera.Yaw = -125;

        var system = new GeometrySystem();
        var box = GeometryPrimitives.Box(new HalfEdgeMeshBuilder(), new Vector3(2f, 2f, 2f));
        box.BaseColor = new Vector4(0.9f, 0.35f, 0.25f, 1f);
        var sphere = GeometryPrimitives.Sphere(new HalfEdgeMeshBuilder(), 1.2f, 24);
        sphere.BaseColor = new Vector4(0.3f, 0.75f, 0.4f, 1f);
        var selected = GeometryPrimitives.Cylinder(new HalfEdgeMeshBuilder(), 0.8f, 2f, 20);
        selected.Selected = true;
        var removed = GeometryPrimitives.Box(new HalfEdgeMeshBuilder(), new Vector3(20f, 20f, 20f));

        Move(sphere, new Vector3(3f, 0.5f, 1f));
        Move(selected, new Vector3(-2.5f, 0.5f, 2.5f));

        // One face missing: its neighbours have border edges.
        box.RemoveFace(box.Faces[^1]);

        foreach (var mesh in new[] { box, sphere, selected, removed })
        {
            system.Register(mesh);
        }

        var debug = new DebugServer();
        var yellow = new Vector4(1f, 1f, 0f, 1f);
        debug.DrawVertices([
            new PositionColorVertex(new Vector3(0, 0, 0), yellow), new PositionColorVertex(new Vector3(0, 4, 0), yellow)
        ]);

        var pipeline = new RenderingPipeline();
        pipeline.Renderers.Add(new GridRenderer(factory)
        {
            Grid = new Grid(new Vector2(0.5f, 0.5f), new Vector2i(64, 64)), Viewport = viewport
        });
        pipeline.Renderers.Add(new MeshRenderer(factory, system) { Camera = camera, Viewport = viewport });
        pipeline.Renderers.Add(new GeometryRenderer(factory, system) { Viewport = viewport });
        pipeline.Renderers.Add(new DebugRenderer(debug, factory) { Viewport = viewport });
        pipeline.Start();

        using var scene = factory.CreateSwapchain(new SwapChainDescriptor(viewport.Width, viewport.Height, false,
            false, SwapEffect.Discard));
        using var screen = factory.CreateSwapchain(new SwapChainDescriptor(Width, Height, false, false,
            SwapEffect.Discard));

        var puppet = new ImGuiPuppet(logger, new StubConfiguration(), device, factory, new WindowCapture());
        puppet.SetPossessed(new StubWindow(Width, Height));
        puppet.OnLoad();
        unsafe
        {
            // Keeps ImGui from leaving an imgui.ini in the current folder.
            ImGui.GetIO().NativePtr->IniFilename = null;
        }

        var list = factory.CreateCommandList();

        for (var frame = 0; frame < frames; frame++)
        {
            if (frame == 2)
            {
                // The big box hides everything until it is purged.
                system.Purge(removed);
            }

            if (frame == 3)
            {
                Move(sphere, new Vector3(0f, 0.3f, 0f));
            }

            foreach (var renderer in pipeline.Renderers)
            {
                renderer.WorldView = new ModelViewProjection(Matrix.Identity, camera.GetViewMatrix(),
                    camera.GetProjectionMatrix());
            }

            Target(list, scene, new Color4(0f, 0f, 0f, 0f));
            pipeline.PreRender();
            pipeline.Render();
            pipeline.PostRender();

            // OnLoad has already begun the first UI frame.
            if (frame > 0)
            {
                puppet.PreUpdate(1.0 / 60.0);
            }

            DrawUi(device, scene, viewport);

            // The off-screen target stands in for the window, because a window's pixels cannot be read back
            // everywhere. The real window gets the same frame.
            Target(list, screen, new Color4(0.05f, 0.05f, 0.05f, 1f));
            puppet.PreRender(1.0 / 60.0);

            device.BeginFrame(new Color4(0.05f, 0.05f, 0.05f, 1f));

            // An image of the window belongs to nobody; a texture standing in for one has an owner.
            var reachedWindow = device.BackBuffer is { Owner: null };
            device.EndFrame();

            if (frame > 0 && frame % 1000 == 0)
            {
                using var process = System.Diagnostics.Process.GetCurrentProcess();
                Console.WriteLine(
                    $"frame {frame}: {process.WorkingSet64 / (1024 * 1024)} MB, {device.LiveResourceCount} resources, window image: {reachedWindow}");
            }

            device.ThrowOnError("scene");
        }

        var pixels = device.ReadTexture(screen.TextureView);
        using var image = SixLabors.ImageSharp.Image.LoadPixelData<Rgba32>(pixels, Width, Height);
        if (device.IsTextureOriginBottomLeft)
        {
            Flip(image);
        }

        image.SaveAsPng(path);

        puppet.Dispose();
        pipeline.Dispose();
    }

    private static void DrawUi(GraphicsDeviceBase device, ISwapChain scene, Viewport viewport)
    {
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(10, 10));
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(Width - 20, Height - 20));
        ImGui.Begin("Camera");
        ImGui.Text("The quick brown fox jumps over the lazy dog. 0123456789");

        var flip = device.IsTextureOriginBottomLeft;
        ImGui.Image(scene.TextureView.Id, new System.Numerics.Vector2(viewport.Width, viewport.Height),
            new System.Numerics.Vector2(0, flip ? 1 : 0), new System.Numerics.Vector2(1, flip ? 0 : 1));
        ImGui.End();
    }

    private static void Target(ICommandList list, ISwapChain target, Color4 clear)
    {
        list.Clear();
        list.Begin("Target", null);
        list.SetRenderTarget(target.TextureView, target.DepthStencilView);
        list.ClearRenderTarget(target.TextureView, clear);
        list.ClearDepthStencil(target.DepthStencilView, 1f, 0);
        list.End();
        list.Submit();
    }

    private static void Move(Fluint.Layer.Graphics.Geometry.IGeometryMesh mesh, Vector3 offset)
    {
        foreach (var vertex in mesh.Vertices.ToArray())
        {
            vertex.Position += offset;
        }

        mesh.Invalidate();
    }

    private static void Flip(Image<Rgba32> image)
    {
        image.ProcessPixelRows(rows =>
        {
            var spare = new Rgba32[rows.Width];
            for (var y = 0; y < rows.Height / 2; y++)
            {
                var top = rows.GetRowSpan(y);
                var bottom = rows.GetRowSpan(rows.Height - 1 - y);
                top.CopyTo(spare);
                bottom.CopyTo(top);
                spare.CopyTo(bottom);
            }
        });
    }
}
