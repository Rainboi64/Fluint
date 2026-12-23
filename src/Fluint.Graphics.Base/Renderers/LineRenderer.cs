//
// LineRenderer.cs
//
// Copyright (C) 2023 Yaman Alhalabi

using System.Runtime.InteropServices;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Graphics.Renderers;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Renderers;

/// <summary>
///     Draws line segments with a width in pixels. Subclasses fill <see cref="BufferObject" /> with end points and
///     set <see cref="VertexCount" />; this class turns every pair into a screen-facing quad.
/// </summary>
public abstract class LineRenderer : ILineRenderer
{
    protected const int MaxVertices = 65536;

    // Must match the LineConstants block in line.vert, member for member.
    [StructLayout(LayoutKind.Sequential)]
    private struct LineConstants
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
    private IBlendState _blendState;
    private IConstantBuffer _constants;
    private IDepthStencilState _depthStencilState;
    private Shader _fragmentShader;
    private IStructuredBuffer _lineData;
    private IPipeline _pipeline;
    private IRasterizerState _rasterizerState;
    private Shader _vertexShader;
    protected LineShaderBufferObject BufferObject;

    protected LineRenderer(IGraphicsFactory graphicsFactory)
    {
        _graphicsFactory = graphicsFactory;
        BufferObject = new LineShaderBufferObject(WorldView, Vector2.Zero, new Vector2(2, 2), new PositionWidthColorVertex[MaxVertices]);
    }

    protected LineRenderer(IGraphicsFactory graphicsFactory, string passName) : this(graphicsFactory)
    {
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

    public virtual void Start()
    {
        CommandList = _graphicsFactory.CreateCommandList();

        // The shader builds its quads from gl_VertexID, so there is no vertex buffer and no vertex layout.
        _vertexShader = _graphicsFactory.CreateShaderFromFile(ShaderStage.Vertex, "line.vert", VertexType.Unknown, []);
        _fragmentShader = _graphicsFactory.CreateShaderFromFile(ShaderStage.Pixel, "line.frag", VertexType.Unknown, []);

        // The pixel shader fades the rim of each line through alpha. That only smooths anything if alpha is used
        // to mix the line with what is behind it, so this pass asks for blending instead of hoping it is on.
        // The alpha channel gets its own factors so the target ends up holding premultiplied alpha, which is
        // what ISwapChain asks of everything drawn into a viewport.
        _blendState = _graphicsFactory.CreateBlendState(true,
            Blend.SourceAlpha, Blend.InverseSourceAlpha, BlendOperation.Add,
            Blend.One, Blend.InverseSourceAlpha, BlendOperation.Add);

        _depthStencilState = _graphicsFactory.CreateDepthStencilState(
            isDepthTestEnabled: true,
            isDepthWriteEnabled: true,
            depthComparison: ComparisonFunction.LessEqual);

        _rasterizerState = _graphicsFactory.CreateRasterizerState(
            CullMode.None, FillMode.Solid,
            isDepthClipEnabled: true,
            isScissorEnabled: false,
            isMultiSampleEnabled: false,
            isAntialiasedLineEnabled: false);

        _pipeline = _graphicsFactory.CreatePipeline(
            _vertexShader,
            _fragmentShader,
            _vertexShader.InputLayout,
            _blendState, _depthStencilState, _rasterizerState,
            Viewport,
            PrimitiveTopology.TriangleList);

        _constants = _graphicsFactory.CreateConstantBuffer(new LineConstants());
        _lineData = _graphicsFactory.CreateStructuredBuffer();
    }

    public virtual void PreRender()
    {
        BufferObject.Resolution = new Vector2(Viewport.Width, Viewport.Height);

        var constants = new LineConstants
        {
            WorldView = BufferObject.WorldView,
            Resolution = BufferObject.Resolution,
            AntiAliasRadius = BufferObject.AntiAliasRadius
        };

        _pipeline.Viewport = Viewport;

        CommandList.Clear();

        if (VertexCount < 2)
        {
            return;
        }

        // Uploaded right away rather than through the list: this renderer fills the buffer once per frame and
        // draws it once, so "now" and "when the list runs" see the same data.
        _lineData.UpdateData(BufferObject.Vertex, VertexCount);

        CommandList.Begin(_passName, _pipeline);
        CommandList.SetConstantBuffer(_constants, 0);
        CommandList.UpdateConstantBuffer(_constants, in constants);
        CommandList.SetStructuredBuffer(_lineData, 0);
        CommandList.Draw(6 * (VertexCount / 2));
        CommandList.End();
    }

    public virtual void Render()
    {
        CommandList.Submit();
    }

    public virtual void PostRender()
    {
    }

    public virtual void Dispose()
    {
        _pipeline?.Dispose();
        _vertexShader?.Dispose();
        _fragmentShader?.Dispose();
        _constants?.Dispose();
        _lineData?.Dispose();
        _blendState?.Dispose();
        _depthStencilState?.Dispose();
        _rasterizerState?.Dispose();
    }
}
