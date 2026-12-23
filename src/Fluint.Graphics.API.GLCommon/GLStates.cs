//
// GLStates.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

// OpenGL has no state objects: blending, depth testing and rasterization are dozens of independent switches on the
// context, and each one keeps its value until somebody changes it. The classes below are plain descriptions. Their
// Apply methods set every switch the description covers, including the ones that are "off", so the result never
// depends on what was drawn before.

public sealed class GLBlendState : IBlendState
{
    /// <summary>
    ///     Used when a pipeline is created without a blend state: the pixel shader's output replaces the target.
    /// </summary>
    public static readonly GLBlendState Default = new(false, Blend.One, Blend.Zero, BlendOperation.Add, Blend.One,
        Blend.Zero, BlendOperation.Add);

    public GLBlendState(bool isBlendEnabled, Blend sourceBlend, Blend destinationBlend,
        BlendOperation blendOperation, Blend sourceAlphaBlend, Blend destinationAlphaBlend,
        BlendOperation blendOperationAlpha)
    {
        IsBlendEnabled = isBlendEnabled;
        SourceBlend = sourceBlend;
        DestinationBlend = destinationBlend;
        BlendOperation = blendOperation;
        SourceAlphaBlend = sourceAlphaBlend;
        DestinationAlphaBlend = destinationAlphaBlend;
        BlendOperationAlpha = blendOperationAlpha;
    }

    public bool IsBlendEnabled
    {
        get;
    }

    public Blend SourceBlend
    {
        get;
    }

    public Blend DestinationBlend
    {
        get;
    }

    public BlendOperation BlendOperation
    {
        get;
    }

    public Blend SourceAlphaBlend
    {
        get;
    }

    public Blend DestinationAlphaBlend
    {
        get;
    }

    public BlendOperation BlendOperationAlpha
    {
        get;
    }

    public void Dispose()
    {
    }

    internal void Apply()
    {
        if (!IsBlendEnabled)
        {
            GL.Disable(EnableCap.Blend);
            return;
        }

        GL.Enable(EnableCap.Blend);
        GL.BlendFuncSeparate(Source(SourceBlend), Destination(DestinationBlend), Source(SourceAlphaBlend),
            Destination(DestinationAlphaBlend));
        GL.BlendEquationSeparate(Equation(BlendOperation), Equation(BlendOperationAlpha));
    }

    internal static GLBlendState From(IBlendState state)
    {
        return state switch
        {
            null => Default,
            GLBlendState glState => glState,
            _ => throw new ArgumentException("The blend state was not created by the OpenGL backend.")
        };
    }

    private static BlendingFactorSrc Source(Blend blend)
    {
        return (BlendingFactorSrc)Factor(blend);
    }

    private static BlendingFactorDest Destination(Blend blend)
    {
        return (BlendingFactorDest)Factor(blend);
    }

    // Source and destination factors are the same numbers in OpenGL; the binding only splits them into two enums.
    private static BlendingFactor Factor(Blend blend)
    {
        return blend switch
        {
            Blend.Zero => BlendingFactor.Zero,
            Blend.One => BlendingFactor.One,
            Blend.SourceColor => BlendingFactor.SrcColor,
            Blend.InverseSourceColor => BlendingFactor.OneMinusSrcColor,
            Blend.SourceAlpha => BlendingFactor.SrcAlpha,
            Blend.InverseSourceAlpha => BlendingFactor.OneMinusSrcAlpha,
            Blend.DestinationColor => BlendingFactor.DstColor,
            Blend.InverseDestinationColor => BlendingFactor.OneMinusDstColor,
            Blend.DestinationAlpha => BlendingFactor.DstAlpha,
            Blend.InverseDestinationAlpha => BlendingFactor.OneMinusDstAlpha,
            _ => throw new ArgumentOutOfRangeException(nameof(blend), blend, null)
        };
    }

    private static BlendEquationMode Equation(BlendOperation operation)
    {
        return operation switch
        {
            BlendOperation.Add => BlendEquationMode.FuncAdd,
            BlendOperation.Subtract => BlendEquationMode.FuncSubtract,
            BlendOperation.Min => BlendEquationMode.Min,
            BlendOperation.Max => BlendEquationMode.Max,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
        };
    }
}

public sealed class GLDepthStencilState : IDepthStencilState
{
    /// <summary>
    ///     Used when a pipeline is created without a depth-stencil state: nearer pixels win and record their depth.
    /// </summary>
    public static readonly GLDepthStencilState Default = new(true, true, ComparisonFunction.LessEqual);

