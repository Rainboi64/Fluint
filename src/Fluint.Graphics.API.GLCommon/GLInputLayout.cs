//
// GLInputLayout.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Graphics.API.Common;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     Describes how the bytes of one vertex map to the inputs of a vertex shader, and holds the vertex array
///     object that remembers which buffer those inputs currently read from.
/// </summary>
public sealed class GLInputLayout : GLResource, IInputLayout
{
    public GLInputLayout(GLDevice device, IReadOnlyList<VertexElement> attributes) : base(device)
    {
        Attributes = attributes;
        Handle = device.CreateVertexArray(Attributes);
    }

    /// <summary>
    ///     The OpenGL vertex array name.
    /// </summary>
    public int Handle
    {
        get;
    }

    public IReadOnlyList<VertexElement> Attributes
    {
        get;
    }

    /// <summary>
    ///     How OpenGL spells a vertex format: the type of one component, how many there are, and whether whole
    ///     numbers are to be scaled to 0..1.
    /// </summary>
    public static (VertexAttribType Type, int Components, bool Normalized) Describe(Format format)
    {
        return format switch
        {
            Format.R32Float => (VertexAttribType.Float, 1, false),
            Format.R32G32Float => (VertexAttribType.Float, 2, false),
            Format.R32G32B32Float => (VertexAttribType.Float, 3, false),
            Format.R32G32B32A32Float => (VertexAttribType.Float, 4, false),
            Format.R8G8B8A8UNorm => (VertexAttribType.UnsignedByte, 4, true),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Not a vertex format.")
        };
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
