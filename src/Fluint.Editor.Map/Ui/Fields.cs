//
// Fields.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Ui;

/// <summary>Input fields that report a value once, when the person is done with it, so that one entry is one undo step.</summary>
internal sealed class Fields(Theme theme)
{
    private Palette Palette => theme.Palette;

    /// <summary>A text field over the rest of the line.</summary>
    /// <returns>The new text after Enter, Tab or a click somewhere else; null while nothing was changed.</returns>
    public static string? Text(string id, string value, string placeholder = "", float width = -1)
    {
        var text = value;
        ImGui.SetNextItemWidth(width);
        ImGui.InputTextWithHint(id, placeholder, ref text, 256);
        return ImGui.IsItemDeactivatedAfterEdit() && text != value ? text : null;
    }

    public static float? Number(string id, float value, float width = -1)
    {
        // A comma is what a German or Arabic keyboard has beside the zero.
        return Text(id, Format(value), "", width) is { } text
               && float.TryParse(text.Replace(',', '.').Replace("m", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
               && float.IsFinite(number)
            ? number
            : null;
    }

    /// <summary>Three numbers in one line, each with the colour of its axis.</summary>
    public Vector3? Vector(string id, Vector3 value)
    {
        const float gap = 6;
        Vector3? changed = null;
        var width = MathF.Floor((ImGui.GetContentRegionAvail().X - gap * 2) / 3);
        for (var axis = 0; axis < 3; axis++)
        {
            if (axis > 0)
            {
                ImGui.SameLine(0, gap);
            }

            var at = ImGui.GetCursorScreenPos();
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(20, 4));
            if (Number($"{id}{axis}", value[axis], width) is { } number)
            {
                var result = value;
                result[axis] = number;
                changed = result;
            }

            ImGui.PopStyleVar();
            var list = ImGui.GetWindowDrawList();
            Theme.Text(list, at + new Vector2(7, 6), "xyz"[axis].ToString(), Theme.Color(ColorOf(axis)));
        }

        return changed;
    }

    /// <summary>A field for text with a list of what is in use already.</summary>
    public static string? Choice(string id, string value, string placeholder, System.Collections.Generic.IReadOnlyCollection<string> known)
    {
        var button = ImGui.GetFrameHeight();
        var result = Text(id, value, placeholder, known.Count > 0 ? -button - 4 : -1);
        if (known.Count == 0)
        {
            return result;
        }

        ImGui.SameLine(0, 4);
        if (ImGui.ArrowButton($"{id}list", ImGuiDir.Down))
        {
            ImGui.OpenPopup($"{id}popup");
        }

        if (ImGui.BeginPopup($"{id}popup"))
        {
            foreach (var name in known)
            {
                if (ImGui.Selectable(name.Length == 0 ? placeholder : name, name == value) && name != value)
                {
                    result = name;
                }
            }

            ImGui.EndPopup();
        }

        return result;
    }

    public void Label(string text, float width = 92)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(Palette.Muted));
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
        ImGui.SameLine(width);
    }

    public static string Format(float value)
    {
        // -0 is a leftover of rounding and looks like a mistake.
        return (MathF.Round(value, 3) + 0f).ToString("0.###", CultureInfo.InvariantCulture);
    }

    private uint ColorOf(int axis)
    {
        return Palette.Of(Fluint.Layer.Levels.Map.MapColor.AxisX + axis);
    }
}
