//
// EditorScreens.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.UI;

namespace Fluint.Runtime;

/// <summary>Chooses which <see cref="IEditorScreen" /> the window shows.</summary>
internal static class EditorScreens
{
    // The old editor stays the default until the new one can replace it.
    private const string Default = "classic";

    /// <param name="packet">Where the screens are registered.</param>
    /// <param name="commandLine"><c>--editor &lt;name&gt;</c> chooses one.</param>
    public static IEditorScreen Choose(ModulePacket packet, IReadOnlyList<string> commandLine)
    {
        var screens = packet.GetInstances<IEditorScreen>().OrderBy(screen => screen.Name, StringComparer.Ordinal).ToList();
        var wanted = Default;
        for (var i = 0; i + 1 < commandLine.Count; i++)
        {
            if (string.Equals(commandLine[i], "--editor", StringComparison.OrdinalIgnoreCase))
            {
                wanted = commandLine[i + 1];
            }
        }

        var screen = Find(wanted);
        if (screen != null)
        {
            return screen;
        }

        var known = string.Join("\n", screens.Select(item => $"  --editor {item.Name}   {item.Description}"));
        ConsoleHelper.WriteWarning($"There is no editor \"{wanted}\". There are:\n{known}");
        return Find(Default) ?? screens.FirstOrDefault()
            ?? throw new InvalidOperationException($"No loaded module provides an {nameof(IEditorScreen)}.");

        IEditorScreen Find(string name)
        {
            return screens.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        }
    }
}