    public GLDepthStencilState(bool isDepthTestEnabled, bool isDepthWriteEnabled,
        ComparisonFunction depthComparison)
    {
        IsDepthTestEnabled = isDepthTestEnabled;
        IsDepthWriteEnabled = isDepthWriteEnabled;
        DepthComparison = depthComparison;
    }

    public bool IsDepthTestEnabled
    {
        get;
    }

    public bool IsDepthWriteEnabled
    {
        get;
    }

    public ComparisonFunction DepthComparison
    {
        get;
    }

    public void Dispose()
    {
    }

    internal void Apply()
    {
        if (IsDepthTestEnabled)
        {
            GL.Enable(EnableCap.DepthTest);
            GL.DepthFunc(DepthComparison.ToDepthFunction());
        }
        else
        {
            // With the test off OpenGL also stops writing depth, whatever the mask says. Direct3D behaves the same.
            GL.Disable(EnableCap.DepthTest);
        }

        GL.DepthMask(IsDepthWriteEnabled);
        GL.Disable(EnableCap.StencilTest);
    }

    internal static GLDepthStencilState From(IDepthStencilState state)
    {
        return state switch
        {
            null => Default,
            GLDepthStencilState glState => glState,
            _ => throw new ArgumentException("The depth-stencil state was not created by the OpenGL backend.")
        };
    }
}

public sealed class GLRasterizerState : IRasterizerState
{
    /// <summary>
    ///     Used when a pipeline is created without a rasterizer state: filled triangles, both sides visible.
    /// </summary>
    public static readonly GLRasterizerState Default = new(CullMode.None, FillMode.Solid, true, false, false,
        false);

    public GLRasterizerState(CullMode cullMode, FillMode fillMode, bool isDepthClipEnabled,
        bool isScissorEnabled, bool isMultiSampleEnabled, bool isAntialiasedLineEnabled,
        bool isPolygonOffsetEnabled = false)
    {
        CullMode = cullMode;
        FillMode = fillMode;
        IsDepthClipEnabled = isDepthClipEnabled;
        IsScissorEnabled = isScissorEnabled;
        IsMultiSampleEnabled = isMultiSampleEnabled;
        IsAntialiasedLineEnabled = isAntialiasedLineEnabled;
        IsPolygonOffsetEnabled = isPolygonOffsetEnabled;
    }

    public CullMode CullMode
    {
        get;
    }

    public FillMode FillMode
    {
        get;
    }

    public bool IsDepthClipEnabled
    {
        get;
    }

    public bool IsScissorEnabled
    {
        get;
    }

    public bool IsMultiSampleEnabled
    {
        get;
    }

    public bool IsAntialiasedLineEnabled
    {
        get;
    }

    public bool IsPolygonOffsetEnabled
    {
        get;
    }

    public void Dispose()
    {
    }

    internal void Apply()
    {
        // A triangle whose corners run counter-clockwise on screen is front-facing.
        GL.FrontFace(FrontFaceDirection.Ccw);

        switch (CullMode)
        {
            case CullMode.None:
                GL.Disable(EnableCap.CullFace);
                break;
            case CullMode.Front:
                GL.Enable(EnableCap.CullFace);
                GL.CullFace(TriangleFace.Front);
                break;
            case CullMode.Back:
                GL.Enable(EnableCap.CullFace);
                GL.CullFace(TriangleFace.Back);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(CullMode), CullMode, null);
        }

        GL.PolygonMode(TriangleFace.FrontAndBack, FillMode == FillMode.Wireframe ? PolygonMode.Line : PolygonMode.Fill);

        // OpenGL states this the other way round: "clamp" means "do not clip".
        Set(EnableCap.DepthClamp, !IsDepthClipEnabled);
        Set(EnableCap.ScissorTest, IsScissorEnabled);
        Set(EnableCap.Multisample, IsMultiSampleEnabled);
        Set(EnableCap.LineSmooth, IsAntialiasedLineEnabled);

        // Pushes filled triangles slightly away from the camera so lines drawn on top of them are not half hidden.
        Set(EnableCap.PolygonOffsetFill, IsPolygonOffsetEnabled);
        if (IsPolygonOffsetEnabled)
        {
            GL.PolygonOffset(1f, 1f);
        }
    }

    internal static GLRasterizerState From(IRasterizerState state)
    {
        return state switch
        {
            null => Default,
            GLRasterizerState glState => glState,
            _ => throw new ArgumentException("The rasterizer state was not created by the OpenGL backend.")
        };
    }

    private static void Set(EnableCap capability, bool enabled)
    {
        if (enabled)
        {
            GL.Enable(capability);
        }
        else
        {
            GL.Disable(capability);
        }
    }
}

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
