//
// GLTextureView.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using Fluint.Graphics.API.Common;
using Fluint.Layer.Graphics.API;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     OpenGL has no view objects, so a view is simply the name of the texture (or renderbuffer) it looks at.
/// </summary>
public sealed class GLTextureView : BackendTextureView
{
    internal GLTextureView(GLResource owner, int name, TextureViewType type, int width, int height, Format format,
        bool isRenderbuffer) : base(owner.Device, owner, type, width, height, format)
    {
        Name = name;
        IsRenderbuffer = isRenderbuffer;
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

    public bool HasStencil => TextureFormats.HasStencil(Format);
}
