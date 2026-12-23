//
// IDebugServer.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Layer.Graphics.API;

namespace Fluint.Layer.Graphics.Debug;

[Initialization(InitializationMethod.Singleton)]
public interface IDebugServer : IModule
{
    PositionColorVertex[] Vertices { get; }
    event EventHandler OnVertexChanged;
    void DrawVertices(IEnumerable<PositionColorVertex> vertices);
}
