//
// LineRenderer.cs
//
// Copyright (C) 2023 Yaman Alhalabi

using System.Runtime.InteropServices;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Graphics.Renderers;
using Fluint.Layer.Mathematics;
using System.Linq;

namespace Fluint.Graphics.Base.Renderers;

public abstract class LineRenderer : ILineRenderer
{
    protected const int MaxVertices = 65536;

    // Small UBO — just transforms and viewport, no vertex array
    [StructLayout(LayoutKind.Sequential)]
    private struct LineUboData
    {
        public ModelViewProjection WorldView;
        public Vector2 Resolution;
        public Vector2 AntiAliasRadius;
    }

    // C#-side data container used by subclasses
    protected struct LineShaderBufferObject
    {
        public ModelViewProjection WorldView;
        public Vector2 Resolution;
        public Vector2 AntiAliasRadius;
        public PositionWidthColorVertex[] Vertex;

        public LineShaderBufferObject(ModelViewProjection worldView, Vector2 resolution, Vector2 antiAliasRadius, PositionWidthColorVertex[] vertex)
        {
            WorldView = worldView;
            Resolution = resolution;
            AntiAliasRadius = antiAliasRadius;
            Vertex = vertex;
        }
    }

    protected ICommandList CommandList;
    protected int VertexCount;

    private readonly string _passName = "Lines";
    private readonly IGraphicsFactory _graphicsFactory;
    private IPipeline _pipeline;
    private IConstantBuffer _uboBuffer;
    private IBufferTexture _bufferTexture;
    private Shader _fragmentShader;
    private Shader _vertexShader;

    protected LineShaderBufferObject BufferObject;

    protected LineRenderer(IGraphicsFactory graphicsFactory)
    {
        _graphicsFactory = graphicsFactory;
        BufferObject = new LineShaderBufferObject(WorldView, Vector2.Zero, new Vector2(2, 2), new PositionWidthColorVertex[MaxVertices]);
    }

    protected LineRenderer(IGraphicsFactory graphicsFactory, string passName)
    {
        _graphicsFactory = graphicsFactory;
        BufferObject = new LineShaderBufferObject(WorldView, Vector2.Zero, new Vector2(2, 2), new PositionWidthColorVertex[MaxVertices]);
        _passName = passName;
    }

    public ModelViewProjection WorldView
    {
        get => BufferObject.WorldView;
        set => BufferObject.WorldView = value;
    }

    public Viewport Viewport
    {
        get;
        set;
    }

    public void Start()
    {
        CommandList = _graphicsFactory.CreateCommandList();
        _vertexShader = _graphicsFactory.CreateShaderFromFile(
            ShaderStage.Vertex,
            "./base/shaders/line.vert",
            VertexType.Unknown,
            Enumerable.Empty<(string, string)>());

        _fragmentShader = _graphicsFactory.CreateShaderFromFile(
            ShaderStage.Pixel,
            "./base/shaders/line.frag",
            VertexType.Unknown,
            Enumerable.Empty<(string, string)>());

        var rasterizer = _graphicsFactory.CreateRasterizerState(
            CullMode.None, FillMode.Solid,
            isDepthEnabled: true,
            isScissorEnabled: false,
            isMultiSampleEnabled: false,
            isAntialiasedLineEnabled: false);

        _pipeline = _graphicsFactory.CreatePipeline(
            _vertexShader,
            _fragmentShader,
            _vertexShader.InputLayout,
            null, null, rasterizer,
            Viewport,
            PrimitiveTopology.TriangleList);

        _uboBuffer = _graphicsFactory.CreateConstantBuffer(new LineUboData());
        _bufferTexture = _graphicsFactory.CreateBufferTexture();
        // Prime the TBO so the texture object is valid before the first draw
        _bufferTexture.UpdateData(new PositionWidthColorVertex[2], 2);
    }

    public void PreRender()
    {
        BufferObject.Resolution = new Vector2(Viewport.Width, Viewport.Height);

        var ubo = new LineUboData
        {
            WorldView = BufferObject.WorldView,
            Resolution = BufferObject.Resolution,
            AntiAliasRadius = BufferObject.AntiAliasRadius
        };
        _uboBuffer.UpdateBuffer(ubo);

        if (VertexCount > 0)
            _bufferTexture.UpdateData(BufferObject.Vertex, VertexCount);

        _pipeline.Viewport = Viewport;

        CommandList.Clear();
        CommandList.Begin(_passName, _pipeline);
        CommandList.SetConstantBuffer(_uboBuffer, BufferScope.VertexShader);
        CommandList.SetBufferTexture(_bufferTexture, 0);
        CommandList.Draw(6 * (VertexCount / 2));
        CommandList.End();
    }

    public void Render()
    {
        CommandList.Submit();
    }

    public void PostRender()
    {
    }

    public void Dispose()
    {
        _uboBuffer?.Dispose();
        _bufferTexture?.Dispose();
    }
}
