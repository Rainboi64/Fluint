//
// IEditorScreen.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.UI;

/// <summary>
///     Everything the person sees in the editor window: menus, panels and views.
/// </summary>
/// <remarks>
///     Every class that implements this is found by the module scan. The host shows one of them, chosen with
///     <c>--editor &lt;name&gt;</c>, so a new editor can grow beside the old one. All screens are constructed to be able to list
///     them, and only one is opened: do the work in <see cref="Open" />, not in the constructor.
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IEditorScreen : IModule
{
    /// <summary>The word after <c>--editor</c>: lowercase and unique, for example <c>map</c>.</summary>
    string Name
    {
        get;
    }

    /// <summary>One line for the list of screens.</summary>
    string Description
    {
        get;
    }

    /// <summary>Puts the screen into the window. Called once, before the first frame.</summary>
    void Open(IUILayer layer);
}
