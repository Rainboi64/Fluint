//
// GLResource.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using Fluint.Graphics.API.Common;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     A resource made of OpenGL objects. OpenGL reuses the numbers it hands out, so deleting "buffer 7" a second
///     time could delete an unrelated buffer that was given the number 7 in the meantime; the base class makes sure
///     <see cref="GraphicsResource.Release" /> runs once.
/// </summary>
public abstract class GLResource : GraphicsResource
{
    protected GLResource(GLDevice device) : base(device)
    {
    }

    public new GLDevice Device => (GLDevice)base.Device;
}
