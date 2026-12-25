//
// PanelHandle.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Fluint.Layer.UI;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

/// <summary>
///     What a panel that is alone in its place is moved with, because it has no tab: a short line at its upper edge, which only
///     appears when the mouse comes near.
/// </summary>
internal sealed class PanelHandle(ITheme theme)
{
    // No higher than the empty edge of a panel, so that it never lies on something that can be clicked.
    private static readonly Vector2 Reach = new(72, 8);

    private static readonly Vector2 Line = new(32, 3);

    // From here on it can be seen.
    private const float Near = 28;

    // ImGui moves docked windows with functions that only its own tabs use.
    private static readonly nint Library = NativeLibrary.Load("cimgui", typeof(ImGui).Assembly, null);
    private readonly PointerFunction _window = Function<PointerFunction>("igGetCurrentWindowRead");
    private readonly PointerFunction _node = Function<PointerFunction>("igGetWindowDockNode");
    private readonly MoveFunction _move = Function<MoveFunction>("igStartMouseMovingWindowOrNode");
    private bool _isHot;

    // Whether it was dragged since it was pressed, so that letting go is no click.
    private bool _wasDragged;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint PointerFunction();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MoveFunction(nint window, nint node, [MarshalAs(UnmanagedType.I1)] bool undocks);

    /// <summary>Whether the mouse holds the one that was asked for last.</summary>
    public bool IsHeld
    {
        get;
        private set;
    }

    /// <summary>Whether the mouse was on one of them in the last frame, or holds it.</summary>
    public bool IsTaken
    {
        get;
        private set;
    }

    /// <summary>Right below the one that was asked for last, for a menu.</summary>
    public Vector2 Below
    {
        get;
        private set;
    }

    /// <summary>Before the panels of a frame.</summary>
    public void Begin()
    {
        IsTaken = false;
    }

    /// <summary>In the window of the panel, before what is in it, so that the handle gets the mouse first.</summary>
    /// <returns>Whether it was clicked.</returns>
    public bool Take()
    {
        var (at, before) = (Corner, ImGui.GetCursorScreenPos());
        ImGui.PushClipRect(at, at + Reach, false);
        ImGui.SetCursorScreenPos(at);
        var isClicked = ImGui.InvisibleButton("##handle", Reach, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
        ImGui.PopClipRect();
        (_isHot, IsHeld) = (ImGui.IsItemHovered(), ImGui.IsItemActive());
        IsTaken |= _isHot || IsHeld;
        Below = at + new Vector2(0, Reach.Y);
        _wasDragged = !ImGui.IsItemActivated() && (_wasDragged || (IsHeld && ImGui.IsMouseDragging(ImGuiMouseButton.Left)));
        if (IsHeld && ImGui.IsMouseDragging(ImGuiMouseButton.Left) && _node() is not 0 and var node)
        {
            _move(_window(), node, true);
        }

        ImGui.SetCursorScreenPos(before);
        return isClicked && !_wasDragged;
    }

    /// <summary>In the same window, after what is in it.</summary>
    public void Draw()
    {
        var (window, size) = (ImGui.GetWindowPos(), ImGui.GetWindowSize());
        var isNear = !ImGui.IsMouseDown(ImGuiMouseButton.Left) && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows)
                                                              && ImGui.IsMouseHoveringRect(window, window + size with { Y = Near }, false);
        if (!isNear && !_isHot && !IsHeld)
        {
            return;
        }

        if (_isHot || IsHeld)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var at = Corner + (Reach - Line) / 2;
        var list = ImGui.GetWindowDrawList();
        list.PushClipRect(window, window + size, false);
        list.AddRectFilled(at, at + Line, ImGuiTheme.PackedColorOf(theme.Current[_isHot || IsHeld ? ThemeColor.Text : ThemeColor.Faint]), Line.Y / 2);
        list.PopClipRect();
    }

    private static Vector2 Corner => ImGui.GetWindowPos() + new Vector2(MathF.Round((ImGui.GetWindowSize().X - Reach.X) / 2), 0);

    private static T Function<T>(string name) where T : Delegate
    {
        return Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(Library, name));
    }
}
