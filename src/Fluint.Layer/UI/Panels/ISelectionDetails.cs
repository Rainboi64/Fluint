//
// ISelectionDetails.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>Shows in the Details panel what is selected in one place of the program, such as a box of a script. There is one Details panel for everything.</summary>
/// <remarks>
///     Whoever has something that can be selected brings one of these, and calls <see cref="SelectionDesk.Show" /> whenever the person selects something
///     there. The Details panel then shows that until something is selected somewhere else.
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface ISelectionDetails : IModule
{
    /// <summary>What <see cref="SelectionDesk.Show" /> gets. Never translated.</summary>
    string Source
    {
        get;
    }

    /// <summary>Whether there is anything to show now. When not, the Details panel shows the level.</summary>
    bool HasSomething
    {
        get;
    }

    /// <summary>Shows it, with the same rules as for <see cref="IEditorPanel.Draw" />.</summary>
    void Draw(IPanelUi ui);
}

/// <summary>Where something was selected last. Plain data, so that modules can come and go.</summary>
public sealed class SelectionDesk
{
    /// <summary>The objects of the level that is open.</summary>
    public const string Level = "level";

    /// <summary>See <see cref="ISelectionDetails.Source" />.</summary>
    public string Source
    {
        get;
        private set;
    } = Level;

    /// <summary>
    ///     The place in the level that the person clicked on last to select something, or null. It is on what was selected then, so whoever uses it looks whether
    ///     that is still selected.
    /// </summary>
    public Vector3? Place
    {
        get;
        set;
    }

    /// <summary>Says that the person has just selected something there, or let go of it.</summary>
    public void Show(string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        Source = source;
    }
}
