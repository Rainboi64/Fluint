//
// IEditorPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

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

    /// <summary>Shows the panel as it is now, and does what was asked of it when a control says so.</summary>
    /// <remarks>
    ///     Called on the main thread, once per frame while the panel is on the screen, and once more whenever an agent reads or
    ///     uses it, also when it is not on the screen. So it must not count frames, and must change something only
    ///     when a control returns that it was used.
    /// </remarks>
    void Draw(IPanelUi ui);
}
