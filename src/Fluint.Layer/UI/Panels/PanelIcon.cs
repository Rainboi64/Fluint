//
// PanelIcon.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>A small picture made of lines, which is sharp on every display and takes the colour of whatever it is on.</summary>
/// <param name="Name">What it shows, in a word. An agent gets this instead of the picture.</param>
/// <param name="Lines">Lines through several points each. 0,0 is the upper left corner of the icon and 1,1 the lower right one.</param>
public sealed record PanelIcon(string Name, IReadOnlyList<IReadOnlyList<Vector2>> Lines)
{
    /// <summary>Filled parts without hollows, drawn on top of the lines.</summary>
    public IReadOnlyList<IReadOnlyList<Vector2>> Areas
    {
        get;
        init;
    } = [];

    /// <summary>How thick the lines are, in points. Null for as thick as suits the size.</summary>
    public float? LineWidth
    {
        get;
        init;
    }
}

/// <summary>One of several things to choose from by their picture.</summary>
/// <param name="Value">What the control reports. Not shown, and never translated.</param>
/// <param name="Label">What is written below the picture.</param>
/// <param name="Icon">The picture.</param>
/// <param name="Hint">Shown when the mouse rests on it.</param>
public sealed record PanelPicture(string Value, string Label, PanelIcon Icon, string? Hint = null);

/// <summary>What a row has besides its text.</summary>
/// <param name="Icon">Before the text.</param>
/// <param name="IconColor">The colour of the icon. A selected row has its own.</param>
/// <param name="IsFaded">For something that is there but cannot be seen, or is switched off.</param>
/// <param name="Mark">A dot at the right.</param>
/// <param name="Button">A button at the right end.</param>
public sealed record RowLook(PanelIcon? Icon = null, ThemeColor IconColor = ThemeColor.Muted, bool IsFaded = false, RowMark? Mark = null,
    RowButton? Button = null)
{
    /// <summary>
    ///     A picture from the graphics card instead of the icon, for a list of tiles, or small in a row that is roomy. Its first row of pixels was given to the card
    ///     first, as with <see cref="ITextureFactory.CreateTexture(int, int)" />. It keeps its shape: a large one covers the whole
    ///     tile and is cut off at its edges, and a small or very long one can be seen as a whole.
    /// </summary>
    public TextureView? Picture
    {
        get;
        init;
    }

    /// <summary>Draws a small picture instead of the icon, for a list of tiles. On every frame, so it only draws what was prepared before.</summary>
    public Action<ICanvas>? Drawing
    {
        get;
        init;
    }

    /// <summary>Behind the label and paler, for what tells two rows of the same name apart. It is the first to be cut off. On a tile it is over the picture.</summary>
    public string? Note
    {
        get;
        init;
    }

    /// <summary>At the right end and paler, such as how many there are.</summary>
    public string? End
    {
        get;
        init;
    }

    /// <summary>The keys that do the same, each press in a small box of its own at the right end.</summary>
    public IReadOnlyList<string> Keys
    {
        get;
        init;
    } = [];

    /// <summary>A small square in this colour at the right end, such as that of a material: 0xRRGGBB. A tile without a picture is filled with it.</summary>
    public uint? Swatch
    {
        get;
        init;
    }

    /// <summary>The letters of the label that are emphasised, by their number from 0 and in order: those that a search was about.</summary>
    public IReadOnlyList<int> Marked
    {
        get;
        init;
    } = [];

    /// <summary>For a roomy row: whether it has a place for <see cref="Picture" />, also while that is not there yet. A tile always has one.</summary>
    public bool HasPicture
    {
        get;
        init;
    }

    /// <summary>With more space above and below, for a short list from which one thing is chosen. With <see cref="HasPicture" /> it is higher still.</summary>
    public bool IsRoomy
    {
        get;
        init;
    }
}

/// <param name="Color">The colour of the dot.</param>
/// <param name="Text">What it means. Shown when the mouse rests on the row.</param>
public sealed record RowMark(ThemeColor Color, string Text);

/// <param name="Icon">What is on it.</param>
/// <param name="Label">What it does, in a word or two. Shown when the mouse rests on it.</param>
/// <param name="IsAlwaysShown">Otherwise only while the mouse is on the row.</param>
public sealed record RowButton(PanelIcon Icon, string Label, bool IsAlwaysShown = false);

/// <summary>One line of a menu.</summary>
/// <param name="Id">What the menu reports. Unique in the menu, and never translated.</param>
/// <param name="Label">What is written there.</param>
/// <param name="Keys">The keys that do the same, as a person reads them, or empty.</param>
/// <param name="IsEnabled">Whether it can be chosen now.</param>
/// <param name="StartsGroup">Whether there is a line above it.</param>
/// <param name="IsPersonOnly">Whether agents can only see it, see <see cref="IPanelUi.PersonOnly" />.</param>
public sealed record PanelMenuItem(string Id, string Label, string Keys = "", bool IsEnabled = true, bool StartsGroup = false, bool IsPersonOnly = false)
{
    /// <summary>Shown when the mouse rests on it, and found by the search of a long menu.</summary>
    public string? Hint
    {
        get;
        init;
    }

    /// <summary>Other words that the search of a long menu finds it with, with spaces between them.</summary>
    public string Words
    {
        get;
        init;
    } = "";

    /// <summary>Whether it has a mark, because it is what is chosen now.</summary>
    public bool IsChosen
    {
        get;
        init;
    }
}
