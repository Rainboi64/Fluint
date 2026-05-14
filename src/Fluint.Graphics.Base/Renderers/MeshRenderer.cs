using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Graphics.Renderers;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Renderers;

public class MeshRenderer : IMeshRenderer
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MeshConstants
    {
        public Matrix  Model;
        public Matrix  View;
        public Matrix  Projection;
        public Vector4 LightDirAmbient;
        public Vector4 LightColor;
        public Vector4 BaseColor;
        public Vector4 ViewPosPad;
    }

    private struct MeshBuffers
    {
        public IVertexBuffer Vertices;
        public IIndexBuffer  Indices;
        public int           IndexCount;
        public int           Version;
    }

    private readonly IGraphicsFactory _factory;
    private readonly IGeometrySystem  _system;

    private ICommandList    _commandList;
    private IPipeline       _pipeline;
    private IConstantBuffer _constants;
    private readonly Dictionary<IGeometryMesh, MeshBuffers> _buffers = new();

    public ModelViewProjection WorldView { get; set; }
    public Viewport Viewport { get; set; }
    public ICamera Camera { get; set; }

    public MeshRenderer(IGraphicsFactory factory, IGeometrySystem system)
    {
        _factory = factory;
        _system  = system;
    }

    public void Start()
    {
        _commandList = _factory.CreateCommandList();

        var vert = _factory.CreateShaderFromFile(
            ShaderStage.Vertex,
            "./base/shaders/mesh.vert",
            VertexType.PositionNormal,
            Enumerable.Empty<(string, string)>());

        var frag = _factory.CreateShaderFromFile(
            ShaderStage.Pixel,
            "./base/shaders/mesh.frag",
            VertexType.PositionNormal,
            Enumerable.Empty<(string, string)>());

        var rasterizer = _factory.CreateRasterizerState(
            CullMode.Back, FillMode.Solid,
            isDepthEnabled: true,
            isScissorEnabled: false,
            isMultiSampleEnabled: false,
            isAntialiasedLineEnabled: false,
            isPolygonOffsetEnabled: true);

        _pipeline = _factory.CreatePipeline(
            vert, frag,
            vert.InputLayout,
            null, null, rasterizer,
            Viewport,
            PrimitiveTopology.TriangleList);

        _constants = _factory.CreateConstantBuffer(new MeshConstants());
    }

    public void PreRender()
    {
        if (!_system.RenderSurfaces) return;

        _pipeline.Viewport = Viewport;

        var lightDir = Vector3.Zero;
        var viewPos  = Vector3.Zero;

        if (Camera != null)
        {
            lightDir = Vector3.Normalize(Camera.Right * 0.3f + Camera.Up * 0.7f);
            viewPos  = Camera.Position;
        }

        _commandList.Clear();

        foreach (var mesh in _system.Meshes)
        {
            if (!_buffers.TryGetValue(mesh, out var buf) || buf.Version != mesh.Version)
            {
                buf.Vertices?.Dispose();
                buf.Indices?.Dispose();

                var (verts, indices) = MeshTriangulator.Triangulate(mesh, mesh.ShadingMode);
                if (indices.Length == 0) continue;

                buf.Vertices   = _factory.CreateVertexBuffer(verts);
                buf.Indices    = _factory.CreateIndexBuffer(indices);
                buf.IndexCount = indices.Length;
                buf.Version    = mesh.Version;
                _buffers[mesh] = buf;
            }

            var mc = new MeshConstants
            {
                Model           = Matrix.Identity,
                View            = WorldView.View,
                Projection      = WorldView.Projection,
                LightDirAmbient = new Vector4(lightDir, 0.35f),
                LightColor      = Vector4.One,
                BaseColor       = mesh.Selected
                    ? new Vector4(0.3f, 0.5f, 1.0f, 1.0f)
                    : mesh.BaseColor,
                ViewPosPad      = new Vector4(viewPos, 0f)
            };
            _constants.UpdateBuffer(mc);

            _commandList.Begin("Mesh", _pipeline);
            _commandList.SetRasterizerState(_pipeline.RasterizerState);
            _commandList.SetConstantBuffer(_constants, BufferScope.Global);
            _commandList.SetVertexBuffer(buf.Vertices);
            _commandList.SetIndexBuffer(buf.Indices);
            _commandList.DrawIndexed(buf.IndexCount, 0, 0);
            _commandList.End();
        }
    }

    public void Render()
    {
        if (!_system.RenderSurfaces) return;
        _commandList.Submit();
    }

    public void PostRender() { }

    public void Dispose()
    {
        foreach (var buf in _buffers.Values)
        {
            buf.Vertices?.Dispose();
            buf.Indices?.Dispose();
        }
        _buffers.Clear();
        _constants?.Dispose();
    }
}
