//
// GLTextureView.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using Fluint.Layer.Graphics.API;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     OpenGL has no view objects, so a view is simply the name of the texture (or renderbuffer) it looks at.
/// </summary>
public sealed class GLTextureView : TextureView
{
    private readonly GLResource _owner;

    internal GLTextureView(GLResource owner, int name, TextureViewType type, int width, int height,
        bool isRenderbuffer, bool hasStencil)
    {
        _owner = owner;
        Name = name;
        Type = type;
        Width = width;
        Height = height;
        IsRenderbuffer = isRenderbuffer;
        HasStencil = hasStencil;
    }

    /// <summary>
    ///     The OpenGL object name.
    /// </summary>
    public int Name
    {
        get;
    }

    /// <summary>
    ///     A renderbuffer can be drawn into but never sampled; it is the cheap choice for a depth buffer nobody
    ///     reads back.
    /// </summary>
    public bool IsRenderbuffer
    {
        get;
    }

    public bool HasStencil
    {
        get;
    }

    public override nint NativeHandle => Name;

    internal void ThrowIfDisposed()
    {
        _owner.ThrowIfDisposed();
    }

    internal static GLTextureView From(TextureView view, string parameterName)
    {
        return view switch
        {
            null => null,
            GLTextureView glView => glView,
            _ => throw new ArgumentException("The texture view was not created by the OpenGL backend.",
                parameterName)
        };
    }
}
