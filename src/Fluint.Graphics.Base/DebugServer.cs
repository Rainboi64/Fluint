//
// DebugServer.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Debug;

namespace Fluint.Graphics.Base;

public class DebugServer : IDebugServer
{
    public PositionColorVertex[] Vertices { get; private set; } = Array.Empty<PositionColorVertex>();

    public event EventHandler OnVertexChanged;

    public void DrawVertices(IEnumerable<PositionColorVertex> vertices)
    {
        Vertices = vertices.ToArray();
        OnVertexChanged?.Invoke(this, EventArgs.Empty);
    }
}
