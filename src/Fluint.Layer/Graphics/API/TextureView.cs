//
// TextureView.cs
//
// Copyright (C) 2021 Yaman Alhalabi

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     One way of using a texture: as something a shader samples, as a colour render target or as a depth-stencil
///     target. Views are what the command list binds; the texture itself is only storage.
/// </summary>
public abstract class TextureView
{
    /// <summary>
    ///     An opaque, pointer-sized token for the backend object behind this view. Only the backend that created the
    ///     view may interpret it: it is a texture name in OpenGL, a shader-resource-view pointer in Direct3D 11, an
    ///     <c>MTLTexture</c> pointer in Metal. Its one legitimate use outside a backend is to hand it to that same
    ///     backend's UI renderer as an ImGui texture id.
    /// </summary>
    public abstract nint NativeHandle
    {
        get;
    }

    public TextureViewType Type
    {
        get;
        protected init;
    }

    public int Width
    {
        get;
        protected init;
    }

    public int Height
    {
        get;
        protected init;
    }
}
