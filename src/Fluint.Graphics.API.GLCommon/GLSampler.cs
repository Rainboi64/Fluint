//
// GLSampler.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     A sampler object: filtering and addressing kept apart from the texture, so binding it to a texture unit
///     overrides whatever the texture itself was created with.
/// </summary>
public sealed class GLSampler : GLResource, ISampler
{
    public GLSampler(GLDevice device, TextureAddressMode addressModeU, TextureAddressMode addressModeV,
        Filter filter, ComparisonFunction comparisonFunction) : base(device)
    {
        AddressModeU = addressModeU;
        AddressModeV = addressModeV;
        Filter = filter;
        ComparisonFunction = comparisonFunction;

        Handle = GL.GenSampler();

        GL.SamplerParameter(Handle, SamplerParameterName.TextureWrapS, (int)addressModeU.ToOpenTK());
        GL.SamplerParameter(Handle, SamplerParameterName.TextureWrapT, (int)addressModeV.ToOpenTK());
        GL.SamplerParameter(Handle, SamplerParameterName.TextureMagFilter, (int)filter.MagFilterToOpenTK());
        GL.SamplerParameter(Handle, SamplerParameterName.TextureMinFilter, (int)filter.MinFilterToOpenTK());

        if (filter == Filter.Anisotropic && (device.ActualVersion >= new Version(4, 6) ||
                                             device.HasExtension("GL_EXT_texture_filter_anisotropic")))
        {
            // 0x84FE is TEXTURE_MAX_ANISOTROPY, which the binding only names for 4.6.
            GL.SamplerParameter(Handle, (SamplerParameterName)0x84FE, 16f);
        }

        if (comparisonFunction != ComparisonFunction.Never)
        {
            GL.SamplerParameter(Handle, SamplerParameterName.TextureCompareMode,
                (int)TextureCompareMode.CompareRefToTexture);
            GL.SamplerParameter(Handle, SamplerParameterName.TextureCompareFunc,
                (int)comparisonFunction.ToDepthFunction());
        }
    }

    public int Handle
    {
        get;
    }

    public TextureAddressMode AddressModeU
    {
        get;
    }

    public TextureAddressMode AddressModeV
    {
        get;
    }

    public Filter Filter
    {
        get;
    }

    public ComparisonFunction ComparisonFunction
    {
        get;
    }

    protected override void Release()
    {
        GL.DeleteSampler(Handle);
    }
}
