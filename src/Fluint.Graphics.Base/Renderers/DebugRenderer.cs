// 
// DebugRenderer.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using System;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Graphics.Debug;
using Fluint.Layer.Graphics.Renderers;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Renderers;

/// <summary>
///     Draws whatever was last handed to <see cref="IDebugServer.DrawVertices" /> as one-pixel line segments.
/// </summary>
public class DebugRenderer : IDebugRenderer
{
    private readonly IGraphicsFactory _graphicsFactory;
    private readonly IDebugServer _server;
    private IBlendState _blendState;
    private ICommandList _commandList;
    private Shader _fragmentShader;

    // Set from whichever thread calls the debug server, read on the render thread.
    private volatile bool _needsUpdate = true;
    private IPipeline _pipeline;
    private IVertexBuffer _vertexBuffer;
    private int _vertexCount;
    private Shader _vertexShader;
    private IConstantBuffer _worldViewBuffer;

    public DebugRenderer(IDebugServer server, IGraphicsFactory graphicsFactory)
    {
        _server = server;
        _server.OnVertexChanged += ServerOnOnVertexChanged;

        _graphicsFactory = graphicsFactory;
    }

    public ModelViewProjection WorldView
    {
        get;
        set;
    }

    public Viewport Viewport
    {
        get;
        set;
    }

    public void Start()
    {
        _commandList = _graphicsFactory.CreateCommandList();

        // The shader's constant block is exactly a ModelViewProjection, and its inputs are exactly a
        // PositionColorVertex. Both halves of that sentence have to stay true together.
        _vertexShader = _graphicsFactory.CreateShaderFromFile(ShaderStage.Vertex, "debug.vert",
            VertexType.PositionColor, []);
        _fragmentShader = _graphicsFactory.CreateShaderFromFile(ShaderStage.Pixel, "debug.frag",
            VertexType.PositionColor, []);

        // Overwrite, with the colour multiplied by its alpha as it is written: the same rule MeshRenderer
        // follows for a viewport target.
        _blendState = _graphicsFactory.CreateBlendState(true,
            Blend.SourceAlpha, Blend.Zero, BlendOperation.Add,
            Blend.One, Blend.Zero, BlendOperation.Add);

        _pipeline = _graphicsFactory.CreatePipeline(
            _vertexShader,
            _fragmentShader,
            _vertexShader.InputLayout,
            _blendState, null, null,
            Viewport,
            PrimitiveTopology.LineList);

        _worldViewBuffer = _graphicsFactory.CreateConstantBuffer(WorldView);
        _vertexBuffer = _graphicsFactory.CreateVertexBuffer(Array.Empty<PositionColorVertex>());
    }

    public void PreRender()
    {
        if (_needsUpdate)
        {
            _needsUpdate = false;

            var vertices = _server.Vertices;
            _vertexCount = vertices.Length;
            _vertexBuffer.Initialize(vertices);
        }

        _pipeline.Viewport = Viewport;

        _commandList.Clear();

        if (_vertexCount == 0)
        {
            return;
        }

        _commandList.Begin("Debug", _pipeline);
        _commandList.SetConstantBuffer(_worldViewBuffer, 0);
        _commandList.UpdateConstantBuffer(_worldViewBuffer, WorldView);
        _commandList.SetVertexBuffer(_vertexBuffer);
        _commandList.Draw(_vertexCount);
        _commandList.End();
    }

    public void Render()
    {
        _commandList.Submit();
    }

    public void PostRender()
    {
    }

    public void Dispose()
    {
        _server.OnVertexChanged -= ServerOnOnVertexChanged;

        _pipeline?.Dispose();
        _vertexShader?.Dispose();
        _fragmentShader?.Dispose();
        _worldViewBuffer?.Dispose();
        _vertexBuffer?.Dispose();
        _blendState?.Dispose();
    }

    private void ServerOnOnVertexChanged(object sender, EventArgs e)
    {
        _needsUpdate = true;
    }
}
