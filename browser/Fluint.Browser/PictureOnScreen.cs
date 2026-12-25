//
// PictureOnScreen.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Browser;

/// <summary>Fills the window with a picture. In the editor the panels do that.</summary>
internal sealed class PictureOnScreen
{
    private const string Vertex =
        """
        VARYING(0) out vec2 v_uv;

        void main()
        {
            v_uv = vec2(float((VERTEX_ID << 1) & 2), float(VERTEX_ID & 2));
            gl_Position = vec4(v_uv * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    private const string Pixel =
        """
        TEXTURE_2D(0, u_picture);
        VARYING(0) in vec2 v_uv;
        layout(location = 0) out vec4 out_color;

        void main()
        {
            out_color = vec4(texture(u_picture, v_uv).rgb, 1.0);
        }
        """;

    private readonly ICommandList _commands;
    private readonly IPipeline _pipeline;
    private readonly ISampler _sampler;

    public PictureOnScreen(IGraphicsFactory factory)
    {
        var vertex = factory.CreateShader(ShaderStage.Vertex, Vertex, VertexType.Unknown, []);
        var pixel = factory.CreateShader(ShaderStage.Pixel, Pixel, VertexType.Unknown, []);
        _pipeline = factory.CreatePipeline(vertex, pixel, vertex.InputLayout, null, factory.CreateDepthStencilState(false, false, ComparisonFunction.Always), null,
            new Viewport(0, 0, 1, 1), PrimitiveTopology.TriangleList);
        _sampler = factory.CreateSampler(TextureAddressMode.Clamp, TextureAddressMode.Clamp, Filter.Nearest, ComparisonFunction.Never);
        _commands = factory.CreateCommandList();
    }

    public void Show(TextureView picture, Vector2 size)
    {
        _commands.Clear();
        _commands.Begin("Page", _pipeline);
        _commands.SetRenderTarget(null, null);
        _commands.SetViewport(new Viewport(0, 0, (int)MathF.Round(size.X), (int)MathF.Round(size.Y)));
        _commands.SetSampler(_sampler, 0);
        _commands.SetTexture(picture, 0);
        _commands.Draw(3);
        _commands.End();
        _commands.Submit();
    }
}
