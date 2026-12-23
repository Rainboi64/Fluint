// 
// VertexType.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     The vertex layouts the backends know. The byte offsets behind each name live in one table that every backend
///     shares, so a layout is added in one place.
/// </summary>
public enum VertexType
{
    /// <summary>No vertex buffer at all; the shader makes up its vertices from the vertex number.</summary>
    Unknown,
    Position,
    PositionColor,
    PositionNormal,
    PositionTexture,
    PositionTextureNormalTangent,

    /// <summary>
    ///     What Dear ImGui produces (<c>ImDrawVert</c>): 2D position, 2D texture coordinate, colour packed in four
    ///     bytes.
    /// </summary>
    UserInterface
}
