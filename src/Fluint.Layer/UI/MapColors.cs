//
// MapColors.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.UI;

/// <summary>
///     The colours of the map editor, as part of <see cref="ThemeConfiguration" />. Each one is written like in a web page:
///     <c>#RRGGBB</c>. One that cannot be read counts as its default.
/// </summary>
/// <remarks>
///     The surfaces are quiet greys with a little blue, so that colour always means something: amber is the selection and
///     what can be grabbed, mint is not built yet, violet belongs to somebody else, and red, green and blue are the axes and
///     nothing else.
/// </remarks>
public class MapColors
{
    /// <summary>Behind everything, and inside text fields.</summary>
    public string Backdrop
    {
        get;
        set;
    } = "#101216";

    /// <summary>The background of the views.</summary>
    public string Pane
    {
        get;
        set;
    } = "#16191E";

    /// <summary>Tool bar, lists and status bar.</summary>
    public string Panel
    {
        get;
        set;
    } = "#1C1F25";

    /// <summary>Buttons and menus.</summary>
    public string Raised
    {
        get;
        set;
    } = "#262A32";

    /// <summary>A button under the mouse.</summary>
    public string Hover
    {
        get;
        set;
    } = "#313742";

    /// <summary>A button that is held down.</summary>
    public string Pressed
    {
        get;
        set;
    } = "#3B4250";

    /// <summary>Lines between parts.</summary>
    public string Border
    {
        get;
        set;
    } = "#2A2F38";

    public string Text
    {
        get;
        set;
    } = "#DDE1E8";

    /// <summary>Labels and hints.</summary>
    public string Muted
    {
        get;
        set;
    } = "#8D95A3";

    /// <summary>Barely there: the frame of the active view.</summary>
    public string Faint
    {
        get;
        set;
    } = "#5E6673";

    /// <summary>The selection, and what can be grabbed.</summary>
    public string Accent
    {
        get;
        set;
    } = "#F2B155";

    /// <summary>The main button under the mouse.</summary>
    public string AccentHover
    {
        get;
        set;
    } = "#FFC673";

    /// <summary>The main button while it is held down.</summary>
    public string AccentPressed
    {
        get;
        set;
    } = "#D99A42";

    /// <summary>Something that is not built yet.</summary>
    public string Pending
    {
        get;
        set;
    } = "#6FD6B4";

    /// <summary>Something that cannot be done.</summary>
    public string Problem
    {
        get;
        set;
    } = "#F07A72";

    /// <summary>What somebody else has selected.</summary>
    public string Other
    {
        get;
        set;
    } = "#AE8CFF";

    public string AxisX
    {
        get;
        set;
    } = "#E5626B";

    public string AxisY
    {
        get;
        set;
    } = "#7DC25F";

    public string AxisZ
    {
        get;
        set;
    } = "#5A9CF0";

    /// <summary>The lines of objects.</summary>
    public string Wire
    {
        get;
        set;
    } = "#8C98AB";

    /// <summary>Lights, spawn points and the like.</summary>
    public string Entity
    {
        get;
        set;
    } = "#5CC4D6";

    /// <summary>The object a click would select.</summary>
    public string Hovered
    {
        get;
        set;
    } = "#F7F9FC";

    /// <summary>Faces without a material, in the 3D view.</summary>
    public string Surface
    {
        get;
        set;
    } = "#999EA8";

    /// <summary>The three grids of the flat views, from fine to coarse.</summary>
    public string GridMinor
    {
        get;
        set;
    } = "#1D2127";

    public string GridMajor
    {
        get;
        set;
    } = "#272C34";

    public string GridCoarse
    {
        get;
        set;
    } = "#343B46";

    /// <summary>The grid on the ground of the 3D view.</summary>
    public string GroundMinor
    {
        get;
        set;
    } = "#3A414C";

    public string GroundMajor
    {
        get;
        set;
    } = "#59626F";
}
