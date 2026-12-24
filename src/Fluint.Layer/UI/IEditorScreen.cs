//
// IEditorScreen.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Windowing;

namespace Fluint.Layer.UI;

/// <summary>
///     Everything the person sees in the editor window: menus, panels and views.
/// </summary>
/// <remarks>
///     Every class that implements this is found by the module scan. The host shows one of them, chosen with
///     <c>--editor &lt;name&gt;</c>, so a module can bring a screen of its own. All screens are constructed to be able to list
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

    /// <summary>
    ///     The screen is now the one in the window. Called on the main thread: before the first frame, or in the middle of
    ///     a session when the module was replaced by a new version.
    /// </summary>
    void Open(IWindow window);

    /// <summary>Draws the screen with ImGui. Called every frame.</summary>
    void Draw();
}
