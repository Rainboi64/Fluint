//
// Panels.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#if CIMGUI
using System;
using System.Numerics;
using ImGuiNET;

namespace Fluint.Browser.Facts;

/// <summary>One frame of Dear ImGui, without anybody who draws it.</summary>
internal static class Panels
{
    public static string Draw()
    {
        ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.DisplaySize = new Vector2(800, 600);
        io.Fonts.GetTexDataAsRGBA32(out IntPtr _, out var width, out var height);
        ImGui.NewFrame();
        ImGui.Begin("Fluint");
        ImGui.Text("Hello");
        ImGui.Button("A button");
        ImGui.End();
        ImGui.Render();
        var data = ImGui.GetDrawData();
        return $"version {ImGui.GetVersion()}, letters in {width}x{height}, {data.TotalVtxCount} corners in {data.CmdListsCount} lists";
    }
}
#endif
