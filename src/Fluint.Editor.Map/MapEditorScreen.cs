//
// MapEditorScreen.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.UI;
using Fluint.Layer.Windowing;

namespace Fluint.Editor.Map;

/// <summary>The map editor as a screen: what Fluint shows unless <c>--editor</c> says otherwise.</summary>
/// <remarks>
///     It gets the packet and not its parts, because all screens are constructed to be able to list them, also in a program
///     without a window. What needs the graphics device is created when the screen is opened.
/// </remarks>
public sealed class MapEditorScreen(ModulePacket packet) : IEditorScreen, IDisposable
{
    private MapWindow? _map;
    private IWindow? _window;

    public string Name => "map";

    public string Description => "The new level editor: top, front, side and 3D views, blocks and entities.";

    public void Open(IWindow window)
    {
        _window = window;
        window.UILayer.Dockspace = false;
        _map = packet.CreateInstance<MapWindow>();
    }

    public void Draw()
    {
        _map?.Draw(_window!);
    }

    public void Dispose()
    {
        _map?.Dispose();
        _map = null;
    }
}
