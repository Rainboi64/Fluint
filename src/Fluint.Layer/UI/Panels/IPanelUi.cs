//
// IPanelUi.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;

namespace Fluint.Layer.UI.Panels;

/// <summary>The controls that people and agents can both use.</summary>
/// <remarks>
///     <para>
///         <b>Ids.</b> Every control has an id that is unique in its panel; a second one with the same id is an error. The id
///         belongs to what the control changes. A field that shows the name of the selected object has the object in its id
///         (<c>name.42</c>), so that half a word typed for one object cannot end up in the next one, and an agent cannot
///         change another object than the one it has read.
///     </para>
///     <para>
///         <b>Return values.</b> A control returns true when it was used, and the new value is in the variable by then. It
///         does not matter whether that was a person or an agent.
///     </para>
///     <para>
///         <b>Labels.</b> Text on the screen goes through <see cref="Localization.ILocalizationManager" />. Without a label
///         the id is shown as words, and can be translated under the name <c>panel id.control id</c>. An empty label shows none.
///         A hint is shown when the mouse rests on the control.
///     </para>
/// </remarks>
public interface IPanelUi
{
    /// <summary>A small heading above a group of controls.</summary>
    void Heading(string text);

    /// <summary>Text that wraps at the edge. <see cref="ThemeColor.Muted" /> is for hints, <see cref="ThemeColor.Problem" /> for what is wrong.</summary>
    void Text(string text, ThemeColor color = ThemeColor.Text);

    /// <param name="id">Unique in the panel.</param>
    /// <param name="label">What is written on it.</param>
    /// <param name="primary">The one button of a panel that most people want.</param>
    /// <param name="hint">Shown when the mouse rests on it.</param>
    bool Button(string id, string label, bool primary = false, string? hint = null);

    bool Checkbox(string id, ref bool value, string? label = null, string? hint = null);

    /// <summary>A field for a number. An integer type takes only whole numbers.</summary>
    /// <returns>True once, when the person is done typing, so that one entry can be one undo step.</returns>
    bool Number<T>(string id, ref T value, T? min = null, T? max = null, string? label = null, string? hint = null)
        where T : struct, INumber<T>;

    /// <summary>A number between two limits. An integer type takes only whole numbers.</summary>
    /// <returns>True on every frame in which it is moved.</returns>
    bool Slider<T>(string id, ref T value, T min, T max, string? label = null, string? hint = null)
        where T : struct, INumber<T>;

    /// <summary>A field for one line of text.</summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="value">The text.</param>
    /// <param name="label">What is written beside it.</param>
    /// <param name="placeholder">Shown while the field is empty.</param>
    /// <param name="whileTyping">True to report every letter, for a search field. Otherwise it reports once, when the person is done.</param>
    /// <param name="hint">Shown when the mouse rests on it.</param>
    bool TextField(string id, ref string value, string? label = null, string? placeholder = null, bool whileTyping = false, string? hint = null);

    /// <summary>One of several words.</summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="value">The chosen word. It does not have to be one of the choices, for example when nothing is chosen.</param>
    /// <param name="choices">What there is to choose from.</param>
    /// <param name="label">What is written beside it.</param>
    /// <param name="allowOther">True for a text field with suggestions, such as a material that may also be new.</param>
    /// <param name="placeholder">Shown for the empty word: "None", or "Several" when the selected things differ.</param>
    /// <param name="hint">Shown when the mouse rests on it.</param>
    bool Choice(string id, ref string value, IReadOnlyList<string> choices, string? label = null, bool allowOther = false,
        string? placeholder = null, string? hint = null);

    /// <summary>One line of a list or a tree. Rows that are scrolled out of sight cost almost nothing.</summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="label">What is written in it.</param>
    /// <param name="depth">How far it is moved to the right: 0 for a list, and one more for every level of a tree.</param>
    /// <param name="selected">Whether it is highlighted.</param>
    /// <param name="expanded">Whether what is below it is shown, or null when there is nothing below it. The panel leaves out the rows that are folded away.</param>
    /// <param name="hint">Shown when the mouse rests on it.</param>
    RowAction Row(string id, string label, int depth = 0, bool selected = false, bool? expanded = null, string? hint = null);

    /// <summary>
    ///     A free area for what the other controls cannot show, such as a colour wheel or a graph. An agent sees only that it is
    ///     there and its description, so put what can be changed here into another control as well.
    /// </summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="height">In points. It is as wide as the panel, or as its column.</param>
    /// <param name="draw">Called at once. The canvas cannot be used afterwards.</param>
    /// <param name="description">What it shows now, in words, for those who cannot see it.</param>
    void Canvas(string id, float height, Action<ICanvas> draw, string? description = null);

    /// <summary>Puts what follows side by side, all equally wide, until the result is disposed.</summary>
    /// <example><c>using (ui.Columns(2)) { ... }</c></example>
    IDisposable Columns(int count);

    /// <summary>What follows can be seen but not used, by nobody, until the result is disposed.</summary>
    IDisposable Disabled(bool when = true);

    /// <summary>What follows can be used only by a person with mouse and keyboard, until the result is disposed. Agents can see it.</summary>
    /// <remarks>
    ///     Needed around everything that asks for the person's consent, with <b>all</b> fields the answer depends on, and around
    ///     everything that reaches beyond the editor: files, the network, modules, the end of the program.
    /// </remarks>
    IDisposable PersonOnly();
}

/// <summary>What was done to a row.</summary>
public enum RowAction
{
    None,

    /// <summary>A click: only this one.</summary>
    Select,

    /// <summary>A click with Ctrl or Cmd: this one too, or no longer.</summary>
    Add,

    /// <summary>A click with Shift: everything up to this one.</summary>
    Extend,

    /// <summary>A double click. It comes after <see cref="Select" />.</summary>
    Activate,

    /// <summary>A click on the arrow: show or fold away what is below it.</summary>
    Toggle
}
