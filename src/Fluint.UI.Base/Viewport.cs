// 
// Viewport.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;


namespace Fluint.UI.Base;

public class Viewport : IViewport
{
    private readonly IGraphicsDevice _device;
    private Vector2i _size;

    public Viewport(IGraphicsDevice device)
    {
        _device = device;
        _size = new Vector2i(750, 750);
    }

    public string Name
    {
        get;
        private set;
    }

    public void Begin(string name)
    {
        Name = name;
    }

    public void Tick()
    {
        // ImGui expects V=0 at the top of an image. A render target only stores its first row at the top on
        // some graphics APIs (OpenGL keeps it at the bottom), so the device says whether to flip.
        var flip = _device.IsTextureOriginBottomLeft;

        ImGui.Image(SwapChain.TextureView.NativeHandle, new Vector2(Size.X, Size.Y),
                    new Vector2(0, flip ? 1 : 0), new Vector2(1, flip ? 0 : 1));
        OverlayAction?.Invoke();
    }

    public ISwapChain SwapChain
    {
        get;
        set;
    }

    public Vector2i Size
    {
        get => _size;
        set
        {
            _size = value;
            SwapChain.Modify(new SwapChainDescriptor(_size.X, _size.Y, false, false, SwapEffect.Discard));
        }
    }

    public Action OverlayAction
    {
        get;
        set;
    }
}