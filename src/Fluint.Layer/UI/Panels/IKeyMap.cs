//
// IKeyMap.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>A drawn keyboard over the window that says on every key what it does at this moment. For the main thread only.</summary>
/// <remarks>
///     <para>
///         It takes no key and no click from anybody. Whoever presses a key does what that key always does, and the picture is gone. Only Esc is for the picture alone,
///         so that looking at the keys never gives up what somebody is in the middle of.
///     </para>
///     <para>It has everything from <see cref="IPanelHost.ActionsOf" />, on every frame while it is open, and keeps no list of its own.</para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IKeyMap : IModule
{
    /// <summary>Whether it is on the screen.</summary>
    bool IsOpen
    {
        get;
    }

    /// <summary>Opens it until a key is pressed, or closes it: for a button, a menu, the search or the wheel.</summary>
    void Toggle();

    /// <summary>Closes it. The window does it for Esc, and then lets nobody else hear of that key.</summary>
    void Close();

    /// <summary>Follows its key and the mouse, and draws it. After everything else of the window, on every frame.</summary>
    void Draw(KeyMapFrame frame);
}

/// <summary>What the window knows in this frame.</summary>
/// <param name="Position">The upper left corner of the window.</param>
/// <param name="Size">How large it is.</param>
/// <param name="Panel">The panel whose keys count now: the one with the keyboard, or else the view that was used last.</param>
public sealed record KeyMapFrame(Vector2 Position, Vector2 Size, string Panel)
{
    /// <summary>Whether its key went down in this frame, and nobody else needs that key, such as a text field.</summary>
    public bool IsPressed
    {
        get;
        init;
    }

    /// <summary>Whether its key is down.</summary>
    public bool IsHeld
    {
        get;
        init;
    }

    /// <summary>Which of Cmd, Shift and Alt are down.</summary>
    public KeyModifiers Modifiers
    {
        get;
        init;
    }

    /// <summary>Whether another key went down in this frame that is none of <see cref="Modifiers" />. Only needed while it is open.</summary>
    public bool IsOtherPressed
    {
        get;
        init;
    }

    /// <summary>Whether it goes away and nothing happens, because something more important came up.</summary>
    public bool IsGivenUp
    {
        get;
        init;
    }

    /// <summary>What has to stay readable when it opens, such as <see cref="IPanelOverlays.Lines" />, or null.</summary>
    public (Vector2 Position, Vector2 Size)? Uncovered
    {
        get;
        init;
    }
}
