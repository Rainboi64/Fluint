//
// PanelKeys.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Input;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

/// <summary>The keys that a canvas is told about.</summary>
internal static class PanelKeys
{
    private static readonly (Key Key, ImGuiKey Native)[] Known = [.. All()];

    public static IReadOnlyList<Key> Pressed()
    {
        List<Key>? pressed = null;
        foreach (var (key, native) in Known)
        {
            if (ImGui.IsKeyPressed(native))
            {
                (pressed ??= []).Add(key);
            }
        }

        return pressed ?? (IReadOnlyList<Key>)[];
    }

    private static IEnumerable<(Key, ImGuiKey)> All()
    {
        for (var i = 0; i < 26; i++)
        {
            yield return (Key.A + i, ImGuiKey.A + i);
        }

        for (var i = 0; i < 10; i++)
        {
            yield return (Key.D0 + i, ImGuiKey._0 + i);
        }

        yield return (Key.Tab, ImGuiKey.Tab);
        yield return (Key.Enter, ImGuiKey.Enter);
        yield return (Key.Enter, ImGuiKey.KeypadEnter);
        yield return (Key.Escape, ImGuiKey.Escape);
        yield return (Key.Space, ImGuiKey.Space);
        yield return (Key.Delete, ImGuiKey.Delete);
        yield return (Key.Backspace, ImGuiKey.Backspace);
        yield return (Key.Left, ImGuiKey.LeftArrow);
        yield return (Key.Right, ImGuiKey.RightArrow);
        yield return (Key.Up, ImGuiKey.UpArrow);
        yield return (Key.Down, ImGuiKey.DownArrow);
    }
}
