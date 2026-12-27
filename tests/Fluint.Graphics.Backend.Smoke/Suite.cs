//
// Suite.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.Common.Explicit;
using Fluint.Graphics.API.Common.UI;
using Fluint.Graphics.API.Common.Windowing;
using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Rendering;
using ImGuiNET;
using Vector2 = Fluint.Layer.Mathematics.Vector2;
using Vector3 = Fluint.Layer.Mathematics.Vector3;
using Vector4 = Fluint.Layer.Mathematics.Vector4;

namespace Fluint.Graphics.Backend.Smoke;

/// <summary>
///     The checks. Each one draws into a 64x64 target through the same interfaces the renderers use, then compares
///     individual pixels. Pixel coordinates are (x, y) from the top left, like the contract's rectangles.
/// </summary>
internal sealed class Suite
{
    public const int Size = 64;

    private static readonly Color4 Blue = new(0f, 0f, 1f, 1f);

    private const string FlatVertex =
        """
        layout(location = 0) in vec3 i_position;
        UNIFORM_BLOCK(0, FlatConstants) { vec4 color; vec4 offset; };
        void main() { gl_Position = vec4(i_position + offset.xyz, 1.0); }
        """;

    private const string FlatPixel =
        """
        UNIFORM_BLOCK(0, FlatConstants) { vec4 color; vec4 offset; };
        layout(location = 0) out vec4 o_color;
        void main() { o_color = color; }
        """;

    private const string TexturedVertex =
        """
        layout(location = 0) in vec3 i_position;
        layout(location = 1) in vec2 i_uv;
        VARYING(0) out vec2 fs_uv;
        void main() { fs_uv = i_uv; gl_Position = vec4(i_position, 1.0); }
        """;

    private const string TexturedPixel =
        """
        TEXTURE_2D(0, u_texture);
        VARYING(0) in vec2 fs_uv;
        layout(location = 0) out vec4 o_color;
        void main() { o_color = texture(u_texture, fs_uv); }
        """;

    // A square of half the target's size, for each one the lower left corner and the colour.
    private const string InstancedVertex =
        """
        STRUCTURED_BUFFER(0, u_places);
        VARYING(0) flat out vec4 fs_color;
        void main()
        {
            vec2 corner = vec2(VERTEX_ID == 1 || VERTEX_ID == 2 || VERTEX_ID == 4, VERTEX_ID == 2 || VERTEX_ID == 4 || VERTEX_ID == 5);
            fs_color = STRUCTURED_LOAD(u_places, INSTANCE_ID * 2 + 1);
            gl_Position = vec4(STRUCTURED_LOAD(u_places, INSTANCE_ID * 2).xy + corner, 0.0, 1.0);
        }
        """;

    private const string InstancedPixel =
        """
        VARYING(0) flat in vec4 fs_color;
        layout(location = 0) out vec4 o_color;
        void main() { o_color = fs_color; }
        """;

    // Every attribute of a face with an image, and what the map editor does with them.
    private const string SkinVertexText =
        """
        layout(location = 0) in vec3 i_position;
        layout(location = 1) in vec2 i_uv;
        layout(location = 2) in vec3 i_normal;
        layout(location = 3) in vec3 i_tangent;
        UNIFORM_BLOCK(0, SkinConstants) { mat4 model; mat4 view; mat4 projection; vec4 u_tint; vec4 u_light; };
        VARYING(0) out vec2 v_uv;
        VARYING(1) out vec3 v_color;
        void main()
        {
            v_uv = i_uv + i_tangent.xy;
            v_color = u_tint.rgb * (u_light.w + max(dot(i_normal, u_light.xyz), 0.0));
            gl_Position = projection * view * model * vec4(i_position, 1.0);
        }
        """;

    private const string SkinPixelText =
        """
        TEXTURE_2D(0, u_image);
        VARYING(0) in vec2 v_uv;
        VARYING(1) in vec3 v_color;
        layout(location = 0) out vec4 o_color;
        void main() { o_color = vec4(texture(u_image, v_uv).rgb * v_color, 1.0); }
        """;

    // The place only, and the same place together with other things that a compiler can calculate with parts of it.
    private const string PlaceVertex =
        """
        layout(location = 0) in vec3 i_position;
        UNIFORM_BLOCK(0, PlaceConstants) { mat4 model; mat4 view; mat4 projection; };
        void main() { gl_Position = projection * view * model * vec4(i_position, 1.0); }
        """;

    private const string PlaceAndMoreVertex =
        """
        layout(location = 0) in vec3 i_position;
        UNIFORM_BLOCK(0, PlaceConstants) { mat4 model; mat4 view; mat4 projection; };
        VARYING(0) out float v_depth;
        void main()
        {
            v_depth = -(view * vec4(i_position, 1.0)).z;
            gl_Position = v_depth > -1000.0 ? projection * view * model * vec4(i_position, 1.0) : vec4(2.0, 2.0, 2.0, 1.0);
        }
        """;

    private const string GreenPixel =
        """
        layout(location = 0) out vec4 o_color;
        void main() { o_color = vec4(0.0, 1.0, 0.0, 1.0); }
        """;

    private const string RedPixel =
        """
        VARYING(0) in float v_depth;
        layout(location = 0) out vec4 o_color;
        void main() { o_color = vec4(1.0, 0.0, min(v_depth, 0.0), 1.0); }
        """;

    [StructLayout(LayoutKind.Sequential)]
    private struct FlatConstants
    {
        public Vector4 Color;
        public Vector4 Offset;
    }

    // The block of the map editor's line shader.
    [StructLayout(LayoutKind.Sequential)]
    private struct LineConstants
    {
        public Matrix View;
        public Matrix Projection;
        public Vector4 Screen;
        public Vector4 Style;
        public Vector4 Short;
        public Vector4 Seam;
    }

