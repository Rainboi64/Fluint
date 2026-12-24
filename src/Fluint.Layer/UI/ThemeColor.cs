//
// ThemeColor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.UI;

/// <summary>What a colour is for. Everything on the screen asks for one of these and never brings a colour of its own.</summary>
/// <remarks>
///     The surfaces are neutral greys, so that colour always means something: purple is the selection and what can be
///     grabbed, orange belongs to somebody else, mint is not built yet, and red, green and blue are the axes and nothing
///     else.
/// </remarks>
public enum ThemeColor
{
    [ThemeRole("#1A1A1A", "Behind everything, and inside text fields.")]
    Backdrop,

    [ThemeRole("#1F1F1F", "The background of the views.")]
    Pane,

    [ThemeRole("#242424", "Tool bar, lists and status bar.")]
    Panel,

    [ThemeRole("#333333", "Buttons and menus.")]
    Raised,

    [ThemeRole("#424242", "A button under the mouse.")]
    Hover,

    [ThemeRole("#525252", "A button that is held down.")]
    Pressed,

    [ThemeRole("#3B3B3B", "Lines between parts.")]
    Border,

    [ThemeRole("#CCCCCC", "Text.")]
    Text,

    [ThemeRole("#9E9E9E", "Labels and hints.")]
    Muted,

    [ThemeRole("#666666", "Barely there: the frame of the active view.")]
    Faint,

    [ThemeRole("#ED6AFF", "The selection, and what can be grabbed.")]
    Accent,

    [ThemeRole("#F392FF", "The main button under the mouse.")]
    AccentHover,

    [ThemeRole("#C94FDB", "The main button while it is held down.")]
    AccentPressed,

    [ThemeRole("#6FD6B4", "Something that is not built yet.")]
    Pending,

    [ThemeRole("#F07A72", "Something that cannot be done.")]
    Problem,

    [ThemeRole("#F2B155", "What somebody else has selected.")]
    Other,

    [ThemeRole("#E5626B", "The x axis (east).")]
    AxisX,

    [ThemeRole("#7DC25F", "The y axis (up).")]
    AxisY,

    [ThemeRole("#5A9CF0", "The z axis (south).")]
    AxisZ,

    [ThemeRole("#9A9A9A", "The lines of objects.")]
    Wire,

    [ThemeRole("#5CC4D6", "Lights, spawn points and the like.")]
    Entity,

    [ThemeRole("#FAFAFA", "The object a click would select.")]
    Hovered,

    [ThemeRole("#A0A0A0", "Faces without a material, in the 3D view.")]
    Surface,

    [ThemeRole("#262626", "The finest of the three grids of the flat views.")]
    GridMinor,

    [ThemeRole("#303030", "The middle grid of the flat views.")]
    GridMajor,

    [ThemeRole("#3D3D3D", "The coarsest grid of the flat views.")]
    GridCoarse,

    [ThemeRole("#424242", "The grid on the ground of the 3D view.")]
    GroundMinor,

    [ThemeRole("#5E5E5E", "Every eighth line of the grid on the ground.")]
    GroundMajor,

    [ThemeRole("#8AC726", "Messages: something worked.")]
    Success,

    [ThemeRole("#FFB333", "Messages: something to look at.")]
    Warning,

    [ThemeRole("#66B8F2", "Messages: something to know.")]
    Information,

    [ThemeRole("#FFCC38", "Messages for people who work on Fluint.")]
    Debug
}
