//
// WebGLStructuredBuffer.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Graphics.API.GLCommon;
using OpenTK.Graphics.OpenGL4;
using GL = Fluint.Graphics.API.GLCommon.GL;

namespace Fluint.Graphics.API.WebGL;

/// <summary>
///     An array that shaders can index, as an image: entry 0 is the first pixel, and after 2048 of them comes the next row. Every
///     WebGL2 has images of that width.
/// </summary>
internal sealed class WebGLStructuredBuffer(GLDevice device) : GLStructuredBuffer(device)
{
    // The prelude of the shaders counts with the same number.
    private const int Width = 2048;

    private readonly int _texture = GL.GenTexture();
    private int _rows;

    public override void Bind(int unit)
    {
        Device.BindTextureUnit(unit, TextureTarget.Texture2D, _texture);
    }

    protected override void Upload(IntPtr data, int sizeInBytes)
    {
        var (rows, rest) = Math.DivRem(sizeInBytes / TexelSize, Width);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _texture);
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        if (rows + (rest > 0 ? 1 : 0) is var needed && needed > _rows)
        {
            // Some more than now, so that what grows a little in every frame does not get a new image each time.
            _rows = Math.Max(needed, _rows + _rows / 2);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba32f, Width, _rows, 0, PixelFormat.Rgba, PixelType.Float, IntPtr.Zero);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMaxLevel, 0);
        }

        if (rows > 0)
        {
            GL.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, Width, rows, PixelFormat.Rgba, PixelType.Float, data);
        }

        if (rest > 0)
        {
            GL.TexSubImage2D(TextureTarget.Texture2D, 0, 0, rows, rest, 1, PixelFormat.Rgba, PixelType.Float, data + rows * Width * TexelSize);
        }
    }

    protected override void Release()
    {
        GL.DeleteTexture(_texture);
    }
}
