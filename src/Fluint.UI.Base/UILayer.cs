// 
// UILayer.cs
// 
// Copyright (C) 2023 Yaman Alhalabi

using System;
using System.Collections.Generic;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.UI;
using ImGuiNET;

namespace Fluint.UI.Base;

public class UILayer : IUILayer
{
    private readonly ModulePacket _packet;
    private readonly ITheme _theme;

    private UIContext _context;
    private int _styleVersion = -1;
    
    public UILayer(ITheme theme, ModulePacket packet)
    {
        _theme = theme;
        _packet = packet; 
    }
    
    public T SpawnControl<T>() where T : Control
    {
        var control = _packet.CreateInstance<T>();
        _context.Enqueue(() =>
        {
            var name = $"{typeof(T).Name} : {control.GetHashCode()} : {new Random().Next()}";
            control.Begin(name, _context);
            Controls.Add(name, control);
        });
        
        return control;
    }

    public IDictionary<string, IGuiComponent> Controls
    {
        get;
    } = new Dictionary<string, IGuiComponent>();

    public bool Dockspace
    {
        get;
        set;
    } = true;

    public void Render()
    {
        UpdateStyle();
        if(Dockspace)
        {
            ImGui.DockSpaceOverViewport(0, ImGui.GetWindowViewport());
        }

        foreach (var control in Controls.Values)
        {
            control.Tick();
        }
    }

    public void Load()
    {
        UpdateStyle();
    }

    public void InitializeContext(UIContext context)
    {
        _context = context;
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
