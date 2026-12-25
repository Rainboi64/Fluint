//
// NoPanels.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System.Collections.Generic;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.UI;

namespace Fluint.Windowing.Browser;

/// <summary>A window needs a UI layer. In a page there are no panels yet, so this one draws nothing.</summary>
public sealed class NoPanels : IUILayer
{
    public IDictionary<string, IGuiComponent> Controls
    {
        get;
    } = new Dictionary<string, IGuiComponent>();

    public void Load()
    {
    }

    public void Render()
    {
    }
}
