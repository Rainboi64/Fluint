//
// GLTexture.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Runtime.CompilerServices;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

public sealed class GLTexture : GLResource, ITexture
{
    private readonly GLFormat _format;
    private readonly bool _hasMipmaps;
    private readonly GLTextureView _view;

    public GLTexture(GLDevice device, int width, int height, Format format, Filter filter,
        TextureAddressMode addressMode, bool createMipMaps, TextureViewType usage)
        : base(device)
    {
        // The base constructor has already put this object on the device's list. If anything below fails, the
        // half-built texture has to take itself off again.
        try
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentException($"A texture needs a positive size, not {width}x{height}.");
            }

            Width = width;
            Height = height;
            Format = format;
            _format = GLFormat.From(format);
            _hasMipmaps = createMipMaps;

            var mipLevels = createMipMaps ? (int)Math.Floor(Math.Log2(Math.Max(width, height))) + 1 : 1;

            Handle = device.CreateTexture2D(width, height, mipLevels, _format.InternalFormat, _format.PixelFormat,
                _format.PixelType);

            device.TextureParameter(Handle, TextureParameterName.TextureMinFilter, (int)filter.MinFilterToOpenTK());
            device.TextureParameter(Handle, TextureParameterName.TextureMagFilter, (int)filter.MagFilterToOpenTK());

            // S and T are OpenGL's names for the U and V directions. (R is the third one, used by 3D textures.)
            device.TextureParameter(Handle, TextureParameterName.TextureWrapS, (int)addressMode.ToOpenTK());
            device.TextureParameter(Handle, TextureParameterName.TextureWrapT, (int)addressMode.ToOpenTK());

            _view = new GLTextureView(this, Handle, usage, width, height, false, _format.HasStencil);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    ///     The OpenGL texture name.
    /// </summary>
    public int Handle
    {
        get;
    }

    public int Width
    {
        get;
    }

    public int Height
    {
        get;
    }

    public Format Format
    {
        get;
    }

    public TextureView View => _view;

    public unsafe void SetData<T>(T[] data) where T : unmanaged
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(data);

        // The driver reads exactly width * height pixels from the pointer it is given and has no idea how long
        // the array behind it is, so the check has to happen here.
        var required = (long)Width * Height * _format.BytesPerPixel;
        var provided = (long)data.Length * Unsafe.SizeOf<T>();
        if (provided < required)
        {
            throw new ArgumentException(
                $"A {Width}x{Height} {Format} texture needs {required} bytes but only {provided} were supplied.",
                nameof(data));
        }

        // By default OpenGL assumes every row starts on a 4-byte boundary. Rows of 1- or 3-byte pixels do not.
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);

        fixed (T* pixels = data)
        {
            Device.TextureSubImage2D(Handle, Width, Height, _format.PixelFormat, _format.PixelType,
                (IntPtr)pixels);
        }

        if (_hasMipmaps)
        {
            Device.GenerateMipmaps(Handle);
        }
    }

    protected override void Release()
    {
        if (_view != null)
        {
            Device.ReleaseFramebuffersUsing(_view);
        }

        if (Handle != 0)
        {
            GL.DeleteTexture(Handle);
        }
    }
}
