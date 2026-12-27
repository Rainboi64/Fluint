//
// PanelAction.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Input;

namespace Fluint.Layer.UI.Panels;

/// <summary>One thing that can be done while a panel has the keyboard: what it is called, and which keys do it at this moment.</summary>
/// <remarks>
///     All of them together are the one answer to "what can I do now, and how". The search, an introduction and an agent have it from
///     <see cref="IPanelHost.ActionsOf" />, so nobody keeps a second list.
/// </remarks>
/// <param name="Id">Unique among the others and never translated.</param>
/// <param name="Title">What it is called, in the language of the person.</param>
/// <param name="Run">Does it. Null for what only a hand on the keyboard can do, such as holding a key to move on.</param>
public sealed record PanelAction(string Id, string Title, Action? Run)
{
    /// <summary>One or two words for where there is little room, such as on a key, or null when the <see cref="Title" /> is that short.</summary>
    public string? Short
    {
        get;
        init;
    }

    /// <summary>The name of its key binding, such as <c>map.move</c>, or null. A slice of the wheel with the same <see cref="WheelSlice.Action" /> is the same thing.</summary>
    public string? Binding
    {
        get;
        init;
    }

    /// <summary>What does it without the wheel, the usual one first. Only what works now: a key that somebody else has at this moment is not in it.</summary>
    public IReadOnlyList<KeyStroke> Keys
    {
        get;
        init;
    } = [];

    /// <summary>The keys that lead to it on the wheel, one after the other. Empty when it is not there now.</summary>
    public IReadOnlyList<KeyStroke> OnWheel
    {
        get;
        init;
    } = [];

    /// <summary>Whether it belongs to this moment: to what is selected, to the tool in the hand, to Edit mode. The others are always there.</summary>
    public bool IsForNow
    {
        get;
        init;
    }

    /// <summary>What has to be held or to be the case for its keys, in a few words, or null.</summary>
    public string? Condition
    {
        get;
        init;
    }

    /// <summary>Where else it is, such as the title of a menu, or null.</summary>
    public string? Place
    {
        get;
        init;
    }

    /// <inheritdoc cref="WheelSlice.OtherWords" />
    public string? OtherWords
    {
        get;
        init;
    }

    /// <summary>Why it cannot be done now, or null when it can.</summary>
    public string? Problem
    {
        get;
        init;
    }

    public PanelIcon? Icon
    {
        get;
        init;
    }

    /// <summary>What to show beside it: the key that does it at once, or else the way over the wheel. Each text is one press.</summary>
    public IReadOnlyList<string> Way => Keys.Count > 0 ? [Keys[0].Name] : [.. OnWheel.Select(stroke => stroke.Name)];
}

/// <summary>Keys that are pressed together.</summary>
/// <param name="Name">As a person reads them: <c>Cmd+Z</c>.</param>
/// <param name="Keys">Where they are on the keyboard. Left and right are the same, and so are Ctrl and Cmd.</param>
public sealed record KeyStroke(string Name, IReadOnlyList<Key> Keys)
{
    /// <summary>Some keys with the name that the person knows them by.</summary>
    public static KeyStroke Of(params IReadOnlyList<Key> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        // Most are one key, and the texts of the window ask for them on every frame.
        if (keys is [var one] && KeyMapContent.ModifierOf(one) == KeyModifiers.None)
        {
            return new KeyStroke(KeyNames.OnKeyboard(one), keys);
        }

        var held = keys.Aggregate(KeyModifiers.None, (all, key) => all | KeyMapContent.ModifierOf(key));
        return new KeyStroke(string.Join("+", NamesOf(held).Concat(keys.Where(key => KeyMapContent.ModifierOf(key) == KeyModifiers.None).Select(KeyNames.OnKeyboard))), keys);
    }

    /// <summary>What is written on the keys that are held, in the order in which a person reads them.</summary>
    public static IEnumerable<string> NamesOf(KeyModifiers modifiers)
    {
        (KeyModifiers Which, string Name)[] all = [(KeyModifiers.Command, CommandKey.Name), (KeyModifiers.Alt, "Alt"), (KeyModifiers.Shift, "Shift")];
        return all.Where(one => modifiers.HasFlag(one.Which)).Select(one => one.Name);
    }
}