    // The block of SkinVertexText.
    [StructLayout(LayoutKind.Sequential)]
    private struct SkinConstants
    {
        public ModelViewProjection Matrices;
        public Vector4 Tint;
        public Vector4 Light;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SkinVertex
    {
        public Vector3 Position;
        public Vector2 Uv;
        public Vector3 Normal;
        public Vector3 Tangent;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PositionUv
    {
        public Vector3 Position;
        public Vector2 Uv;
    }

    private readonly GraphicsDeviceBase _device;
    private readonly IGraphicsFactory _factory;
    private readonly CollectingLogger _logger;
    private readonly Viewport _viewport = new(0, 0, Size, Size);
    private int _failed;
    private ISwapChain _target;

    public Suite(GraphicsDeviceBase device, IGraphicsFactory factory, CollectingLogger logger)
    {
        _device = device;
        _logger = logger;
        _factory = factory;
    }

    public int Run()
    {
        _target = _factory.CreateSwapchain(new SwapChainDescriptor(Size, Size, false, false, SwapEffect.Discard));

        Check("clear fills the colour target", ClearFillsTarget);
        Check("constant updates recorded in a list apply per draw", ConstantUpdatesApplyPerDraw);
        Check("an immediate constant update reaches every recorded draw", ImmediateUpdateReachesEveryDraw);
        Check("indexed draw: 16-bit indices, index offset, vertex offset", () => IndexedDraw(false));
        Check("indexed draw: 32-bit indices, index offset, vertex offset", () => IndexedDraw(true));
        Check("instanced draw: each one reads its own place and colour", InstancedDraw);
        Check("viewport rectangle is measured from the top left", ViewportIsTopLeft);
        Check("scissor clips draws and is measured from the top left", ScissorClipsDraws);
        Check("clears ignore the scissor rectangle", ClearIgnoresScissor);
        Check("blend state mixes source and destination", BlendStateMixes);
        Check("default blend state replaces the destination", DefaultBlendReplaces);
        Check("depth test keeps the nearer surface", DepthTestKeepsNearer);
        Check("clearing depth lets a farther surface draw again", DepthClearReallyClears);
        Check("depth test can be switched off", DepthTestCanBeDisabled);
        Check("several samples: edges are smooth, drawing goes on after reading", SeveralSamples);
        Check("a clear holds until somebody draws there, and forgetting the samples keeps the average", ClearsWaitAndSamplesAreForgotten);
        Check("texture: first data row is sampled at v = 0", TextureOrientation);
        Check("picture files are read with their colours, transparency and orientation", PictureFiles);
        Check("a damaged picture file gives the checkerboard", DamagedPictureFile);
        Check("sampler overrides the texture's addressing", SamplerOverridesAddressing);
        Check("short texture data is rejected instead of read out of bounds", ShortTextureDataRejected);
        Check("pixels come back without waiting for them", PixelsComeBack);
        Check("some rows of a texture can be replaced", SomeRowsOfATexture);
        Check("line shaders: structured buffer, blending", LineShaders);
        Check("shaders for faces with an image: place, repeat, tint and light", SkinShaders);
        Check("shaders that calculate the same place agree about the depth", SamePlaceSameDepth);
        Check("debug shaders: coloured line list", DebugShaders);
        Check("a constant buffer smaller than the shader block is reported", SmallConstantBufferReported);
        Check("a draw without its constant buffer is reported", MissingConstantBufferReported);
        Check("a shader that does not compile throws with the log", BadShaderThrows);
        Check("stages that do not fit together fail at pipeline creation", MismatchedStagesThrow);
        if (_device is ExplicitDevice)
        {
            Check("using what was forgotten is reported", ForgottenReported);
        }

        Check("using a disposed buffer is reported", DisposedBufferReported);
        Check("both viewport blend states leave premultiplied colour", ViewportTargetIsPremultiplied);
        Check("UI renderer composites a viewport image and leaves scene passes intact", UiRendererThenScene);
        Check("resizing the swap chain replaces its targets", SwapChainResize);
        Check("frames are drawn into the window and shown", WindowFrames);
        Check("wireframe draws only the edges", Wireframe);
        Check("mip maps are generated", MipMaps);
        Check("disposing resources empties the device's list", DisposeBalances);
        Check("the device releases what is left at shutdown", DeviceReleasesLeftovers);

        return _failed;
    }

    #region Checks

    private void ClearFillsTarget()
    {
        var list = BeginFrame(new Color4(0.25f, 0.5f, 0.75f, 1f));
        list.Submit();

        var pixels = ReadTarget();
        Expect(pixels, 0, 0, 64, 128, 191, 255, "top left");
        Expect(pixels, 63, 63, 64, 128, 191, 255, "bottom right");
    }

    private void ConstantUpdatesApplyPerDraw()
    {
        using var scene = new FlatScene(_factory, _viewport, null, null, null);
        using var leftHalf = _factory.CreateVertexBuffer(Quad(-1, -1, 0, 1));

        var list = BeginFrame(Blue);
        list.Begin("Two Colours", scene.Pipeline);
        list.SetConstantBuffer(scene.Constants, 0);
        list.SetVertexBuffer(leftHalf);

        list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 1));
        list.Draw(6);

        list.UpdateConstantBuffer(scene.Constants, Flat(0, 1, 0, 1, offsetX: 1));
        list.Draw(6);
        list.End();
        list.Submit();

        var pixels = ReadTarget();
        Expect(pixels, 16, 32, 255, 0, 0, 255, "first draw (left half)");
        Expect(pixels, 48, 32, 0, 255, 0, 255, "second draw (right half)");
    }

    private void ImmediateUpdateReachesEveryDraw()
    {
        // UpdateBuffer happens now, the draws later, so
        // both draws see the last value. It is documented behaviour of the immediate call, checked here so the
        // difference to the recorded call stays visible.
        using var scene = new FlatScene(_factory, _viewport, null, null, null);
        using var leftHalf = _factory.CreateVertexBuffer(Quad(-1, -1, 0, 1));
        using var rightHalf = _factory.CreateVertexBuffer(Quad(0, -1, 1, 1));

        var list = BeginFrame(Blue);
        list.Begin("Immediate", scene.Pipeline);
        list.SetConstantBuffer(scene.Constants, 0);

        scene.Constants.UpdateBuffer(Flat(1, 0, 0, 1));
        list.SetVertexBuffer(leftHalf);
        list.Draw(6);

        scene.Constants.UpdateBuffer(Flat(0, 1, 0, 1));
        list.SetVertexBuffer(rightHalf);
        list.Draw(6);
        list.End();
        list.Submit();

        var pixels = ReadTarget();
        Expect(pixels, 16, 32, 0, 255, 0, 255, "left half shows the last value");
        Expect(pixels, 48, 32, 0, 255, 0, 255, "right half shows the last value");
    }

    private void IndexedDraw(bool wide)
    {
        using var scene = new FlatScene(_factory, _viewport, null, null, null);

        // Vertices 0-3: a quad over the left half. Vertices 4-7: the same quad over the right half.
        var vertices = new[]
        {
            V(-1, -1), V(0, -1), V(0, 1), V(-1, 1),
            V(0, -1), V(1, -1), V(1, 1), V(0, 1)
        };

        // Three indices of padding, then the quad. With vertexOffset 4 the quad's indices 0-3 mean vertices 4-7.
        using var vertexBuffer = _factory.CreateVertexBuffer(vertices);
        using var indexBuffer = wide
            ? _factory.CreateIndexBuffer(new uint[] { 0, 0, 0, 0, 1, 2, 0, 2, 3 })
            : _factory.CreateIndexBuffer(new ushort[] { 0, 0, 0, 0, 1, 2, 0, 2, 3 });

        if (indexBuffer.Is16Bit == wide)
        {
            throw new Exception($"Is16Bit is {indexBuffer.Is16Bit} for {(wide ? "uint" : "ushort")} indices");
        }

        var list = BeginFrame(Blue);
        list.Begin("Indexed", scene.Pipeline);
        list.SetConstantBuffer(scene.Constants, 0);
        list.UpdateConstantBuffer(scene.Constants, Flat(1, 1, 0, 1));
        list.SetVertexBuffer(vertexBuffer);
        list.SetIndexBuffer(indexBuffer);
        list.DrawIndexed(6, 3, 4);
        list.End();
        list.Submit();

        var pixels = ReadTarget();
        Expect(pixels, 16, 32, 0, 0, 255, 255, "left half untouched");
        Expect(pixels, 48, 32, 255, 255, 0, 255, "right half drawn");
    }

    private void InstancedDraw()
    {
        using var vertexShader = _factory.CreateShader(ShaderStage.Vertex, InstancedVertex, VertexType.Unknown, []);
        using var pixelShader = _factory.CreateShader(ShaderStage.Pixel, InstancedPixel, VertexType.Unknown, []);
        using var pipeline = _factory.CreatePipeline(vertexShader, pixelShader, vertexShader.InputLayout, null, null,
            null, _viewport, PrimitiveTopology.TriangleList);
        using var places = _factory.CreateStructuredBuffer();
        var data = new Vector4[]
        {
            new(-1, -1, 0, 0), new(1, 0, 0, 1),
            new(0, 0, 0, 0), new(0, 1, 0, 1),
            new(-1, 0, 0, 0), new(1, 1, 0, 1)
        };
        places.UpdateData(data, data.Length);

        // Only the first two of three.
        var list = BeginFrame(Blue);
        list.Begin("Instanced", pipeline);
        list.SetStructuredBuffer(places, 0);
        list.DrawInstanced(6, 0);
        list.DrawInstanced(6, 2);
        list.End();
        list.Submit();

        var pixels = ReadTarget();
        Expect(pixels, 16, 48, 255, 0, 0, 255, "the first, bottom left");
        Expect(pixels, 48, 16, 0, 255, 0, 255, "the second, top right");
        Expect(pixels, 16, 16, 0, 0, 255, 255, "the third was not asked for");
        Expect(pixels, 48, 48, 0, 0, 255, 255, "nothing there");
    }

