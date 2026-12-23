// 
// GizmoRenderer.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Layer.Editor.Gizmos;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Renderers;

namespace Fluint.Graphics.Base.Renderers;

public class GizmoRenderer : LineRenderer, IGizmoRenderer
{
    private readonly IGizmoProvider _provider;
    public GizmoRenderer(IGraphicsFactory graphicsFactory, IGizmoProvider provider) : base(graphicsFactory, "Gizmos")
    {
        _provider = provider;
    }

    public override void PreRender()
    {
        var list = new List<PositionWidthColorVertex>();
        foreach (var gizmo in _provider.Gizmos)
        {
            list.AddRange(gizmo.GetVertices());
        }

        VertexCount = Math.Min(list.Count, MaxVertices);
        list.CopyTo(0, BufferObject.Vertex, 0, VertexCount);

        base.PreRender();
    }
}