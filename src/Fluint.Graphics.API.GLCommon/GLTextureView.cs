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
        bool isRenderbuffer, int samples = 1, int samplesName = 0) : base(owner.Device, owner, type, width, height, format, samples)
    {
        Name = name;
        IsRenderbuffer = isRenderbuffer || samplesName != 0;
        HasSamples = samplesName != 0; // The names of textures and renderbuffers are counted separately, so both can be the same.
        DrawnName = samplesName != 0 ? samplesName : name;
    }

    /// <summary>
    ///     The OpenGL object name.
    /// </summary>
    public int Name
    {
        get;
    }

    /// <summary>
    ///     The object that is drawn into: the same, or the renderbuffer with several samples for every pixel.
    /// </summary>
    public int DrawnName
    {
        get;
    }

    /// <summary>
    ///     Whether what is drawn into has to be averaged before somebody reads it.
    /// </summary>
    public bool HasSamples
    {
        get;
    }

    /// <summary>
    ///     Whether <see cref="DrawnName" /> is a renderbuffer and no texture. A renderbuffer can be drawn into but never sampled; it is the cheap choice for a depth buffer nobody
    ///     reads back.
    /// </summary>
    public bool IsRenderbuffer
    {
        get;
    }

    public bool HasStencil => TextureFormats.HasStencil(Format);
}
