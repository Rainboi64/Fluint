//
// GLInputLayout.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     Describes how the bytes of one vertex map to the inputs of a vertex shader, and holds the vertex array
///     object that remembers which buffer those inputs currently read from.
/// </summary>
public sealed class GLInputLayout : GLResource, IInputLayout
{
    public GLInputLayout(GLDevice device, IEnumerable<GLVertexAttribute> attributes) : base(device)
    {
        Attributes = attributes.ToArray();
        Handle = device.CreateVertexArray(Attributes);
    }

    /// <summary>
    ///     The OpenGL vertex array name.
    /// </summary>
    public int Handle
    {
        get;
    }

    public IReadOnlyList<GLVertexAttribute> Attributes
    {
        get;
    }

    public static GLInputLayout Create(GLDevice device, VertexType vertexType)
    {
        // Offsets are byte offsets into the vertex struct of the same name in Fluint.Layer.Graphics.API.
        GLVertexAttribute[] attributes = vertexType switch
        {
            VertexType.Unknown => [],
            VertexType.Position =>
            [
                new GLVertexAttribute("i_position", 0, VertexAttribType.Float, 3, 0)
            ],
            VertexType.PositionColor =>
            [
                new GLVertexAttribute("i_position", 0, VertexAttribType.Float, 3, 0),
                new GLVertexAttribute("i_color", 1, VertexAttribType.Float, 4, 12)
            ],
            VertexType.PositionNormal =>
            [
                new GLVertexAttribute("i_position", 0, VertexAttribType.Float, 3, 0),
                new GLVertexAttribute("i_normal", 1, VertexAttribType.Float, 3, 12)
            ],
            VertexType.PositionTexture =>
            [
                new GLVertexAttribute("i_position", 0, VertexAttribType.Float, 3, 0),
                new GLVertexAttribute("i_uv", 1, VertexAttribType.Float, 2, 12)
            ],
            VertexType.PositionTextureNormalTangent =>
            [
                new GLVertexAttribute("i_position", 0, VertexAttribType.Float, 3, 0),
                new GLVertexAttribute("i_uv", 1, VertexAttribType.Float, 2, 12),
                new GLVertexAttribute("i_normal", 2, VertexAttribType.Float, 3, 20),
                new GLVertexAttribute("i_tangent", 3, VertexAttribType.Float, 3, 32)
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(vertexType), vertexType, null)
        };

        return new GLInputLayout(device, attributes);
    }

    internal static GLInputLayout From(IInputLayout layout)
    {
        return layout as GLInputLayout ??
               throw new ArgumentException("The input layout was not created by the OpenGL backend.");
    }

    protected override void Release()
    {
        GL.DeleteVertexArray(Handle);
    }
}
