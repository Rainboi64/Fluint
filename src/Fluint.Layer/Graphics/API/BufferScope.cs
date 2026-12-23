//
// BufferScope.cs
//
// Copyright (C) 2021 Yaman Alhalabi

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     Which shader stages see a constant buffer. Direct3D 11 binds per stage; OpenGL binds once for the whole
///     program and ignores this.
/// </summary>
public enum BufferScope
{
    VertexShader,
    PixelShader,
    Global
}
