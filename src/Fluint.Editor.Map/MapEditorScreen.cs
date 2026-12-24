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
    private IWindow? _window;

    /// <summary>What is on the screen, for the panels. Null while this screen is not the one that is shown.</summary>
    internal MapWindow? Map
    {
        get;
        private set;
    }

    public string Name => "map";

    public string Description => "The level editor: as many views from any direction as you like, blocks and entities.";

    public void Open(IWindow window)
    {
        _window = window;
        Map = packet.CreateInstance<MapWindow>();
    }

    public void Draw()
    {
        Map?.Draw(_window!);
    }

    public void Dispose()
    {
        Map?.Dispose();
        Map = null;
    }
}
