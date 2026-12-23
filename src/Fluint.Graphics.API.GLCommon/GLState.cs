//
// GLState.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Graphics.API.Common;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     Turns state descriptions into OpenGL switches. OpenGL has no state objects: blending, depth testing and
///     rasterization are dozens of independent switches on the context, and each one keeps its value until somebody
///     changes it. Every method here sets all the switches its description covers, including the ones that are
///     "off", so the result never depends on what was drawn before.
/// </summary>
internal static class GLState
{
    public static void Apply(BlendState state)
    {
        if (!state.IsBlendEnabled)
        {
            GL.Disable(EnableCap.Blend);
            return;
        }

        GL.Enable(EnableCap.Blend);
        GL.BlendFuncSeparate(Source(state.SourceBlend), Destination(state.DestinationBlend), Source(state.SourceAlphaBlend),
            Destination(state.DestinationAlphaBlend));
        GL.BlendEquationSeparate(Equation(state.BlendOperation), Equation(state.BlendOperationAlpha));
    }

    public static void Apply(DepthStencilState state)
    {
        if (state.IsDepthTestEnabled)
        {
            GL.Enable(EnableCap.DepthTest);
            GL.DepthFunc(state.DepthComparison.ToDepthFunction());
        }
        else
        {
            // With the test off OpenGL also stops writing depth, whatever the mask says. Direct3D behaves the same.
            GL.Disable(EnableCap.DepthTest);
        }

        GL.DepthMask(state.IsDepthWriteEnabled);
        GL.Disable(EnableCap.StencilTest);
    }

    public static void Apply(RasterizerState state)
    {
        // A triangle whose corners run counter-clockwise on screen is front-facing.
        GL.FrontFace(FrontFaceDirection.Ccw);

        switch (state.CullMode)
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
                throw new ArgumentOutOfRangeException(nameof(state), state.CullMode, null);
        }

        GL.PolygonMode(TriangleFace.FrontAndBack, state.FillMode == FillMode.Wireframe ? PolygonMode.Line : PolygonMode.Fill);

        // OpenGL states this the other way round: "clamp" means "do not clip".
        Set(EnableCap.DepthClamp, !state.IsDepthClipEnabled);
        Set(EnableCap.ScissorTest, state.IsScissorEnabled);
        Set(EnableCap.Multisample, state.IsMultiSampleEnabled);
        Set(EnableCap.LineSmooth, state.IsAntialiasedLineEnabled);

        // Pushes filled triangles slightly away from the camera so lines drawn on top of them are not half hidden.
        Set(EnableCap.PolygonOffsetFill, state.IsPolygonOffsetEnabled);
        if (state.IsPolygonOffsetEnabled)
        {
            GL.PolygonOffset(1f, 1f);
        }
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
