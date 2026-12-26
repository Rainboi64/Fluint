//
// SwapChainDescriptor.cs
//
// Copyright (C) 2021 Yaman Alhalabi

namespace Fluint.Layer.Graphics.API;

public class SwapChainDescriptor
{
    public readonly Format ColorFormat;
    public readonly Format DepthStencilFormat;
    public readonly int Height;

    /// <summary>For both targets, see <see cref="ITextureFactory.CreateRenderTarget" />.</summary>
    public readonly int Samples;
    public readonly SwapEffect SwapEffect;
    public readonly int Width;

    public SwapChainDescriptor(int width, int height, bool isWindowed, bool vSync, SwapEffect swapEffect,
        Format colorFormat = Format.R8G8B8A8UNorm, Format depthStencilFormat = Format.D24UnormS8UInt,
        int samples = 1)
    {
        Width = width;
        Height = height;
        SwapEffect = swapEffect;
        ColorFormat = colorFormat;
        DepthStencilFormat = depthStencilFormat;
        Samples = samples;
    }
}
