//
// ThemeColor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.UI;

/// <summary>What a colour is for. Everything on the screen asks for one of these and never brings a colour of its own.</summary>
/// <remarks>
///     The surfaces are greys with hardly any colour, so that colour always means something: lavender is the selection and what can be
///     grabbed, orange belongs to somebody else, mint is not built yet, and red, green and blue are the axes and nothing
///     else.
/// </remarks>
public enum ThemeColor
{
    [ThemeRole("#161618", "Behind everything.")]
    Backdrop,

    [ThemeRole("#27272B", "Inside the fields that take text and numbers.")]
    Field,

    [ThemeRole("#1A1A1C", "The background of the views.")]
    Pane,

    [ThemeRole("#1C1C1E", "Lines, lists and panels.")]
    Panel,

    [ThemeRole("#2A2A2E", "Buttons and menus.")]
    Raised,

    [ThemeRole("#343439", "A button under the mouse.")]
    Hover,

    [ThemeRole("#404046", "A button that is held down.")]
    Pressed,

    [ThemeRole("#2B2B2F", "Lines between parts.")]
    Border,

    [ThemeRole("#ECECEE", "Text.")]
    Text,

    [ThemeRole("#A9A9B0", "Labels and hints.")]
    Muted,

    [ThemeRole("#6E6E76", "Barely there: the handle of a panel and other small marks.")]
    Faint,

    [ThemeRole("#B79CF0", "The selection, and what can be grabbed.")]
    Accent,

    [ThemeRole("#7D62C4", "The main button.")]
    AccentFill,

    [ThemeRole("#CDB9F7", "Words in the accent colour under the mouse.")]
    AccentHover,

    [ThemeRole("#6B52B0", "The main button under the mouse, or a slider that is held.")]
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

    [ThemeRole("#9A9AA1", "The lines of objects.")]
    Wire,

    [ThemeRole("#5CC4D6", "Lights, spawn points and the like.")]
    Entity,

    [ThemeRole("#FAFAFA", "The object a click would select.")]
    Hovered,

    [ThemeRole("#A0A0A5", "Faces without a material, in the 3D view.")]
    Surface,

    [ThemeRole("#212124", "The finest of the three grids of the flat views.")]
    GridMinor,

    [ThemeRole("#29292D", "The middle grid of the flat views.")]
    GridMajor,

    [ThemeRole("#36363B", "The coarsest grid of the flat views.")]
    GridCoarse,

    [ThemeRole("#333338", "The grid on the ground of the 3D view.")]
    GroundMinor,

    [ThemeRole("#4A4A51", "Every eighth line of the grid on the ground.")]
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
