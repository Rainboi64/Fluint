using System;
using System.Collections.Generic;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Renderers;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Renderers;

public class GeometryRenderer : LineRenderer, IGeometryRenderer
{
    private readonly IGeometrySystem _system;
    private static readonly Vector4 DefaultColor = (Vector4)Color.DimGray;
    private static readonly Vector4 SelectedColor = (Vector4)Color.Yellow;

    private int _cachedVersionSum       = -1;
    private int _cachedSelectionVersion = -1;

    public GeometryRenderer(IGraphicsFactory graphicsFactory, IGeometrySystem system)
        : base(graphicsFactory, "Geometry")
    {
        _system = system;
    }

    public override void PreRender()
    {
        var versionSum = 0;
        foreach (var mesh in _system.Meshes)
            versionSum += mesh.Version;

        var selectionVersion = _system.SelectionVersion;

        if (versionSum != _cachedVersionSum || selectionVersion != _cachedSelectionVersion)
        {
            _cachedVersionSum       = versionSum;
            _cachedSelectionVersion = selectionVersion;

            var list = new List<PositionWidthColorVertex>();

            foreach (var mesh in _system.Meshes)
            {
                foreach (var edge in mesh.Edges)
                {
                    // A half-edge runs from its own origin to the origin of the next half-edge around the face.
                    // Going through the twin instead only works for edges shared by two faces; an edge on the
                    // border of an open mesh has no twin.
                    var he = edge.HalfEdge;
                    var a = he.Origin.Position;
                    var b = he.Next.Origin.Position;

                    var selected = edge.Selected
                        || he.Origin.Selected
                        || he.Next.Origin.Selected
                        || (he.Face?.Selected ?? false)
                        || (he.Twin?.Face?.Selected ?? false);

                    var color = selected ? SelectedColor : DefaultColor;
                    list.Add(new PositionWidthColorVertex(a, 0.5f, color));
                    list.Add(new PositionWidthColorVertex(b, 0.5f, color));
                }
            }

            VertexCount = Math.Min(list.Count, MaxVertices);
            list.CopyTo(0, BufferObject.Vertex, 0, VertexCount);
        }

        base.PreRender();
    }

    public override void Render()
    {
        if (!_system.RenderWireframe) return;
        base.Render();
    }
}
