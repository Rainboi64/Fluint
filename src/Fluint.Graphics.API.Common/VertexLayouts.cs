// 
// VertexLayouts.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Layer.Graphics.API;

namespace Fluint.Graphics.API.Common;

/// <summary>
///     One input of a vertex shader and where its bytes are inside a vertex.
/// </summary>
/// <param name="Name">The variable name in the shader.</param>
/// <param name="Location">The number after <c>layout(location = ...)</c> in the shader.</param>
/// <param name="Format">How the bytes are to be read.</param>
/// <param name="Offset">Byte offset from the start of the vertex.</param>
public readonly record struct VertexElement(string Name, int Location, Format Format, int Offset);

/// <summary>
///     The byte layout behind every <see cref="VertexType" />.
/// </summary>
public static class VertexLayouts
{
    public static IReadOnlyList<VertexElement> For(VertexType vertexType)
    {
        // The offsets are those of the vertex struct with the same name in Fluint.Layer.Graphics.API.
        return vertexType switch
        {
            VertexType.Unknown => [],
            VertexType.Position =>
            [
                new VertexElement("i_position", 0, Format.R32G32B32Float, 0)
            ],
            VertexType.PositionColor =>
            [
                new VertexElement("i_position", 0, Format.R32G32B32Float, 0),
                new VertexElement("i_color", 1, Format.R32G32B32A32Float, 12)
            ],
            VertexType.PositionNormal =>
            [
                new VertexElement("i_position", 0, Format.R32G32B32Float, 0),
                new VertexElement("i_normal", 1, Format.R32G32B32Float, 12)
            ],
            VertexType.PositionTexture =>
            [
                new VertexElement("i_position", 0, Format.R32G32B32Float, 0),
                new VertexElement("i_uv", 1, Format.R32G32Float, 12)
            ],
            VertexType.PositionTextureNormalTangent =>
            [
                new VertexElement("i_position", 0, Format.R32G32B32Float, 0),
                new VertexElement("i_uv", 1, Format.R32G32Float, 12),
                new VertexElement("i_normal", 2, Format.R32G32B32Float, 20),
                new VertexElement("i_tangent", 3, Format.R32G32B32Float, 32)
            ],
            VertexType.UserInterface =>
            [
                new VertexElement("i_position", 0, Format.R32G32Float, 0),
                new VertexElement("i_uv", 1, Format.R32G32Float, 8),
                new VertexElement("i_color", 2, Format.R8G8B8A8UNorm, 16)
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(vertexType), vertexType, null)
        };
    }
}
