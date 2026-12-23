// 
// ToolboxControl.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Layout.Controls;

/// <summary>
///     One button per selectable tool. A click makes that tool the active tool of the current viewport, and
///     the button of the active tool is highlighted.
/// </summary>
public class ToolboxControl : Control
{
    private readonly Color4 _active;
    private readonly Color4 _inactive;
    private readonly IViewportRegistry _viewports;

    private readonly Dictionary<ITool, IImageButton> _imageButtons = [];
    private readonly Dictionary<ITool, (IButton Button, string Label)> _textButtons = [];

    public ToolboxControl(ModulePacket packet, ILocalizationManager localizationManager,
        IConfigurationManager configManager)
    {
        _viewports = packet.GetSingleton<IViewportRegistry>();

        var theme = configManager.Get<ThemeConfiguration>();

        _active = new Color4(theme.ButtonActive.X, theme.ButtonActive.Y, theme.ButtonActive.Z, theme.ButtonActive.W);
        _inactive = new Color4(theme.Button.X, theme.Button.Y, theme.Button.Z, theme.Button.W);

        var container = packet.CreateScoped<IContainer>();
        container.Title = localizationManager.Fetch("toolbox", "Toolbox");
        container.Resizable = false;

        // Always-on tools (camera navigation, shortcuts) are never "the active tool", so they get no button.
        foreach (var tool in packet.GetInstances<ITool>().Where(tool => !tool.AlwaysOn))
        {
            var type = tool.GetType();
            var toolAttribute = type.GetCustomAttributes(true).OfType<ToolAttribute>().FirstOrDefault();
            var label = toolAttribute?.DisplayName ?? type.Name;

            if (toolAttribute is not null && File.Exists(toolAttribute.IconPath))
            {
                var button = packet.CreateScoped<IImageButton>();
                button.Text = label;
                button.Size = new Vector2i(48, 48);
                button.Padding = 0;
                button.Path = toolAttribute.IconPath;
                button.OnClick = () => Activate(tool);

                _imageButtons[tool] = button;
                container.Add(type.Name, button);
            }
            else
            {
                // No icon on disk: fall back to a text button so the tool is still reachable.
                var button = packet.CreateScoped<IButton>();
                button.Text = label;
                button.OnClick = () => Activate(tool);

                _textButtons[tool] = (button, label);
                container.Add(type.Name, button);
            }
        }

        Children.Add(container);
    }

    public override void Tick()
    {
        // Read the active tool every frame instead of caching it: it can change from anywhere (another
        // panel, a shortcut, a different viewport becoming current).
        var activeTool = _viewports.Current?.Tools?.ActiveTool;

        foreach (var (tool, button) in _imageButtons)
        {
            button.BackgroundColor = ReferenceEquals(tool, activeTool) ? _active : _inactive;
        }

        foreach (var (tool, (button, label)) in _textButtons)
        {
            button.Text = ReferenceEquals(tool, activeTool) ? $"> {label} <" : label;
        }

        base.Tick();
    }

    private void Activate(ITool tool)
    {
        // Tools belong to a viewport; the toolbox acts on the one that had focus last.
        _viewports.Current?.Tools?.Activate(tool);
    }
}
