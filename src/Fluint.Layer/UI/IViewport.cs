using System;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI;

[Initialization(InitializationMethod.Scoped)]
public interface IViewport : IModule, IGuiComponent
{
    public ISwapChain SwapChain
    {
        get;
        set;
    }

    public Vector2i Size
    {
        get;
        set;
    }

    // Called after ImGui.Image(), while the viewport window is still open.
    // Allows overlays (gizmos, HUD, etc.) to add ImDrawList calls.
    public Action OverlayAction
    {
        get;
        set;
    }
}