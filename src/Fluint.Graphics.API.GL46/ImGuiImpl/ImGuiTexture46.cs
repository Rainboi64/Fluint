//
// ImGuiTexture.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GL46.ImGuiImpl;

public enum TextureCoordinate
{
    S = TextureParameterName.TextureWrapS,
    T = TextureParameterName.TextureWrapT,
    R = TextureParameterName.TextureWrapR
}

internal class ImGuiTexture46 : IDisposable
{
    public const SizedInternalFormat Srgb8Alpha8 = (SizedInternalFormat)All.Srgb8Alpha8;
    public const SizedInternalFormat Rgb32F = (SizedInternalFormat)All.Rgb32f;

    public const GetPName MaxTextureMaxAnisotropy = (GetPName)0x84FF;

    public static readonly float MaxAniso;
    public readonly int GlTexture;
    public readonly SizedInternalFormat InternalFormat;
    public readonly int MipmapLevels;

    public readonly string Name;
    public readonly int Width, Height;

    static ImGuiTexture46()
    {
        MaxAniso = GL.GetFloat(MaxTextureMaxAnisotropy);
    }

    public ImGuiTexture46(string name, int glTex, int width, int height, int mipmaplevels,
        SizedInternalFormat internalFormat)
    {
        Name = name;
        GlTexture = glTex;
        Width = width;
        Height = height;
        MipmapLevels = mipmaplevels;
        InternalFormat = internalFormat;
    }

    public ImGuiTexture46(string name, int width, int height, IntPtr data, bool generateMipmaps = false,
        bool srgb = false)
    {
        Name = name;
        Width = width;
        Height = height;
        InternalFormat = srgb ? Srgb8Alpha8 : SizedInternalFormat.Rgba8;
        MipmapLevels = generateMipmaps == false ? 1 : (int)Math.Floor(Math.Log(Math.Max(Width, Height), 2));

        Util.CreateTexture(TextureTarget.Texture2D, Name, out GlTexture);
        GL.TextureStorage2D(GlTexture, MipmapLevels, InternalFormat, Width, Height);

        GL.TextureSubImage2D(GlTexture, 0, 0, 0, Width, Height, OpenTK.Graphics.OpenGL4.PixelFormat.Bgra,
            PixelType.UnsignedByte, data);

        if (generateMipmaps)
        {
            GL.GenerateTextureMipmap(GlTexture);
        }

        SetWrap(TextureCoordinate.S, TextureWrapMode.Repeat);
        SetWrap(TextureCoordinate.T, TextureWrapMode.Repeat);

        GL.TextureParameter(GlTexture, TextureParameterName.TextureMaxLevel, MipmapLevels - 1);
    }

    public void Dispose()
    {
        GL.DeleteTexture(GlTexture);
    }

    public void SetMinFilter(TextureMinFilter filter)
    {
        GL.TextureParameter(GlTexture, TextureParameterName.TextureMinFilter, (int)filter);
    }

    public void SetMagFilter(TextureMagFilter filter)
    {
        GL.TextureParameter(GlTexture, TextureParameterName.TextureMagFilter, (int)filter);
    }

    public void SetAnisotropy(float level)
    {
        const TextureParameterName textureMaxAnisotropy = (TextureParameterName)0x84FE;
        GL.TextureParameter(GlTexture, textureMaxAnisotropy, Util.Clamp(level, 1, MaxAniso));
    }

    public void SetLod(int @base, int min, int max)
    {
        GL.TextureParameter(GlTexture, TextureParameterName.TextureLodBias, @base);
        GL.TextureParameter(GlTexture, TextureParameterName.TextureMinLod, min);
        GL.TextureParameter(GlTexture, TextureParameterName.TextureMaxLod, max);
    }

    public void SetWrap(TextureCoordinate coord, TextureWrapMode mode)
    {
        GL.TextureParameter(GlTexture, (TextureParameterName)coord, (int)mode);
    }
}