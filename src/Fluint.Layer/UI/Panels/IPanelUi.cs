//
// IPanelUi.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Fluint.Layer.UI.Nodes;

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
    /// <summary>The id of the copy of the panel that is shown: that of the panel itself, or <c>map.view#2</c>. See <see cref="IEditorPanel.AllowsCopies" />.</summary>
    string Panel
    {
        get;
    }

    /// <summary>What was chosen for this copy, or null. Part of the layout: it is saved and undone with it, and changed with <see cref="IPanelLayout.Change" />.</summary>
    JsonElement? State
    {
        get;
    }

    /// <summary>
    ///     Something small that this copy wants to know again tomorrow, such as how far it was scrolled. It is kept with the layout, but
    ///     changing it is no change of the layout: nobody is told, and undo does not touch it.
    /// </summary>
    JsonElement? Note
    {
        get;
        set;
    }

    /// <summary>
    ///     Whether the control that was used last is being dragged and has reported another value of the same drag before. What
    ///     follows from this one then belongs to the same undo step.
    /// </summary>
    /// <example><c>if (ui.Slider("height", ref height, 0, 10)) { Change(height, amend: ui.IsContinuing); }</c></example>
    bool IsContinuing
    {
        get;
    }

    /// <summary>Whether the person is typing in the control that was shown last. Never for an agent.</summary>
    bool HasKeyboard
    {
        get;
    }

    /// <summary>A small heading above a group of controls.</summary>
    /// <param name="text">What it says.</param>
    /// <param name="main">True for the name of what the whole panel shows, at the top of it.</param>
    /// <param name="note">A few quieter words behind it, such as where it belongs.</param>
    void Heading(string text, bool main = false, string? note = null);

    /// <summary>The name of a whole screen, in larger letters, for a panel that fills the window.</summary>
    void Title(string text);

    /// <summary>Text that wraps at the edge. <see cref="ThemeColor.Muted" /> is for hints, <see cref="ThemeColor.Problem" /> for what is wrong.</summary>
    void Text(string text, ThemeColor color = ThemeColor.Text);

    /// <param name="id">Unique in the panel.</param>
    /// <param name="label">What is written on it.</param>
    /// <param name="primary">The one button of a panel that most people want.</param>
    /// <param name="hint">Shown when the mouse rests on it.</param>
    /// <param name="icon">Shown instead of the label, which is then the hint.</param>
    bool Button(string id, string label, bool primary = false, string? hint = null, PanelIcon? icon = null);

    bool Checkbox(string id, ref bool value, string? label = null, string? hint = null);

    /// <summary>A field for a number, or a sum such as <c>2.5+0.25</c>. An integer type takes only whole numbers. With a step, dragging the label changes the value too.</summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="value">The number.</param>
    /// <param name="min">The lowest it can be.</param>
    /// <param name="max">The highest it can be.</param>
    /// <param name="label">What is written beside it.</param>
    /// <param name="hint">Shown when the mouse rests on it.</param>
    /// <param name="step">How much one point of a drag changes. Null when it can only be typed.</param>
    /// <param name="unit">Such as "m". It can be typed after the number, and an agent is told.</param>
    /// <returns>
    ///     True once when the person is done typing, so that one entry can be one undo step. While they drag, true whenever the
    ///     value is another one; see <see cref="IsContinuing" />.
    /// </returns>
    bool Number<T>(string id, ref T value, T? min = null, T? max = null, string? label = null, string? hint = null, T? step = null, string? unit = null)
        where T : struct, INumber<T>;

    /// <summary>
    ///     Numbers side by side in one line, each with a letter in front that it can be dragged by. They can belong to several things at
    ///     once: where those differ there is a dash, and <c>+1</c> or <c>*2</c> changes each from where it is.
    /// </summary>
    /// <param name="id">Unique in the panel, for the whole line.</param>
    /// <param name="numbers">What stands in it, from left to right.</param>
    /// <param name="label">What is written above it, or an empty text for nothing.</param>
    /// <returns>
    ///     The one that was used, by its place from 0, and what to do to the value of each thing; or null. While it is dragged that comes
    ///     again and again; see <see cref="IsContinuing" />. Limits are for whoever applies it to things that differ.
    /// </returns>
    (int Number, NumberChange Change)? Numbers(string id, IReadOnlyList<PanelNumber> numbers, string? label = null);

    /// <summary>Three numbers in one line, with x, y and z in the colours of their axes. Each can be dragged by its letter.</summary>
    /// <remarks>An agent sees three numbers with the ids <c>id.x</c>, <c>id.y</c> and <c>id.z</c>.</remarks>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="value">The numbers.</param>
    /// <param name="label">What is written above it.</param>
    /// <param name="min">The lowest each can be.</param>
    /// <param name="step">How much one point of a drag changes.</param>
    /// <param name="unit">Such as "m".</param>
    /// <param name="hint">Shown when the mouse rests on it.</param>
    /// <returns>As <see cref="Number{T}" />.</returns>
    bool Vector(string id, ref Mathematics.Vector3 value, string? label = null, float? min = null, float step = 0.05f, string? unit = null,
        string? hint = null);

    /// <summary>A number between two limits. An integer type takes only whole numbers.</summary>
    /// <returns>True on every frame in which it is moved. See <see cref="IsContinuing" />.</returns>
    bool Slider<T>(string id, ref T value, T min, T max, string? label = null, string? hint = null)
        where T : struct, INumber<T>;

    /// <summary>A field for one line of text.</summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="value">The text.</param>
    /// <param name="label">What is written beside it.</param>
    /// <param name="placeholder">Shown while the field is empty.</param>
    /// <param name="whileTyping">True to report every letter, for a search field. Otherwise it reports once, when the person is done.</param>
    /// <param name="hint">Shown when the mouse rests on it.</param>
    /// <param name="focus">True on the one frame on which the person should be able to type into it at once.</param>
    bool TextField(string id, ref string value, string? label = null, string? placeholder = null, bool whileTyping = false, string? hint = null,
        bool focus = false);

    /// <summary>A field for a message, such as in a chat. Enter sends it, and the person can go on writing at once.</summary>
    /// <remarks>For an agent, setting it is the same as writing it and pressing Enter.</remarks>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="text">What is written so far, always up to date. Empty it when the message was sent.</param>
    /// <param name="placeholder">Shown while the field is empty.</param>
    /// <returns>True when Enter was pressed. Clicking somewhere else sends nothing.</returns>
    bool Compose(string id, ref string text, string? placeholder = null);

    /// <summary>
    ///     A large field to search with, at the top of what it finds. The person never has to leave it: it says when a key was pressed that
    ///     moves through the results.
    /// </summary>
    /// <remarks>For an agent, setting it is the same as typing. It chooses a result by pressing that.</remarks>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="text">What is written so far, always up to date.</param>
    /// <param name="placeholder">Shown while the field is empty.</param>
    /// <param name="focus">True on the one frame on which the person should be able to type into it at once.</param>
    /// <param name="small">True for one as high as other fields, above a list that is there also without a search.</param>
    SearchKey Search(string id, ref string text, string? placeholder = null, bool focus = false, bool small = false);

    /// <summary>Words that can be clicked, without the look of a button.</summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="text">What it says. It stays on one line.</param>
    /// <param name="color">The colour of the words.</param>
    /// <param name="hint">Shown when the mouse rests on it.</param>
    bool Link(string id, string text, ThemeColor color = ThemeColor.Accent, string? hint = null);

    /// <summary>A field for something nobody may see, such as an API key. It shows dots and forgets what was typed.</summary>
    /// <remarks>Always for the person only: an agent sees that there is such a field, but never what is in it.</remarks>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="value">What was typed, once. Hand it to <see cref="Secrets.ISecrets" /> at once and keep it nowhere.</param>
    /// <param name="label">What is written beside it.</param>
    /// <param name="placeholder">Shown while the field is empty. Say that Enter ends it.</param>
    /// <returns>True when Enter was pressed.</returns>
    bool Secret(string id, out string value, string? label = null, string? placeholder = null);

    /// <summary>One of several words.</summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="value">The chosen word. It does not have to be one of the choices, for example when nothing is chosen.</param>
    /// <param name="choices">What there is to choose from.</param>
    /// <param name="label">What is written beside it.</param>
    /// <param name="allowOther">True for a text field with suggestions, such as a material that may also be new.</param>
    /// <param name="placeholder">Shown for the empty word: "None", or "Several" when the selected things differ.</param>
    /// <param name="hint">Shown when the mouse rests on it.</param>
    /// <param name="open">True for a few short words that all stand beside each other, instead of a list that opens.</param>
    bool Choice(string id, ref string value, IReadOnlyList<string> choices, string? label = null, bool allowOther = false,
        string? placeholder = null, string? hint = null, bool open = false);

    /// <summary>A colour: a square that opens a picker, and a field to type or paste #RRGGBB into.</summary>
    /// <remarks>An agent sees its value as #RRGGBB and sets it the same way.</remarks>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="value">Red, green and blue, one byte each: 0xRRGGBB.</param>
    /// <param name="label">What is written beside it.</param>
    /// <param name="hint">Shown when the mouse rests on it.</param>
    /// <returns>True once for a typed colour, and on every change while the picker is dragged; see <see cref="IsContinuing" />.</returns>
    bool Color(string id, ref uint value, string? label = null, string? hint = null);

    /// <summary>One of several things that are easier to tell apart by a picture than by a word.</summary>
    /// <remarks>An agent sees a choice between the values.</remarks>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="value">The <see cref="PanelPicture.Value" /> of the chosen one.</param>
    /// <param name="choices">What there is to choose from.</param>
    /// <param name="label">What is written above it.</param>
    /// <param name="columns">How many are side by side.</param>
    bool Pictures(string id, ref string value, IReadOnlyList<PanelPicture> choices, string? label = null, int columns = 3);

    /// <summary>
    ///     A list that scrolls by itself and takes the rest of the panel. Only the rows that can be seen are asked for, so it is as
    ///     fast with thousands of them. An agent gets all.
    /// </summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="count">How many rows there are.</param>
    /// <param name="row">Shows one of them, by its number from 0, with exactly one call of <see cref="Row" />.</param>
    /// <param name="reveal">
    ///     A row to scroll to, and why: when the text is another one than on the last frame, the row is brought into sight. Null
    ///     for none.
    /// </param>
    /// <param name="tile">
    ///     How wide a tile is, in points, to show the rows side by side as tiles with a large picture and the label below it. 0 for rows.
    /// </param>
    /// <returns>True when the free space below the rows was clicked, which usually means "select nothing".</returns>
    bool List(string id, int count, Action<int> row, (int Row, string Reason)? reveal = null, float tile = 0);

    /// <summary>One line of a list or a tree. Rows that are scrolled out of sight cost almost nothing.</summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="label">What is written in it.</param>
    /// <param name="depth">How far it is moved to the right: 0 for a list, and one more for every level of a tree.</param>
    /// <param name="selected">Whether it is highlighted.</param>
    /// <param name="expanded">Whether what is below it is shown, or null when there is nothing below it. The panel leaves out the rows that are folded away.</param>
    /// <param name="hint">Shown when the mouse rests on it.</param>
    /// <param name="look">An icon, a mark, and a button at the end.</param>
    RowAction Row(string id, string label, int depth = 0, bool selected = false, bool? expanded = null, string? hint = null, RowLook? look = null);

    /// <summary>A menu that opens where the mouse is, usually after a right click. It takes no space while it is closed.</summary>
    /// <remarks>
    ///     An agent does not open it: it sees every item as a control of its own with the id <c>id.item</c>, and presses that.
    /// </remarks>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="open">True on the frame on which it should open, for example when <see cref="Row" /> returned <see cref="RowAction.Menu" />.</param>
    /// <param name="items">Asked for only while the menu is open or an agent reads the panel.</param>
    /// <param name="search">
    ///     For a long menu: what is written in an empty field on top of it. The person types a part of a name, and Enter takes the
    ///     first item that is left. Null for a menu without it.
    /// </param>
    /// <returns>The <see cref="PanelMenuItem.Id" /> of the item that was chosen, or null.</returns>
    string? Menu(string id, bool open, Func<IReadOnlyList<PanelMenuItem>> items, string? search = null);

    /// <summary>
    ///     Lines of the panel in the menu of the place it is in, which says what the place shows and divides and closes it. For a panel
    ///     that has a name of its own in its corner, so that there is one menu there and not two.
    /// </summary>
    /// <remarks>Call it on every frame: the person can open the menu without the panel. An agent sees the lines as those of a <see cref="Menu" />.</remarks>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="title">What the lines are about, in a word. They are behind it.</param>
    /// <param name="open">True on the frame on which the panel itself opens the menu.</param>
    /// <param name="items">See <see cref="Menu" />.</param>
    /// <returns>The <see cref="PanelMenuItem.Id" /> of the item of the panel that was chosen, or null.</returns>
    string? PlaceMenu(string id, string title, bool open, Func<IReadOnlyList<PanelMenuItem>> items)
    {
        return Menu(id, open, items);
    }

    /// <summary>
    ///     Controls and texts of any height that scroll, with others below that always stay in sight. Takes the rest of the panel, so
    ///     it comes last. While the person is at the end, it stays at the end when more is added.
    /// </summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="content">Shows what scrolls. All of it is shown on every frame, so for many equal things use <see cref="List" />.</param>
    /// <param name="below">Shows what stays below.</param>
    /// <param name="end">When this is another text than on the last frame, it scrolls to the end.</param>
    void Scroll(string id, Action content, Action below, string? end = null);

    /// <summary>
    ///     Two parts side by side that take the rest of the panel: one for the thing itself, such as a <see cref="Canvas" />, and a
    ///     narrow one at the right for what belongs to it, which scrolls by itself. In a narrow panel that one is below.
    /// </summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="width">How wide the narrow part is, in points.</param>
    /// <param name="main">Shows the main part.</param>
    /// <param name="side">Shows the narrow part.</param>
    /// <param name="first">Whether the narrow part comes first: at the left, or above.</param>
    void Side(string id, float width, Action main, Action side, bool first = false);

    /// <summary>The person can pick up the control that was shown last, and take it to another one, also in another panel.</summary>
    /// <remarks>
    ///     <para>
    ///         For a <see cref="Row" />, a <see cref="Button" /> or a <see cref="Canvas" />. A press that became a drag is no click any more. Fluint draws what is at
    ///         the mouse, and Esc puts it back.
    ///     </para>
    ///     <para>An agent sees what a control offers, and takes it to another one with <c>panel-drop</c>.</para>
    /// </remarks>
    /// <param name="item">What it is.</param>
    /// <param name="isQuiet">
    ///     The mouse is dragging the control for something else too, as a view does when it moves an object. Then nothing is picked up until the mouse is
    ///     over a control that takes it.
    /// </param>
    /// <returns>Whether the person has it in the hand now.</returns>
    /// <example><c>ui.Row(id, name); ui.Offer(new PanelDrag(PanelDrag.File, path, name));</c></example>
    bool Offer(PanelDrag item, bool isQuiet = false);

    /// <summary>The control that was shown last takes what is dropped on it: a <see cref="Row" />, <see cref="Button" />, <see cref="Canvas" /> or <see cref="List" />.</summary>
    /// <remarks>
    ///     When a row and the list around it both take something, the row is asked first, and the list only when the row did not want it.
    /// </remarks>
    /// <param name="ask">
    ///     Asked on every frame while something is held over the control, and once more before it is dropped. Null when it is
    ///     nothing for this control. This is also the place to show what would happen.
    /// </param>
    /// <returns>What was dropped, on the one frame on which it was. Never something that <paramref name="ask" /> refused.</returns>
    PanelDrop? Accept(Func<PanelDrop, DropAnswer?> ask);

    /// <summary>
    ///     A free area for what the other controls cannot show, such as a colour wheel or a graph. An agent sees only that it is
    ///     there and its description, so put what can be changed here into another control as well.
    /// </summary>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="height">In points, or 0 for the rest of the panel. It is as wide as the panel, or as its column.</param>
    /// <param name="draw">Called at once. The canvas cannot be used afterwards.</param>
    /// <param name="description">What it shows now, in words, for those who cannot see it.</param>
    void Canvas(string id, float height, Action<ICanvas> draw, string? description = null);

    /// <summary>
    ///     A drawing of boxes with wires between them that takes the rest of the panel: moved, zoomed, selected, wired and typed into like everywhere else.
    ///     It changes nothing but <paramref name="view" />, and says what the person wants.
    /// </summary>
    /// <remarks>
    ///     An agent sees a row for every box, which it can select, and a field for every value that is typed on a pin, with the ids <c>id.box</c> and
    ///     <c>id.box.pin</c>. To lay a wire it needs a command. <see cref="Accept" /> can follow; <see cref="NodeView.ToDrawing" /> says where something was
    ///     dropped.
    /// </remarks>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="graph">What there is. The same object as before when nothing has changed.</param>
    /// <param name="view">What is seen and selected.</param>
    /// <param name="live">What is going on in it, or null.</param>
    /// <returns>What the person has done in this frame. Mostly nothing.</returns>
    IReadOnlyList<NodeAction> Nodes(string id, NodeGraph graph, NodeView view, NodeLive? live = null);

    /// <summary>
    ///     Puts the control that follows onto the canvas that was shown last, until the result is disposed: a number that belongs to a
    ///     line of a drawing. It looks like a part of the drawing until the mouse is on it. An agent sees it like any other control.
    /// </summary>
    /// <param name="center">Where its middle is on the canvas, in points.</param>
    /// <param name="width">How wide it is.</param>
    IDisposable On(Mathematics.Vector2 center, float width);

    /// <summary>Puts what follows side by side, all equally wide, until the result is disposed.</summary>
    /// <example><c>using (ui.Columns(2)) { ... }</c></example>
    IDisposable Columns(int count);

    /// <summary>Puts what follows side by side, with these parts of the width: 3 and 1 for a wide one and a narrow one.</summary>
    IDisposable Columns(params ReadOnlySpan<float> parts);

    /// <summary>What is shown until it is disposed belongs together, and has a thin line around it.</summary>
    /// <param name="filled">On a plate of its own and a little to the right, as for what somebody has said.</param>
    IDisposable Card(bool filled = false);

    /// <summary>
    ///     Puts what follows side by side, each as wide as it needs, until the result is disposed. What does not fit goes to the next
    ///     line. A field takes the rest of its line. For buttons, texts and fields.
    /// </summary>
    IDisposable Line();

    /// <summary>What follows can be seen but not used, by nobody, until the result is disposed.</summary>
    IDisposable Disabled(bool when = true);

    /// <summary>What follows can be used only by a person with mouse and keyboard, until the result is disposed. Agents can see it.</summary>
    /// <remarks>
    ///     Needed around everything that asks for the person's consent, with <b>all</b> fields the answer depends on, and around
    ///     everything that reaches beyond the editor: files, the network, modules, the end of the program.
    /// </remarks>
    IDisposable PersonOnly();
}

/// <summary>What was done in a <see cref="IPanelUi.Search" />.</summary>
public enum SearchKey
{
    None,

    /// <summary>The text is another one.</summary>
    Typed,

    /// <summary>To the result above.</summary>
    Up,

    /// <summary>To the result below.</summary>
    Down,

    /// <summary>Take the chosen result.</summary>
    Enter,

    /// <summary>Enter with Ctrl or Cmd.</summary>
    CommandEnter,

    /// <summary>Enter with Shift.</summary>
    ShiftEnter,

    /// <summary>Backspace in an empty field: one step back.</summary>
    Back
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
    Toggle,

    /// <summary>A click on the <see cref="RowLook.Button" />.</summary>
    Button,

    /// <summary>A right click, which usually selects the row and opens a menu, see <see cref="IPanelUi.Menu" />.</summary>
    Menu
}