    private void ViewportIsTopLeft()
    {
        using var scene = new FlatScene(_factory, _viewport, null, null, null);
        using var everything = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1));

        var list = BeginFrame(Blue);
        list.Begin("Viewport", scene.Pipeline);
        list.SetViewport(new Viewport(0, 0, 32, 32));
        list.SetConstantBuffer(scene.Constants, 0);
        list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 1));
        list.SetVertexBuffer(everything);
        list.Draw(6);
        list.End();
        list.Submit();

        var pixels = ReadTarget();
        Expect(pixels, 16, 16, 255, 0, 0, 255, "top left quadrant drawn");
        Expect(pixels, 16, 48, 0, 0, 255, 255, "bottom left quadrant untouched");
        Expect(pixels, 48, 16, 0, 0, 255, 255, "top right quadrant untouched");
    }

    private void ScissorClipsDraws()
    {
        using var scissored = _factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, true, false, false);
        using var scene = new FlatScene(_factory, _viewport, null, null, scissored);
        using var everything = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1));

        var list = BeginFrame(Blue);
        list.Begin("Scissor", scene.Pipeline);
        list.SetScissorRectangle(new Rectangle(0, 0, 32, 16));
        list.SetConstantBuffer(scene.Constants, 0);
        list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 1));
        list.SetVertexBuffer(everything);
        list.Draw(6);
        list.End();
        list.Submit();

        var pixels = ReadTarget();
        Expect(pixels, 8, 8, 255, 0, 0, 255, "inside the rectangle");
        Expect(pixels, 8, 24, 0, 0, 255, 255, "below the rectangle");
        Expect(pixels, 40, 8, 0, 0, 255, 255, "right of the rectangle");

        // The next pass does not ask for scissoring, so it must not inherit it.
        using var plain = new FlatScene(_factory, _viewport, null, null, null);
        var second = _factory.CreateCommandList();
        second.Begin("No Scissor", plain.Pipeline);
        second.SetConstantBuffer(plain.Constants, 0);
        second.UpdateConstantBuffer(plain.Constants, Flat(0, 1, 0, 1));
        second.SetVertexBuffer(everything);
        second.Draw(6);
        second.End();
        second.Submit();

        Expect(ReadTarget(), 40, 40, 0, 255, 0, 255, "pass without scissor covers everything");
    }

    private void ClearIgnoresScissor()
    {
        using var scissored = _factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, true, false, false);
        using var scene = new FlatScene(_factory, _viewport, null, null, scissored);

        var list = BeginFrame(Blue);
        list.Begin("Scissored Clear", scene.Pipeline);
        list.SetScissorRectangle(new Rectangle(0, 0, 8, 8));
        list.ClearRenderTarget(_target.TextureView, new Color4(0f, 1f, 0f, 1f));
        list.End();
        list.Submit();

        Expect(ReadTarget(), 48, 48, 0, 255, 0, 255, "outside the scissor rectangle");
    }

    private void BlendStateMixes()
    {
        using var alpha = _factory.CreateBlendState(true, Blend.SourceAlpha, Blend.InverseSourceAlpha,
            BlendOperation.Add, Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add);
        using var scene = new FlatScene(_factory, _viewport, alpha, null, null);
        using var everything = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1));

        var list = BeginFrame(Blue);
        list.Begin("Blend", scene.Pipeline);
        list.SetConstantBuffer(scene.Constants, 0);
        list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 0.5f));
        list.SetVertexBuffer(everything);
        list.Draw(6);
        list.End();
        list.Submit();

        Expect(ReadTarget(), 32, 32, 128, 0, 128, 255, "half red over blue");
    }

    private void DefaultBlendReplaces()
    {
        using var scene = new FlatScene(_factory, _viewport, null, null, null);
        using var everything = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1));

        var list = BeginFrame(Blue);
        list.Begin("No Blend", scene.Pipeline);
        list.SetConstantBuffer(scene.Constants, 0);
        list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 0.5f));
        list.SetVertexBuffer(everything);
        list.Draw(6);
        list.End();
        list.Submit();

        Expect(ReadTarget(), 32, 32, 255, 0, 0, 128, "source written as is");
    }

    private void DepthTestKeepsNearer()
    {
        using var scene = new FlatScene(_factory, _viewport, null, null, null);
        using var near = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1, 0.25f));
        using var far = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1, 0.75f));

        var list = BeginFrame(Blue);
        list.Begin("Depth", scene.Pipeline);
        list.SetConstantBuffer(scene.Constants, 0);

        list.UpdateConstantBuffer(scene.Constants, Flat(0, 1, 0, 1));
        list.SetVertexBuffer(near);
        list.Draw(6);

        list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 1));
        list.SetVertexBuffer(far);
        list.Draw(6);
        list.End();
        list.Submit();

        Expect(ReadTarget(), 32, 32, 0, 255, 0, 255, "near surface survives");
    }

    private void DepthClearReallyClears()
    {
        using var scene = new FlatScene(_factory, _viewport, null, null, null);
        using var near = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1, 0.25f));
        using var far = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1, 0.75f));

        var list = BeginFrame(Blue);
        list.Begin("Depth Clear", scene.Pipeline);
        list.SetConstantBuffer(scene.Constants, 0);

        list.UpdateConstantBuffer(scene.Constants, Flat(0, 1, 0, 1));
        list.SetVertexBuffer(near);
        list.Draw(6);

        // Null: the depth buffer of the current target.
        list.ClearDepthStencil(null, 1f, 0);

        list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 1));
        list.SetVertexBuffer(far);
        list.Draw(6);
        list.End();
        list.Submit();

        Expect(ReadTarget(), 32, 32, 255, 0, 0, 255, "far surface drawn after the clear");
    }

    private void DepthTestCanBeDisabled()
    {
        using var noDepth = _factory.CreateDepthStencilState(false, false, ComparisonFunction.Always);
        using var scene = new FlatScene(_factory, _viewport, null, noDepth, null);
        using var near = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1, 0.25f));
        using var far = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1, 0.75f));

        var list = BeginFrame(Blue);
        list.Begin("No Depth", scene.Pipeline);
        list.SetConstantBuffer(scene.Constants, 0);

        list.UpdateConstantBuffer(scene.Constants, Flat(0, 1, 0, 1));
        list.SetVertexBuffer(near);
        list.Draw(6);

        list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 1));
        list.SetVertexBuffer(far);
        list.Draw(6);
        list.End();
        list.Submit();

        Expect(ReadTarget(), 32, 32, 255, 0, 0, 255, "last draw wins");
    }

    private void SeveralSamples()
    {
        using var smooth = _factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, true, false);
        using var test = _factory.CreateDepthStencilState(true, true, ComparisonFunction.Less);
        using var scene = new FlatScene(_factory, _viewport, null, test, smooth);
        // The edges go through the middles of pixels: 32.5 and 16.5 of 64.
        using var near = _factory.CreateVertexBuffer(Quad(-1, -1, 1f / 64, 1, 0.25f));
        using var far = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 31f / 64, 0.75f));
        using var target = _factory.CreateSwapchain(new SwapChainDescriptor(Size, Size, false, false, SwapEffect.Discard, samples: 4));

        var list = _factory.CreateCommandList();
        list.Begin("Near", scene.Pipeline);
        list.SetRenderTarget(target.TextureView, target.DepthStencilView);
        list.ClearRenderTarget(target.TextureView, new Color4(0, 0, 0, 1));
        list.ClearDepthStencil(target.DepthStencilView, 1, 0);
        list.SetConstantBuffer(scene.Constants, 0);
        list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 1));
        list.SetVertexBuffer(near);
        list.Draw(6);
        list.End();
        list.Submit();
        EndFrame();
        var pixels = Read(target);
        Expect(pixels, 10, 32, 255, 0, 0, 255, "covered");
        Expect(pixels, 50, 32, 0, 0, 0, 255, "empty");
        Expect(pixels, 32, 32, 128, 0, 0, 255, "half covered");

        // The samples and their depth are still there: what is behind fills the other half of the pixel.
        list = _factory.CreateCommandList();
        list.Begin("Far", scene.Pipeline);
        list.SetRenderTarget(target.TextureView, target.DepthStencilView);
        list.SetConstantBuffer(scene.Constants, 0);
        list.UpdateConstantBuffer(scene.Constants, Flat(0, 1, 0, 1));
        list.SetVertexBuffer(far);
        list.Draw(6);
        list.End();
        list.Submit();
        EndFrame();
        pixels = Read(target);
        Expect(pixels, 10, 32, 255, 0, 0, 255, "still in front");
        Expect(pixels, 50, 40, 0, 255, 0, 255, "behind");
        Expect(pixels, 32, 40, 128, 128, 0, 255, "one half each");
        Expect(pixels, 50, 16, 0, 128, 0, 255, "half covered from below");
    }

    private void ClearsWaitAndSamplesAreForgotten()
    {
        using var smooth = _factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, true, false);
        using var test = _factory.CreateDepthStencilState(true, true, ComparisonFunction.Less);
        using var scene = new FlatScene(_factory, _viewport, null, test, smooth);
        using var near = _factory.CreateVertexBuffer(Quad(-1, -1, 1f / 64, 1, 0.25f));
        using var target = _factory.CreateSwapchain(new SwapChainDescriptor(Size, Size, false, false, SwapEffect.Discard, samples: 4));
        using var other = _factory.CreateSwapchain(new SwapChainDescriptor(Size, Size, false, false, SwapEffect.Discard));

        // Twice: what was forgotten is cleared again in the second picture.
        for (var i = 0; i < 2; i++)
        {
            var list = _factory.CreateCommandList();
            list.Begin("Clears", scene.Pipeline);
            list.SetRenderTarget(target.TextureView, target.DepthStencilView);
            list.ClearRenderTarget(target.TextureView, new Color4(0, 0, 1, 1));
            list.ClearDepthStencil(target.DepthStencilView, 1, 0);
            list.SetRenderTarget(other.TextureView, other.DepthStencilView);
            list.ClearRenderTarget(other.TextureView, new Color4(0, 1, 0, 1));
            list.SetRenderTarget(target.TextureView, target.DepthStencilView);
            list.SetConstantBuffer(scene.Constants, 0);
            list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 1));
            list.SetVertexBuffer(near);
            list.Draw(6);
            list.Forget(target.TextureView);
            list.Forget(target.DepthStencilView);
            list.End();
            list.Submit();
            EndFrame();
            var pixels = Read(target);
            Expect(pixels, 10, 32, 255, 0, 0, 255, "drawn over the clear");
            Expect(pixels, 50, 32, 0, 0, 255, 255, "cleared before something else was drawn into");
            Expect(pixels, 32, 32, 128, 0, 128, 255, "the average");
            Expect(Read(other), 32, 32, 0, 255, 0, 255, "cleared and never drawn into");
        }
    }

    private void TextureOrientation()
    {
        using var scene = new TexturedScene(_factory, _viewport, 1f);

        var list = BeginFrame(Blue);
        list.Begin("Texture", scene.Pipeline);
        list.SetTexture(scene.Texture.View, 0);
        list.SetSampler(null, 0);
        list.SetVertexBuffer(scene.Vertices);
        list.Draw(6);
        list.End();
        list.Submit();

        // The quad maps v = 0 to the bottom of the target, so the first data row (red, green) is at the bottom.
        var pixels = ReadTarget();
        Expect(pixels, 16, 48, 255, 0, 0, 255, "texel (0,0)");
        Expect(pixels, 48, 48, 0, 255, 0, 255, "texel (1,0)");
        Expect(pixels, 16, 16, 0, 0, 255, 255, "texel (0,1)");
        Expect(pixels, 48, 16, 255, 255, 255, 255, "texel (1,1)");
    }

    private void SamplerOverridesAddressing()
    {
        // UVs run from 0 to 2. The texture itself clamps, so without a sampler everything past 1 repeats the edge
        // texel; a wrapping sampler bound to the same slot must repeat the whole image instead.
        using var scene = new TexturedScene(_factory, _viewport, 2f);
        using var wrap = _factory.CreateSampler(TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.Nearest,
            ComparisonFunction.Never);

        var list = BeginFrame(Blue);
        list.Begin("Clamped", scene.Pipeline);
        list.SetTexture(scene.Texture.View, 0);
        list.SetSampler(null, 0);
        list.SetVertexBuffer(scene.Vertices);
        list.Draw(6);
        list.End();
        list.Submit();

        // (40, 56) is u = 1.25, v = 0.25.
        Expect(ReadTarget(), 40, 56, 0, 255, 0, 255, "clamped: edge texel (1,0)");

        list = BeginFrame(Blue);
        list.Begin("Wrapped", scene.Pipeline);
        list.SetTexture(scene.Texture.View, 0);
        list.SetSampler(wrap, 0);
        list.SetVertexBuffer(scene.Vertices);
        list.Draw(6);
        list.SetSampler(null, 0);
        list.End();
        list.Submit();

        Expect(ReadTarget(), 40, 56, 255, 0, 0, 255, "wrapped: texel (0,0) again");
    }

    private void PictureFiles()
    {
        // Red, green / blue, half transparent white.
        byte[] pixels = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 128];
        WithFile(PngWriter.Write(2, 2, pixels), texture =>
        {
            var read = _device.ReadTexture(texture.View);
            if (texture.Width != 2 || texture.Height != 2 || !read.AsSpan().SequenceEqual(pixels))
            {
                throw new Exception($"expected {string.Join(",", pixels)}, got {string.Join(",", read)}");
            }
        });
    }

    private void DamagedPictureFile()
    {
        var whole = PngWriter.Write(2, 2, new byte[16]);
        foreach (var content in new[] { whole[..40], "not a picture"u8.ToArray(), [] })
        {
            WithFile(content, texture =>
            {
                if (texture.Width != 256)
                {
                    throw new Exception($"expected the 256 pixel checkerboard, got {texture.Width} pixels");
                }
            });
        }
    }

    private void WithFile(byte[] content, Action<ITexture> check)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, content);
            using var texture = _factory.CreateTextureFactory().CreateTextureFromFile(path, false);
            check(texture);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private void ShortTextureDataRejected()
    {
        using var texture = _factory.CreateTextureFactory().CreateTexture(8, 8);
        ExpectThrows<ArgumentException>(() => texture.SetData(Array.Empty<byte>()), "empty array for an 8x8 texture");
        texture.SetData(new byte[8 * 8 * 4]);
    }

    private void PixelsComeBack()
    {
        using var texture = _factory.CreateTextureFactory().CreateTexture(4, 2, Format.R8G8B8A8UNorm, false);
        using var readback = _factory.CreateReadback();
        if (readback.Take(true) != null)
        {
            throw new InvalidOperationException("There are pixels that nobody has asked for.");
        }

        for (var round = 1; round <= 5; round++)
        {
            texture.SetData(Enumerable.Repeat((byte)(round * 20), 4 * 2 * 4).ToArray());
            readback.Ask(texture.View);
            byte[] pixels = null;
            for (var frame = 0; pixels == null && frame < 10; frame++)
            {
                _device.BeginFrame(new Color4(0, 0, 0, 1));
                _device.EndFrame();
                pixels = readback.Take(round == 5);
            }

            if (pixels is not { Length: 32 } || pixels.Any(value => value != round * 20) || readback.IsAsked)
            {
                throw new InvalidOperationException($"Round {round} came back as {(pixels == null ? "nothing" : string.Join(' ', pixels))}.");
            }
        }
    }

    private void SomeRowsOfATexture()
    {
        using var texture = _factory.CreateTextureFactory().CreateTexture(4, 8, Format.R8G8B8A8UNorm, false);
        var pixels = new byte[4 * 8 * 4];
        texture.SetData(pixels);
        Array.Fill(pixels, (byte)200);
        texture.SetRows(pixels, 2, 3);
        ExpectThrows<ArgumentOutOfRangeException>(() => texture.SetRows(pixels, 6, 3), "more rows than there are");
        using var withMipMaps = _factory.CreateTextureFactory().CreateTexture(4, 8, Format.R8G8B8A8UNorm, true);
        ExpectThrows<InvalidOperationException>(() => withMipMaps.SetRows(pixels, 0, 1), "rows of a texture with mipmaps");
        var read = _device.ReadTexture(texture.View);
        for (var row = 0; row < 8; row++)
        {
            if (read[row * 16 + 5] != (row is >= 2 and < 5 ? 200 : 0))
            {
                throw new InvalidOperationException($"Row {row} of the texture has {read[row * 16 + 5]}.");
            }
        }
    }

    private void LineShaders()
    {
        using var vertexShader = _factory.CreateShader(ShaderStage.Vertex, MapShaders.LineVertex, VertexType.Unknown, []);
        using var pixelShader = _factory.CreateShader(ShaderStage.Pixel, MapShaders.LinePixel, VertexType.Unknown, []);
        using var blend = _factory.CreateBlendState(true, Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add,
            Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add);
        using var rasterizer = _factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, false, false);
        using var pipeline = _factory.CreatePipeline(vertexShader, pixelShader, vertexShader.InputLayout, blend, null,
            rasterizer, _viewport, PrimitiveTopology.TriangleList);

        // Half a pixel above the middle, so that its rim covers half a pixel.
        const float height = 1f / Size;

        // One white line, 6 pixels wide, seen by a flat view that looks straight on.
        var settings = new LineConstants
        {
            View = Matrix.Identity, Projection = Matrix.Identity, Screen = new Vector4(Size, Size, 6f, 0f), Style = new Vector4(1f, 0f, 0f, 0f)
        };
        using var constants = _factory.CreateConstantBuffer(settings);
        using var line = _factory.CreateStructuredBuffer();
        line.UpdateData(new[] { new Vector4(-0.5f, height, 0, 0xFFFFFF), new Vector4(0.5f, height, 0, 1f) }, 2);

        var list = BeginFrame(Blue);
        list.Begin("Lines", pipeline);
        list.SetConstantBuffer(constants, 0);
        list.UpdateConstantBuffer(constants, settings);
        list.SetStructuredBuffer(line, 0);
        list.Draw(6);
        list.End();
        list.Submit();

        var pixels = ReadTarget();
        Expect(pixels, 32, 32, 255, 255, 255, 255, "on the line");
        Expect(pixels, 32, 8, 0, 0, 255, 255, "away from the line");
        Expect(pixels, 4, 32, 0, 0, 255, 255, "past the end of the line");

        // The rim of the quad is faded by the shader; with blending it lands between line and background.
        var foundRim = false;
        for (var y = 20; y < 32 && !foundRim; y++)
        {
            var pixel = Pixel(pixels, 32, y);
            foundRim = pixel.R is > 10 and < 245 && pixel.B == 255;
        }

        if (!foundRim)
        {
            throw new Exception("no blended rim found above the line; the edge is not anti-aliased");
        }
    }

    private void SkinShaders()
    {
        using var vertexShader = _factory.CreateShader(ShaderStage.Vertex, SkinVertexText, VertexType.PositionTextureNormalTangent, []);
        using var pixelShader = _factory.CreateShader(ShaderStage.Pixel, SkinPixelText, VertexType.PositionTextureNormalTangent, []);
        using var rasterizer = _factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, false, false);
        using var pipeline = _factory.CreatePipeline(vertexShader, pixelShader, vertexShader.InputLayout, null, null,
            rasterizer, _viewport, PrimitiveTopology.TriangleList);
        using var repeating = _factory.CreateSampler(TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.Nearest, ComparisonFunction.Never);
        using var texture = _factory.CreateTextureFactory().CreateTexture(2, 2, Format.R8G8B8A8UNorm);
        texture.SetData(new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255 });

        // Light only from everywhere: half of it. The tint takes a fifth of the red away.
        var settings = new SkinConstants
        {
            Matrices = new ModelViewProjection(Matrix.Identity, Matrix.Identity, Matrix.Identity),
            Tint = new Vector4(0.8f, 1, 1, 1), Light = new Vector4(0, 0, -1, 0.5f)
        };
        using var constants = _factory.CreateConstantBuffer(settings);

        // As the map editor has it: v grows downwards, so the first row of the image is at the top. It is seen twice across.
        using var vertices = _factory.CreateVertexBuffer(new[]
        {
            Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, -1), Corner(1, 1), Corner(-1, 1)
        });

        var list = BeginFrame(Blue);
        list.Begin("Skins", pipeline);
        list.SetConstantBuffer(constants, 0);
        list.UpdateConstantBuffer(constants, settings);
        list.SetTexture(texture.View, 0);
        list.SetSampler(repeating, 0);
        list.SetVertexBuffer(vertices);
        list.Draw(6);
        list.SetSampler(null, 0);
        list.End();
        list.Submit();

        var pixels = ReadTarget();
        Expect(pixels, 8, 16, 102, 0, 0, 255, "top left: the first texel");
        Expect(pixels, 24, 16, 0, 128, 0, 255, "right of it: the second");
        Expect(pixels, 40, 16, 102, 0, 0, 255, "the first again");
        Expect(pixels, 8, 48, 0, 0, 128, 255, "below: the second row");
        Expect(pixels, 24, 48, 102, 128, 128, 255, "white in the colour of the tint");
        return;

        static SkinVertex Corner(float x, float y)
        {
            return new SkinVertex { Position = new Vector3(x, y, 0), Uv = new Vector2(x + 1, (1 - y) / 2), Normal = new Vector3(0, 0, 1) };
        }
    }

    private void SamePlaceSameDepth()
    {
        using var firstVertex = _factory.CreateShader(ShaderStage.Vertex, PlaceAndMoreVertex, VertexType.Position, []);
        using var firstPixel = _factory.CreateShader(ShaderStage.Pixel, RedPixel, VertexType.Position, []);
        using var secondVertex = _factory.CreateShader(ShaderStage.Vertex, PlaceVertex, VertexType.Position, []);
        using var secondPixel = _factory.CreateShader(ShaderStage.Pixel, GreenPixel, VertexType.Position, []);
        using var rasterizer = _factory.CreateRasterizerState(CullMode.None, FillMode.Solid, true, false, false, false);
        using var depth = _factory.CreateDepthStencilState(true, true, ComparisonFunction.LessEqual);
        using var first = _factory.CreatePipeline(firstVertex, firstPixel, firstVertex.InputLayout, null, depth, rasterizer, _viewport, PrimitiveTopology.TriangleList);
        using var second = _factory.CreatePipeline(secondVertex, secondPixel, secondVertex.InputLayout, null, depth, rasterizer, _viewport, PrimitiveTopology.TriangleList);

        // Walls far away from the origin, seen at an angle: there the last digits matter.
        for (var i = 0; i < 12; i++)
        {
            var wall = new Vector3(-170.3f + i * 31.7f, 90.1f - i * 17.3f, -7.1f);
            var eye = wall + new Vector3(1.3f + i * 0.21f, 0.7f, 4.1f);
            var place = new ModelViewProjection(Matrix.Identity, Matrix.LookAtRH(eye, wall, Vector3.UnitY), Matrix.PerspectiveFovRH(0.9f, 1, 0.05f, 1000));
            using var constants = _factory.CreateConstantBuffer(place);
            using var vertices = _factory.CreateVertexBuffer(Quad(wall.X - 40, wall.Y - 40, wall.X + 40, wall.Y + 40, wall.Z));
            var list = BeginFrame(Blue);
            foreach (var pipeline in new[] { first, second })
            {
                list.Begin("Same place", pipeline);
                list.SetConstantBuffer(constants, 0);
                list.UpdateConstantBuffer(constants, place);
                list.SetVertexBuffer(vertices);
                list.Draw(6);
                list.End();
            }

            list.Submit();
            var pixels = ReadTarget();
            for (var at = 0; at < Size * Size; at++)
            {
                Expect(pixels, at % Size, at / Size, 0, 255, 0, 255, $"wall {i}: the second one covers all of the first");
            }
        }
    }

    private void DebugShaders()
    {
        using var vertexShader = _factory.CreateShaderFromFile(ShaderStage.Vertex, "debug.vert",
            VertexType.PositionColor, []);
        using var pixelShader = _factory.CreateShaderFromFile(ShaderStage.Pixel, "debug.frag",
            VertexType.PositionColor, []);
        using var pipeline = _factory.CreatePipeline(vertexShader, pixelShader, vertexShader.InputLayout, null, null,
            null, _viewport, PrimitiveTopology.LineList);

        var worldView = new ModelViewProjection(Matrix.Identity, Matrix.Identity, Matrix.Identity);
        using var constants = _factory.CreateConstantBuffer(worldView);

        // The centre of pixel row 20, in clip space.
        const float y = 1f - 20.5f * 2f / Size;
        var yellow = new Vector4(1, 1, 0, 1);
        using var vertices = _factory.CreateVertexBuffer(new[]
        {
            new PositionColorVertex(new Vector3(-1, y, 0), yellow),
            new PositionColorVertex(new Vector3(1, y, 0), yellow)
        });

        var list = BeginFrame(Blue);
        list.Begin("Debug", pipeline);
        list.SetConstantBuffer(constants, 0);
        list.UpdateConstantBuffer(constants, worldView);
        list.SetVertexBuffer(vertices);
        list.Draw(2);
        list.End();
        list.Submit();

        var pixels = ReadTarget();
        Expect(pixels, 32, 20, 255, 255, 0, 255, "on the line");
        Expect(pixels, 32, 40, 0, 0, 255, 255, "away from the line");
    }

    private void SmallConstantBufferReported()
    {
        using var scene = new FlatScene(_factory, _viewport, null, null, null);
        using var tooSmall = _factory.CreateConstantBuffer(new Vector4(1, 0, 0, 1));
        using var everything = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1));

        var list = BeginFrame(Blue);
        list.Begin("Too Small", scene.Pipeline);
        list.SetConstantBuffer(tooSmall, 0);
        list.SetVertexBuffer(everything);
        list.Draw(6);
        list.End();

        var exception = ExpectThrows<EngineApiException>(list.Submit, "16 bytes bound to a 32 byte block");
        if (!exception.Message.Contains("FlatConstants") || !exception.Message.Contains("32"))
        {
            throw new Exception($"message does not name the block and its size: {exception.Message}");
        }

        EndFrame();
    }

    private void MissingConstantBufferReported()
    {
        using var scene = new FlatScene(_factory, _viewport, null, null, null);
        using var everything = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1));

        var list = BeginFrame(Blue);
        list.Begin("Missing", scene.Pipeline);
        list.SetVertexBuffer(everything);
        list.Draw(6);
        list.End();

        ExpectThrows<EngineApiException>(list.Submit, "draw without a constant buffer");
        EndFrame();
    }

    private void BadShaderThrows()
    {
        var before = _device.LiveResourceCount;
        var exception = ExpectThrows<EngineApiException>(
            () => _factory.CreateShader(ShaderStage.Pixel, "void main() { this is not glsl; }", VertexType.Unknown, []),
            "invalid GLSL");

        if (exception.Message.Length < 40)
        {
            throw new Exception($"message carries no compiler log: {exception.Message}");
        }

        if (_device.LiveResourceCount != before)
        {
            throw new Exception("the failed shader left a resource behind");
        }
    }

    private void MismatchedStagesThrow()
    {
        var before = _device.LiveResourceCount;

        using (var vertexShader = _factory.CreateShader(ShaderStage.Vertex,
                   "VARYING(0) out vec3 link; void main() { link = vec3(1.0); gl_Position = vec4(0.0); }", VertexType.Unknown,
                   []))
        using (var pixelShader = _factory.CreateShader(ShaderStage.Pixel,
                   "VARYING(0) in vec4 link; layout(location = 0) out vec4 o_color; void main() { o_color = link; }", VertexType.Unknown, []))
        {
            ExpectThrows<EngineApiException>(
                () => _factory.CreatePipeline(vertexShader, pixelShader, vertexShader.InputLayout, null, null, null,
                    _viewport, PrimitiveTopology.TriangleList), "vec3 output feeding a vec4 input");
        }

        if (_device.LiveResourceCount != before)
        {
            throw new Exception("the failed pipeline left a resource behind");
        }
    }

    // OpenGL cannot be told to forget, so there nothing is lost.
    private void ForgottenReported()
    {
        using var scene = new FlatScene(_factory, _viewport, null, null, null);
        using var vertices = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1));
        using var target = _factory.CreateSwapchain(new SwapChainDescriptor(Size, Size, false, false, SwapEffect.Discard));
        Draw(true, true);
        ExpectThrows<EngineApiException>(() => Draw(false, false), "drawing over what was forgotten");
        Draw(true, false);
        Draw(false, false);
        Expect(Read(target), 32, 32, 255, 0, 0, 255, "cleared again");

        void Draw(bool isCleared, bool isForgotten)
        {
            var list = _factory.CreateCommandList();
            list.Begin("Forgotten", scene.Pipeline);
            list.SetRenderTarget(target.TextureView, null);
            if (isCleared)
            {
                list.ClearRenderTarget(target.TextureView, Blue);
            }

            list.SetConstantBuffer(scene.Constants, 0);
            list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 1));
            list.SetVertexBuffer(vertices);
            list.Draw(6);
            if (isForgotten)
            {
                list.Forget(target.TextureView);
            }

            list.End();
            try
            {
                list.Submit();
            }
            finally
            {
                EndFrame();
            }
        }
    }

    private void DisposedBufferReported()
    {
        using var scene = new FlatScene(_factory, _viewport, null, null, null);
        var vertices = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1));

        var list = BeginFrame(Blue);
        list.Begin("Disposed", scene.Pipeline);
        list.SetConstantBuffer(scene.Constants, 0);
        list.SetVertexBuffer(vertices);
        list.Draw(6);
        list.End();

        vertices.Dispose();
        vertices.Dispose();

        ExpectThrows<ObjectDisposedException>(list.Submit, "submitting a list that uses a disposed buffer");
        EndFrame();
    }

    private void ViewportTargetIsPremultiplied()
    {
        // The two blend states the renderers use, each drawing half-transparent red into an empty target. Both
        // must leave colour-times-alpha behind, which is what the UI renderer expects to find.
        using var overwrite = _factory.CreateBlendState(true, Blend.SourceAlpha, Blend.Zero, BlendOperation.Add,
            Blend.One, Blend.Zero, BlendOperation.Add);
        using var over = _factory.CreateBlendState(true, Blend.SourceAlpha, Blend.InverseSourceAlpha,
            BlendOperation.Add, Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add);
        using var everything = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1));

        foreach (var (blend, name) in new[] { (overwrite, "opaque geometry"), (over, "translucent geometry") })
        {
            using var scene = new FlatScene(_factory, _viewport, blend, null, null);

            var list = BeginFrame(new Color4(0f, 0f, 0f, 0f));
            list.Begin(name, scene.Pipeline);
            list.SetConstantBuffer(scene.Constants, 0);
            list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 0.5f));
            list.SetVertexBuffer(everything);
            list.Draw(6);
            list.End();
            list.Submit();

            Expect(ReadTarget(), 32, 32, 128, 0, 0, 128, name);
        }
    }

    private void UiRendererThenScene()
    {
        // The viewport: half-transparent red over nothing.
        using var overwrite = _factory.CreateBlendState(true, Blend.SourceAlpha, Blend.Zero, BlendOperation.Add,
            Blend.One, Blend.Zero, BlendOperation.Add);
        using var everything = _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1));

        using (var scene = new FlatScene(_factory, _viewport, overwrite, null, null))
        {
            var list = BeginFrame(new Color4(0f, 0f, 0f, 0f));
            list.Begin("Viewport Content", scene.Pipeline);
            list.SetConstantBuffer(scene.Constants, 0);
            list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 0.5f));
            list.SetVertexBuffer(everything);
            list.Draw(6);
            list.End();
            list.Submit();
        }

        // A second target stands in for the window: blue, with the UI drawn on top.
        using var windowTarget =
            _factory.CreateSwapchain(new SwapChainDescriptor(Size, Size, false, false, SwapEffect.Discard));

        var toWindow = _factory.CreateCommandList();
        toWindow.SetRenderTarget(windowTarget.TextureView, windowTarget.DepthStencilView);
        toWindow.ClearRenderTarget(windowTarget.TextureView, Blue);
        toWindow.Submit();

        var window = new StubWindow(Size, Size);
        var puppet = new ImGuiPuppet(_logger, new StubConfiguration(), _device, _factory, new WindowCapture());
        puppet.SetPossessed(window);
        puppet.OnLoad();
        unsafe
        {
            // Keeps ImGui from leaving an imgui.ini in the current folder.
            ImGui.GetIO().NativePtr->IniFilename = null;
        }

        // One borderless ImGui window that shows the viewport image over the bottom half only.
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(0, 0));
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(Size, Size));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, System.Numerics.Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.Begin("Smoke", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground);
        ImGui.SetCursorPos(new System.Numerics.Vector2(0, Size / 2));
        ImGui.Image(_target.TextureView.Id, new System.Numerics.Vector2(Size, Size / 2));
        ImGui.End();
        ImGui.PopStyleVar(2);

        puppet.PreRender(1.0 / 60.0);
        _device.ThrowOnError("UI renderer");

        var composited = Read(windowTarget);
        Expect(composited, 32, 16, 0, 0, 255, 255, "above the image: untouched window");
        Expect(composited, 32, 48, 128, 0, 128, 255, "viewport image blended over the window");

        // The UI renderer leaves blending on and off again, scissoring, its own program and vertex array. A scene
        // pass that follows must look exactly as it does on its own.
        ConstantUpdatesApplyPerDraw();
        DepthTestKeepsNearer();

        puppet.Dispose();
    }

    private void SwapChainResize()
    {
        var oldColor = _target.TextureView;

        _target.Modify(new SwapChainDescriptor(128, 32, false, false, SwapEffect.Discard));

        if (_target.TextureView.Width != 128 || _target.TextureView.Height != 32 ||
            _target.DepthStencilView.Width != 128)
        {
            throw new Exception("views do not report the new size");
        }

        var stale = _factory.CreateCommandList();
        stale.SetRenderTarget(oldColor, null);
        stale.ClearRenderTarget(oldColor, Blue);
        ExpectThrows<ObjectDisposedException>(stale.Submit, "rendering into the replaced colour view");

        var list = _factory.CreateCommandList();
        list.SetRenderTarget(_target.TextureView, _target.DepthStencilView);
        list.ClearRenderTarget(_target.TextureView, new Color4(1f, 0f, 0f, 1f));
        list.Submit();

        var pixels = ReadTarget();
        if (pixels.Length != 128 * 32 * 4 || pixels[(31 * 128 + 127) * 4] != 255)
        {
            throw new Exception("the resized target was not cleared to red");
        }

        _target.Modify(new SwapChainDescriptor(Size, Size, false, false, SwapEffect.Discard));
        EndFrame();
    }

    private void WindowFrames()
    {
        // More frames than the device keeps in flight, so every per-frame object gets reused.
        using var scene = new FlatScene(_factory, _viewport, null, null, null);
        using var leftHalf = _factory.CreateVertexBuffer(Quad(-1, -1, 0, 1));
        var toWindow = _factory.CreateCommandList();

        for (var frame = 0; frame < 8; frame++)
        {
            BeginFrame(Blue).Submit();

            _device.BeginFrame(new Color4(0f, 1f, 0f, 1f));

            toWindow.Clear();
            toWindow.SetRenderTarget(null, null);
            toWindow.Begin("Window", scene.Pipeline);
            toWindow.SetConstantBuffer(scene.Constants, 0);
            toWindow.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 1));
            toWindow.SetVertexBuffer(leftHalf);
            toWindow.Draw(6);
            toWindow.End();
            toWindow.Submit();

            if (frame == 7 && _device.BackBuffer is { } backBuffer)
            {
                // Window images are often stored blue first, so only green, which is in the middle either way, and
                // the difference between the halves are compared. The viewport covers the top left 64x64 pixels.
                var pixels = _device.ReadTexture(backBuffer);
                int GreenAt(int x, int y) => pixels[(y * backBuffer.Width + x) * 4 + 1];

                if (GreenAt(8, 8) != 0 || GreenAt(48, 8) != 255)
                {
                    throw new Exception(
                        $"window image: green is {GreenAt(8, 8)} where red was drawn and {GreenAt(48, 8)} where only the clear is");
                }
            }

            _device.EndFrame();
            _device.ThrowOnError("window frame");
        }

        Expect(ReadTarget(), 8, 8, 0, 0, 255, 255, "the off-screen target kept its own contents");
    }

    private void Wireframe()
    {
        using var wire = _factory.CreateRasterizerState(CullMode.None, FillMode.Wireframe, true, false, false, false);
        using var scene = new FlatScene(_factory, _viewport, null, null, wire);
        using var triangle = _factory.CreateVertexBuffer(new[] { V(-0.9f, -0.9f), V(0.9f, -0.9f), V(0f, 0.9f) });

        var list = BeginFrame(Blue);
        list.Begin("Wireframe", scene.Pipeline);
        list.SetConstantBuffer(scene.Constants, 0);
        list.UpdateConstantBuffer(scene.Constants, Flat(1, 0, 0, 1));
        list.SetVertexBuffer(triangle);
        list.Draw(3);
        list.End();
        list.Submit();

        var pixels = ReadTarget();
        Expect(pixels, 32, 40, 0, 0, 255, 255, "inside the triangle");

        var bottomEdge = false;
        for (var y = 56; y < 64; y++)
        {
            bottomEdge |= Pixel(pixels, 32, y).R == 255;
        }

        if (!bottomEdge)
        {
            throw new Exception("the bottom edge of the triangle was not drawn");
        }
    }

    private void MipMaps()
    {
        // A fine black and white checkerboard drawn very small: sampled from the full image a pixel is black or
        // white, from the mip chain it is grey.
        const int size = 256;
        var pixels = new byte[size * size * 4];
        for (var i = 0; i < size * size; i++)
        {
            var shade = (i % size + i / size) % 2 == 0 ? (byte)255 : (byte)0;
            pixels[i * 4] = pixels[i * 4 + 1] = pixels[i * 4 + 2] = shade;
            pixels[i * 4 + 3] = 255;
        }

        using var texture = _factory.CreateTextureFactory().CreateTexture(size, size, Format.R8G8B8A8UNorm);
        texture.SetData(pixels);

        using var sampler = _factory.CreateSampler(TextureAddressMode.Clamp, TextureAddressMode.Clamp,
            Filter.Anisotropic, ComparisonFunction.Never);
        using var scene = new TexturedScene(_factory, _viewport, 1f);

        var list = BeginFrame(Blue);
        list.Begin("Mip Maps", scene.Pipeline);
        list.SetTexture(texture.View, 0);
        list.SetSampler(sampler, 0);
        list.SetVertexBuffer(scene.Vertices);
        list.Draw(6);
        list.SetSampler(null, 0);
        list.End();
        list.Submit();

        var pixel = Pixel(ReadTarget(), 32, 32);
        if (pixel.R is < 110 or > 145)
        {
            throw new Exception($"expected mid grey from the mip chain, got {pixel}");
        }
    }

    private void DisposeBalances()
    {
        var before = _device.LiveResourceCount;

        var textures = _factory.CreateTextureFactory();
        var texture = textures.CreateTexture(4, 4, Format.R8G8B8A8UNorm);
        var target = textures.CreateRenderTarget(4, 4, Format.R16G16B16A16Float);
        var swapChain = _factory.CreateSwapchain(new SwapChainDescriptor(16, 16, false, false, SwapEffect.Discard));
        var sampler = _factory.CreateSampler(TextureAddressMode.Clamp, TextureAddressMode.Clamp, Filter.Linear,
            ComparisonFunction.Never);
        var structured = _factory.CreateStructuredBuffer();
        var scene = new FlatScene(_factory, _viewport, null, null, null);

        if (_device.LiveResourceCount <= before)
        {
            throw new Exception("creating resources did not register them");
        }

        texture.Dispose();
        target.Dispose();
        swapChain.Dispose();
        sampler.Dispose();
        structured.Dispose();
        scene.Dispose();

        if (_device.LiveResourceCount != before)
        {
            throw new Exception($"{_device.LiveResourceCount - before} resource(s) still registered after Dispose");
        }
    }

    private void DeviceReleasesLeftovers()
    {
        _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1));
        _factory.CreateTextureFactory().CreateTexture(4, 4);

        _device.Dispose();

        if (_device.LiveResourceCount != 0)
        {
            throw new Exception($"{_device.LiveResourceCount} resource(s) survived the device");
        }

        ExpectThrows<ObjectDisposedException>(() => _factory.CreateVertexBuffer(Quad(-1, -1, 1, 1)),
            "creating a resource on a disposed device");
    }

    #endregion

    #region Helpers

    private void Check(string name, Action check)
    {
        _logger.Lines.Clear();
        _device.DiscardStaleErrors();

        try
        {
            check();
            _device.ThrowOnError("after the check");
            Console.WriteLine($"  ok    {name}");
        }
        catch (Exception exception)
        {
            _failed++;
            Console.WriteLine($"  FAIL  {name}");
            Console.WriteLine($"        {exception.GetType().Name}: {exception.Message}");

            if (_logger.Echo)
            {
                Console.WriteLine(exception.StackTrace);
            }

            foreach (var line in _logger.Lines)
            {
                Console.WriteLine($"        {line}");
            }

            try
            {
                EndFrame();
            }
            catch
            {
                // The device may already be gone in the last checks.
            }
        }
    }

    /// <summary>
    ///     Records "draw into the off-screen target and clear it".
    /// </summary>
    private ICommandList BeginFrame(Color4 clearColor)
    {
        var list = _factory.CreateCommandList();
        list.Begin("Begin Frame", null);
        list.SetRenderTarget(_target.TextureView, _target.DepthStencilView);
        list.ClearRenderTarget(_target.TextureView, clearColor);
        list.ClearDepthStencil(_target.DepthStencilView, 1f, 0);
        list.End();
        return list;
    }

    private void EndFrame()
    {
        var list = _factory.CreateCommandList();
        list.SetRenderTarget(null, null);
        list.Submit();
    }

    /// <summary>
    ///     Copies the colour target back from the GPU, bottom row first.
    /// </summary>
    private byte[] ReadTarget()
    {
        return Read(_target);
    }

    private byte[] Read(ISwapChain swapChain)
    {
        var view = swapChain.TextureView;
        var pixels = _device.ReadTexture(view);

        if (_device.IsTextureOriginBottomLeft)
        {
            return pixels;
        }

        // The checks expect the bottom row first, which is how OpenGL stores a render target. Everything else
        // starts at the top.
        var stride = view.Width * 4;
        var flipped = new byte[pixels.Length];
        for (var row = 0; row < view.Height; row++)
        {
            Array.Copy(pixels, row * stride, flipped, (view.Height - 1 - row) * stride, stride);
        }

        return flipped;
    }

    private static (byte R, byte G, byte B, byte A) Pixel(byte[] pixels, int x, int yFromTop)
    {
        var index = ((Size - 1 - yFromTop) * Size + x) * 4;
        return (pixels[index], pixels[index + 1], pixels[index + 2], pixels[index + 3]);
    }

    private static void Expect(byte[] pixels, int x, int yFromTop, int r, int g, int b, int a, string what)
    {
        const int tolerance = 2;
        var pixel = Pixel(pixels, x, yFromTop);

        if (Math.Abs(pixel.R - r) > tolerance || Math.Abs(pixel.G - g) > tolerance ||
            Math.Abs(pixel.B - b) > tolerance || Math.Abs(pixel.A - a) > tolerance)
        {
            throw new Exception($"{what}: pixel ({x}, {yFromTop}) is {pixel}, expected ({r}, {g}, {b}, {a})");
        }
    }

    private static T ExpectThrows<T>(Action action, string what) where T : Exception
    {
        try
        {
            action();
        }
        catch (T expected)
        {
            return expected;
        }

        throw new Exception($"{what}: expected {typeof(T).Name}, nothing was thrown");
    }

    private static PositionVertex V(float x, float y, float z = 0f)
    {
        return new PositionVertex(new Vector3(x, y, z));
    }

    /// <summary>
    ///     Two counter-clockwise triangles covering a rectangle in clip space (x right, y up, -1..1).
    /// </summary>
    private static PositionVertex[] Quad(float x0, float y0, float x1, float y1, float z = 0f)
    {
        return
        [
            V(x0, y0, z), V(x1, y0, z), V(x1, y1, z),
            V(x0, y0, z), V(x1, y1, z), V(x0, y1, z)
        ];
    }

    private static FlatConstants Flat(float r, float g, float b, float a, float offsetX = 0f)
    {
        return new FlatConstants
        {
            Color = new Vector4(r, g, b, a),
            Offset = new Vector4(offsetX, 0, 0, 0)
        };
    }

    /// <summary>
    ///     A pipeline that paints one colour, with the state objects a check wants to exercise.
    /// </summary>
    private sealed class FlatScene : IDisposable
    {
        private readonly Shader _pixelShader;
        private readonly Shader _vertexShader;

        public FlatScene(IGraphicsFactory factory, Viewport viewport, IBlendState blend, IDepthStencilState depth,
            IRasterizerState rasterizer)
        {
            _vertexShader = factory.CreateShader(ShaderStage.Vertex, FlatVertex, VertexType.Position, []);
            _pixelShader = factory.CreateShader(ShaderStage.Pixel, FlatPixel, VertexType.Position, []);
            Pipeline = factory.CreatePipeline(_vertexShader, _pixelShader, _vertexShader.InputLayout, blend, depth,
                rasterizer, viewport, PrimitiveTopology.TriangleList);
            Constants = factory.CreateConstantBuffer(new FlatConstants());
        }

        public IPipeline Pipeline
        {
            get;
        }

        public IConstantBuffer Constants
        {
            get;
        }

        public void Dispose()
        {
            Pipeline.Dispose();
            Constants.Dispose();
            _vertexShader.Dispose();
            _pixelShader.Dispose();
        }
    }

    /// <summary>
    ///     A full-target quad showing a 2x2 texture: red and green in the first data row, blue and white in the
    ///     second.
    /// </summary>
    private sealed class TexturedScene : IDisposable
    {
        private readonly Shader _pixelShader;
        private readonly Shader _vertexShader;

        public TexturedScene(IGraphicsFactory factory, Viewport viewport, float uvScale)
        {
            _vertexShader = factory.CreateShader(ShaderStage.Vertex, TexturedVertex, VertexType.PositionTexture, []);
            _pixelShader = factory.CreateShader(ShaderStage.Pixel, TexturedPixel, VertexType.PositionTexture, []);
            Pipeline = factory.CreatePipeline(_vertexShader, _pixelShader, _vertexShader.InputLayout, null, null,
                null, viewport, PrimitiveTopology.TriangleList);

            Texture = factory.CreateTextureFactory().CreateTexture(2, 2);
            Texture.SetData(new byte[]
            {
                255, 0, 0, 255, 0, 255, 0, 255,
                0, 0, 255, 255, 255, 255, 255, 255
            });

            Vertices = factory.CreateVertexBuffer(Array.ConvertAll(Quad(-1, -1, 1, 1), vertex => new PositionUv
            {
                Position = vertex.Position,
                Uv = new Vector2((vertex.Position.X + 1f) / 2f * uvScale, (vertex.Position.Y + 1f) / 2f * uvScale)
            }));
        }

        public IPipeline Pipeline
        {
            get;
        }

        public ITexture Texture
        {
            get;
        }

        public IVertexBuffer Vertices
        {
            get;
        }

        public void Dispose()
        {
            Pipeline.Dispose();
            Texture.Dispose();
            Vertices.Dispose();
            _vertexShader.Dispose();
            _pixelShader.Dispose();
        }
    }

    #endregion
}
