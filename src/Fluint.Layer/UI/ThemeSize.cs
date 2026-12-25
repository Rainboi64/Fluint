//
// ThemeSize.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.UI;

/// <summary>Paddings, roundings and the like, in points. Two numbers are across and down.</summary>
public enum ThemeSize
{
    [ThemeRole("12 12", "Space between the edge of a window and what is in it.", Maximum = 60)]
    WindowPadding,

    [ThemeRole("5", "Corners of windows.", Maximum = 30)]
    WindowRounding,

    [ThemeRole("5", "Corners of parts of a window.", Maximum = 30)]
    ChildRounding,

    [ThemeRole("5", "Corners of menus.", Maximum = 30)]
    PopupRounding,

    [ThemeRole("8 4", "Space around the text of buttons and fields.", Maximum = 30)]
    FramePadding,

    [ThemeRole("5", "Corners of buttons and fields.", Maximum = 30)]
    FrameRounding,

    [ThemeRole("8 6", "Space between two things.", Maximum = 40)]
    ItemSpacing,

    [ThemeRole("6 4", "Space between the parts of one thing, such as a box and its label.", Maximum = 40)]
    ItemInnerSpacing,

    [ThemeRole("16", "How far the inside of a tree is moved to the right.", Maximum = 60)]
    IndentSpacing,

    [ThemeRole("10", "Width of scroll bars.", Minimum = 4, Maximum = 40)]
    ScrollbarSize,

    [ThemeRole("5", "Corners of scroll bars.", Maximum = 30)]
    ScrollbarRounding,

    [ThemeRole("12", "Shortest handle of a slider or scroll bar.", Minimum = 4, Maximum = 60)]
    GrabMinSize,

    [ThemeRole("5", "Corners of those handles.", Maximum = 30)]
    GrabRounding,

    [ThemeRole("5", "Corners of tabs.", Maximum = 30)]
    TabRounding,

    [ThemeRole("0", "Line around windows.", Maximum = 4)]
    WindowBorderSize,

    [ThemeRole("1", "Line around menus.", Maximum = 4)]
    PopupBorderSize
}
