//
// ThemeColor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.UI;

/// <summary>What a colour is for. Everything on the screen asks for one of these and never brings a colour of its own.</summary>
/// <remarks>
///     The surfaces are quiet greys with a little blue, so that colour always means something: amber is the selection and
///     what can be grabbed, mint is not built yet, violet belongs to somebody else, and red, green and blue are the axes and
///     nothing else.
/// </remarks>
public enum ThemeColor
{
    [ThemeRole("#101216", "Behind everything, and inside text fields.")]
    Backdrop,

    [ThemeRole("#16191E", "The background of the views.")]
    Pane,

    [ThemeRole("#1C1F25", "Tool bar, lists and status bar.")]
    Panel,

    [ThemeRole("#262A32", "Buttons and menus.")]
    Raised,

    [ThemeRole("#313742", "A button under the mouse.")]
    Hover,

    [ThemeRole("#3B4250", "A button that is held down.")]
    Pressed,

    [ThemeRole("#2A2F38", "Lines between parts.")]
    Border,

    [ThemeRole("#DDE1E8", "Text.")]
    Text,

    [ThemeRole("#8D95A3", "Labels and hints.")]
    Muted,

    [ThemeRole("#5E6673", "Barely there: the frame of the active view.")]
    Faint,

    [ThemeRole("#F2B155", "The selection, and what can be grabbed.")]
    Accent,

    [ThemeRole("#FFC673", "The main button under the mouse.")]
    AccentHover,

    [ThemeRole("#D99A42", "The main button while it is held down.")]
    AccentPressed,

    [ThemeRole("#6FD6B4", "Something that is not built yet.")]
    Pending,

    [ThemeRole("#F07A72", "Something that cannot be done.")]
    Problem,

    [ThemeRole("#AE8CFF", "What somebody else has selected.")]
    Other,

    [ThemeRole("#E5626B", "The x axis (east).")]
    AxisX,

    [ThemeRole("#7DC25F", "The y axis (up).")]
    AxisY,

    [ThemeRole("#5A9CF0", "The z axis (south).")]
    AxisZ,

    [ThemeRole("#8C98AB", "The lines of objects.")]
    Wire,

    [ThemeRole("#5CC4D6", "Lights, spawn points and the like.")]
    Entity,

    [ThemeRole("#F7F9FC", "The object a click would select.")]
    Hovered,

    [ThemeRole("#999EA8", "Faces without a material, in the 3D view.")]
    Surface,

    [ThemeRole("#1D2127", "The finest of the three grids of the flat views.")]
    GridMinor,

    [ThemeRole("#272C34", "The middle grid of the flat views.")]
    GridMajor,

    [ThemeRole("#343B46", "The coarsest grid of the flat views.")]
    GridCoarse,

    [ThemeRole("#3A414C", "The grid on the ground of the 3D view.")]
    GroundMinor,

    [ThemeRole("#59626F", "Every eighth line of the grid on the ground.")]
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
