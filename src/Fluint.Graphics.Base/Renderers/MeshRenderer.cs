using System.Collections.Generic;
using System.Runtime.InteropServices;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Graphics.Renderers;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Renderers;

public class MeshRenderer : IMeshRenderer
{
    // Must match the MeshConstants block in mesh.vert and mesh.frag, member for member.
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

    /// <summary>
    ///     The GPU copy of one mesh. A mesh that currently has no triangles keeps an entry with no buffers, so it
    ///     is not triangulated again every frame.
    /// </summary>
    private struct MeshBuffers
    {
        public IVertexBuffer Vertices;
        public IIndexBuffer  Indices;
        public int           IndexCount;
        public int           Version;
    }

    private readonly IGraphicsFactory _factory;
    private readonly IGeometrySystem  _system;

    private readonly Dictionary<IGeometryMesh, MeshBuffers> _buffers = [];
    private readonly HashSet<IGeometryMesh> _seen = [];
    private readonly List<IGeometryMesh> _removed = [];

    private IBlendState      _blendState;
    private ICommandList     _commandList;
    private IConstantBuffer  _constants;
    private Shader           _pixelShader;
    private IPipeline        _pipeline;
    private IRasterizerState _rasterizerState;
    private Shader           _vertexShader;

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

        _vertexShader = _factory.CreateShaderFromFile(ShaderStage.Vertex, "mesh.vert", VertexType.PositionNormal, []);
        _pixelShader  = _factory.CreateShaderFromFile(ShaderStage.Pixel, "mesh.frag", VertexType.PositionNormal, []);

        _rasterizerState = _factory.CreateRasterizerState(
            CullMode.Back, FillMode.Solid,
            isDepthClipEnabled: true,
            isScissorEnabled: false,
            isMultiSampleEnabled: false,
            isAntialiasedLineEnabled: false,
            isPolygonOffsetEnabled: true);

        // Surfaces replace what is behind them, so the destination factor is zero. The source factor multiplies
        // the colour by its own alpha on the way in, because a viewport target stores premultiplied alpha (see
        // ISwapChain). For the usual opaque colour that is a plain overwrite. Depth uses the default: test and
        // write on.
        _blendState = _factory.CreateBlendState(true,
            Blend.SourceAlpha, Blend.Zero, BlendOperation.Add,
            Blend.One, Blend.Zero, BlendOperation.Add);

        _pipeline = _factory.CreatePipeline(
            _vertexShader, _pixelShader,
            _vertexShader.InputLayout,
            _blendState, null, _rasterizerState,
            Viewport,
            PrimitiveTopology.TriangleList);

        _constants = _factory.CreateConstantBuffer(new MeshConstants());
    }

    public void PreRender()
    {
        _commandList.Clear();

        if (!_system.RenderSurfaces) return;

        _pipeline.Viewport = Viewport;

        var lightDir = Vector3.Zero;
        var viewPos  = Vector3.Zero;
        if (Camera != null)
        {
            lightDir = Vector3.Normalize(Camera.Right * 0.3f + Camera.Up * 0.7f);
            viewPos  = Camera.Position;
        }

        var passOpen = false;
        _seen.Clear();

        foreach (var mesh in _system.Meshes)
        {
            _seen.Add(mesh);

            if (!_buffers.TryGetValue(mesh, out var buf) || buf.Version != mesh.Version)
            {
                buf.Vertices?.Dispose();
                buf.Indices?.Dispose();

                var (verts, indices) = MeshTriangulator.Triangulate(mesh, mesh.ShadingMode);

                // The entry is replaced even when there is nothing to draw: leaving the old one in place would
                // keep handles to buffers that were just released.
                buf = new MeshBuffers { Version = mesh.Version };
                if (indices.Length > 0)
                {
                    buf.Vertices   = _factory.CreateVertexBuffer(verts);
                    buf.Indices    = _factory.CreateIndexBuffer(indices);
                    buf.IndexCount = indices.Length;
                }

                _buffers[mesh] = buf;
            }

            if (buf.IndexCount == 0) continue;

            var constants = new MeshConstants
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

            if (!passOpen)
            {
                _commandList.Begin("Mesh", _pipeline);
                _commandList.SetConstantBuffer(_constants, 0);
                passOpen = true;
            }

            // Every mesh shares one constant buffer, and nothing here is drawn until Render() submits the list.
            // Writing the buffer directly at this point would leave it holding the last mesh's values by then,
            // and every mesh would be drawn with them. Recording the update puts it in the same queue as the
            // draw, so each draw sees its own colour.
            _commandList.UpdateConstantBuffer(_constants, in constants);
            _commandList.SetVertexBuffer(buf.Vertices);
            _commandList.SetIndexBuffer(buf.Indices);
            _commandList.DrawIndexed(buf.IndexCount, 0, 0);
        }

        if (passOpen)
        {
            _commandList.End();
        }

        ReleaseRemovedMeshes();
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

        _pipeline?.Dispose();
        _vertexShader?.Dispose();
        _pixelShader?.Dispose();
        _rasterizerState?.Dispose();
        _blendState?.Dispose();
        _constants?.Dispose();
    }

    /// <summary>
    ///     Frees the buffers of meshes that no longer exist in the scene. Without this the dictionary would keep
    ///     both the mesh object and its GPU memory alive for as long as the editor runs.
    /// </summary>
    private void ReleaseRemovedMeshes()
    {
        if (_buffers.Count == _seen.Count) return;

        _removed.Clear();
        foreach (var mesh in _buffers.Keys)
        {
            if (!_seen.Contains(mesh)) _removed.Add(mesh);
        }

        foreach (var mesh in _removed)
        {
            var buf = _buffers[mesh];
            buf.Vertices?.Dispose();
            buf.Indices?.Dispose();
            _buffers.Remove(mesh);
        }
    }
}
