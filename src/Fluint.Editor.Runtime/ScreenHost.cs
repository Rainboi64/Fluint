//
// ScreenHost.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.UI;
using Fluint.Layer.Windowing;

namespace Fluint.Runtime;

/// <summary>Shows the chosen <see cref="IEditorScreen" /> in the window, and its new version after the module was replaced.</summary>
/// <remarks>
///     The UI layer keeps every component until the window closes. This one belongs to the host, so it can stay, while the
///     screen behind it comes and goes.
/// </remarks>
internal sealed class ScreenHost : IGuiComponent
{
    // The old editor is still there with --editor classic, until the new one can also import models.
    private const string Default = "map";

    // Weak, because a strong reference would keep the DLL of a replaced version in memory until the next frame.
    private readonly WeakReference<IEditorScreen> _open = new(null);
    private readonly InstancedView<IReadOnlyList<IEditorScreen>> _screens;
    private readonly IWindow _window;

    private ScreenHost(ModulePacket packet, IWindow window)
    {
        _window = window;
        _screens = packet.ViewInstances<IReadOnlyList<IEditorScreen>>(modules =>
            [.. modules.OfType<IEditorScreen>().OrderBy(screen => screen.Name, StringComparer.Ordinal)]);
    }

    public string Name
    {
        get;
        private set;
    }

    /// <param name="packet">Where the screens are registered.</param>
    /// <param name="commandLine"><c>--editor &lt;name&gt;</c> chooses one.</param>
    /// <param name="window">Where to show it.</param>
    public static void Show(ModulePacket packet, IReadOnlyList<string> commandLine, IWindow window)
    {
        var host = new ScreenHost(packet, window);
        host.Name = host.Choose(commandLine);
        host.Screen();
        window.UILayer.Controls.Add("Screen", host);
    }

    public void Begin(string name)
    {
    }

    public void Tick()
    {
        Screen()?.Draw();
    }

    private IEditorScreen Screen()
    {
        var screen = Find(Name);
        if (screen != null && (!_open.TryGetTarget(out var open) || !ReferenceEquals(open, screen)))
        {
            _open.SetTarget(screen);
            screen.Open(_window);
        }

        return screen;
    }

    private IEditorScreen Find(string name)
    {
        return _screens.Value.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private string Choose(IReadOnlyList<string> commandLine)
    {
        var wanted = Default;
        for (var i = 0; i + 1 < commandLine.Count; i++)
        {
            if (string.Equals(commandLine[i], "--editor", StringComparison.OrdinalIgnoreCase))
            {
                wanted = commandLine[i + 1];
            }
        }

        if (Find(wanted) != null)
        {
            return wanted;
        }

        var known = string.Join("\n", _screens.Value.Select(item => $"  --editor {item.Name}   {item.Description}"));
        ConsoleHelper.WriteWarning($"There is no editor \"{wanted}\". There are:\n{known}");
        return Find(Default)?.Name ?? _screens.Value.FirstOrDefault()?.Name
            ?? throw new InvalidOperationException($"No loaded module provides an {nameof(IEditorScreen)}.");
    }
}
