//
// GLTexture.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using Fluint.Graphics.API.Common;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

public sealed class GLTexture : GLResource, ITexture
{
    private readonly TextureDescription _description;
    private readonly GLFormat _format;
    private readonly int _samples;
    private readonly GLTextureView _view;

    public GLTexture(GLDevice device, in TextureDescription description) : base(device)
    {
        _description = description;

        // The base constructor has already put this object on the device's list. If anything below fails, the
        // half-built texture has to take itself off again.
        try
        {
            description.Validate();
            _format = GLFormat.From(description.Format);

            Handle = device.CreateTexture2D(Width, Height, description.MipLevels, _format.InternalFormat,
                _format.PixelFormat, _format.PixelType);

            device.TextureParameter(Handle, TextureParameterName.TextureMinFilter,
                (int)description.Filter.MinFilterToOpenTK());
            device.TextureParameter(Handle, TextureParameterName.TextureMagFilter,
                (int)description.Filter.MagFilterToOpenTK());

            // S and T are OpenGL's names for the U and V directions. (R is the third one, used by 3D textures.)
            var wrap = (int)description.AddressMode.ToOpenTK();
            device.TextureParameter(Handle, TextureParameterName.TextureWrapS, wrap);
            device.TextureParameter(Handle, TextureParameterName.TextureWrapT, wrap);

            if (description.Samples > 1)
            {
                _samples = device.CreateRenderbuffer((RenderbufferStorage)_format.InternalFormat, Width, Height, description.Samples);
            }

            _view = new GLTextureView(this, Handle, description.Usage, Width, Height, Format, false, description.Samples, _samples);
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

    public int Width => _description.Width;

    public int Height => _description.Height;

    public Format Format => _description.Format;

    public TextureView View => _view;

    public unsafe void SetData<T>(T[] data) where T : unmanaged
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(data);
        _description.CheckUploadSize((long)data.Length * sizeof(T));

        // By default OpenGL assumes every row starts on a 4-byte boundary. Rows of 1- or 3-byte pixels do not.
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);

        fixed (T* pixels = data)
        {
            Device.TextureSubImage2D(Handle, 0, Width, Height, _format.PixelFormat, _format.PixelType,
                (IntPtr)pixels);
        }

        if (_description.HasMipMaps)
        {
            Device.GenerateMipmaps(Handle);
        }
    }

    public unsafe void SetRows<T>(T[] data, int first, int count) where T : unmanaged
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(data);
        var (from, _) = _description.CheckRows((long)data.Length * sizeof(T), first, count);
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        fixed (T* pixels = data)
        {
            Device.TextureSubImage2D(Handle, first, Width, count, _format.PixelFormat, _format.PixelType, (IntPtr)pixels + from);
        }
    }

    protected override void Release()
    {
        if (_view != null)
        {
            Device.ForgetView(_view);
        }

        if (Handle != 0)
        {
            GL.DeleteTexture(Handle);
        }

        if (_samples != 0)
        {
            GL.DeleteRenderbuffer(_samples);
        }
    }
}
