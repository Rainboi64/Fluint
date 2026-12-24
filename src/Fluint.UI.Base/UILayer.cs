// 
// UILayer.cs
// 
// Copyright (C) 2023 Yaman Alhalabi

using System.Collections.Generic;
using Fluint.Layer.UI;
using ImGuiNET;

namespace Fluint.UI.Base;

public class UILayer : IUILayer
{
    private readonly ITheme _theme;

    private int _styleVersion = -1;

    public UILayer(ITheme theme)
    {
        _theme = theme;
    }

    public IDictionary<string, IGuiComponent> Controls
    {
        get;
    } = new Dictionary<string, IGuiComponent>();

    public void Render()
    {
        UpdateStyle();

        foreach (var control in Controls.Values)
        {
            control.Tick();
        }
    }

    public void Load()
    {
        UpdateStyle();
    }

    // ImGui keeps its style until somebody changes it, so this only has work to do after the theme changed.
    private void UpdateStyle()
    {
        var theme = _theme.Current;
        if (theme.Version != _styleVersion)
        {
            _styleVersion = theme.Version;
            ImGuiTheme.Apply(ImGui.GetStyle(), theme);
        }
    }
}
