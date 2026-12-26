//
// IEditorPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text.Json;

namespace Fluint.Layer.UI.Panels;

/// <summary>One panel of the editor. Every class that implements this is found by the module scan.</summary>
/// <remarks>
///     A panel says what it shows and never how it is drawn, so Fluint knows every control in it: a person uses them with the
///     mouse and an agent with the commands <c>panel-read</c>, <c>panel-set</c> and <c>panel-press</c>, without the panel doing
///     anything for that. See <c>docs/articles/panels.md</c>.
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IEditorPanel : IModule
{
    /// <summary>Unique and never translated, with the part of the program in front: <c>map.materials</c>.</summary>
    string Id
    {
        get;
    }

    /// <summary>What the person sees on the panel. Goes through <see cref="Localization.ILocalizationManager" />.</summary>
    string Title
    {
        get;
    }

    /// <summary>
    ///     Whether it is a picture that fills the panel up to its edges, such as a view of the level, and not a list of controls.
    ///     One view can take the place of all others for a while.
    /// </summary>
    bool IsView => false;

    /// <summary>
    ///     Whether it has the space of the panels above and below it while the person types in it, and until the mouse is somewhere else
    ///     after that. For a panel that is small beside others and still a place to write.
    /// </summary>
    bool IsTallWhileTyping => false;

    /// <summary>
    ///     Whether it can be open in several places at once. All copies are drawn by this one object, so what belongs to a single copy goes
    ///     into a table by <see cref="IPanelUi.Panel" />, or into <see cref="IPanelUi.State" /> and <see cref="IPanelUi.Note" /> when it
    ///     has to be there again tomorrow.
    /// </summary>
    bool AllowsCopies => false;

    /// <summary>What the person can choose to see in it, such as the directions of a view. Empty when it always shows the same.</summary>
    IReadOnlyList<PanelVariant> Variants => [];

    /// <summary>
    ///     Ids that this panel, or a part of it, had in earlier versions, each with what it is called today:
    ///     <c>map.view#2:front</c>. Layouts that were saved with them open as they were.
    /// </summary>
    IReadOnlyDictionary<string, string> FormerIds => ReadOnlyDictionary<string, string>.Empty;

    /// <summary>What the person sees on a copy with a state. Not called for one without a state, which has the <see cref="Title" />.</summary>
    string TitleOf(JsonElement state)
    {
        foreach (var variant in Variants)
        {
            if (variant.IsIn(state))
            {
                return variant.Title;
            }
        }

        return Title;
    }

    /// <summary>
    ///     What the <see cref="IWheel" /> offers while this panel has the focus: what fits to what is selected in it now. Null for no wheel.
    /// </summary>
    /// <remarks>
    ///     Asked for on every frame while the wheel is open, and by agents, so it only looks and changes nothing. Of two slices in the same place the
    ///     first one is shown.
    /// </remarks>
    /// <param name="panel">The id of the copy of this panel.</param>
    WheelOffer? WheelOf(string panel) => null;

    /// <summary>What the keys do that this panel looks for itself while it has the keyboard, without what is on its wheel.</summary>
    /// <remarks>It is part of the one list of what can be done now, see <see cref="IPanelHost.ActionsOf" />. So it is asked for by a search and not on every frame, and changes nothing.</remarks>
    /// <param name="panel">The id of the copy of this panel.</param>
    IReadOnlyList<PanelAction> ActionsOf(string panel) => [];

    /// <summary>Shows the panel as it is now, and does what was asked of it when a control says so.</summary>
    /// <remarks>
    ///     Called on the main thread, once per frame while the panel is on the screen, and once more whenever an agent reads or
    ///     uses it, also when it is not on the screen. So it must not count frames, and must change something only
    ///     when a control returns that it was used.
    /// </remarks>
    void Draw(IPanelUi ui);
}
