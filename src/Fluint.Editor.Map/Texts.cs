//
// Texts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;

namespace Fluint.Editor.Map;

/// <summary>The texts of the map editor in the language of the person.</summary>
internal static class Texts
{
    /// <param name="texts">The translations, or null for English.</param>
    /// <param name="name">Without the <c>map.</c> in front.</param>
    /// <param name="english">What it says in English.</param>
    /// <param name="values">What stands for {0}, {1} and so on.</param>
    public static string Text(this ILocalizationManager? texts, string name, string english, params ReadOnlySpan<object> values)
    {
        // Not string.Format: a mistake in a translation must not end the panel.
        var text = texts?.Fetch($"map.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", values[i].ToString());
        }

        return text;
    }

    /// <summary>What a view is called that looks in a direction.</summary>
    public static string NameOf(this ILocalizationManager? texts, LevelView view)
    {
        return view switch
        {
            LevelView.Top => texts.Text("view.top", "Top"),
            LevelView.Bottom => texts.Text("view.bottom", "Bottom"),
            LevelView.Front => texts.Text("view.front", "Front"),
            LevelView.Back => texts.Text("view.back", "Back"),
            LevelView.Left => texts.Text("view.left", "Left"),
            LevelView.Right => texts.Text("view.right", "Right"),
            _ => texts.Text("view.3d", "3D")
        };
    }

    public static string NameOf(this ILocalizationManager? texts, ElementKind kind)
    {
        return kind switch
        {
            ElementKind.Corners => texts.Text("edit.corners", "Corners"),
            ElementKind.Edges => texts.Text("edit.edges", "Edges"),
            _ => texts.Text("edit.faces", "Faces")
        };
    }

    /// <summary>What the arrows around the selection in the 3D view do.</summary>
    public static string ArrowsOf(this ILocalizationManager? texts, MapGizmo gizmo)
    {
        return gizmo switch
        {
            MapGizmo.Move => texts.Text("arrows.move", "Arrows that move"),
            MapGizmo.Rotate => texts.Text("arrows.rotate", "Rings that rotate"),
            _ => texts.Text("arrows.resize", "Handles that resize")
        };
    }

    /// <summary>"4 corners", with the right word for one.</summary>
    public static string Count(this ILocalizationManager? texts, ElementKind kind, int count)
    {
        return (kind, count) switch
        {
            (ElementKind.Corners, 1) => texts.Text("edit.one_corner", "1 corner"),
            (ElementKind.Corners, _) => texts.Text("edit.some_corners", "{0} corners", count),
            (ElementKind.Edges, 1) => texts.Text("edit.one_edge", "1 edge"),
            (ElementKind.Edges, _) => texts.Text("edit.some_edges", "{0} edges", count),
            (_, 1) => texts.Text("edit.one_face", "1 face"),
            _ => texts.Text("edit.some_faces", "{0} faces", count)
        };
    }
}
