//
// KeyMapContent.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Input;

namespace Fluint.Layer.UI.Panels;

/// <summary>The keys that change what others mean. Cmd and Ctrl are the same, and so are left and right.</summary>
[Flags]
public enum KeyModifiers
{
    None = 0,
    Command = 1,
    Alt = 2,
    Shift = 4
}

/// <summary>One key at this moment.</summary>
/// <param name="Modifiers">What is held with it.</param>
/// <param name="Key">The key itself.</param>
/// <param name="Does">What it does. More than one is a mistake: nobody can know which it is.</param>
public sealed record KeyUse(KeyModifiers Modifiers, Key Key, IReadOnlyList<PanelAction> Does);

/// <summary>What every key does at this moment, from the one list of what can be done.</summary>
public sealed class KeyMapContent
{
    private readonly Dictionary<(KeyModifiers, Key), KeyUse> _uses;

    /// <param name="actions">What <see cref="IPanelHost.ActionsOf" /> says. What cannot be done now, or only while something else is held, is left out.</param>
    public KeyMapContent(IReadOnlyList<PanelAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        _uses = actions.Where(action => action is { Problem: null, Condition: null }).SelectMany(action => action.Keys.Select(stroke => (Place: PlaceOf(stroke), Action: action)))
            .Where(one => one.Place.Key != Key.Unknown).GroupBy(one => one.Place)
            .ToDictionary(same => same.Key, same => new KeyUse(same.Key.Modifiers, same.Key.Key, [.. same.Select(one => one.Action).DistinctBy(action => action.Id)]));
    }

    /// <summary>All keys that do something, in no order.</summary>
    public IReadOnlyCollection<KeyUse> All => _uses.Values;

    /// <summary>The keys that mean two things at this moment.</summary>
    public IReadOnlyList<KeyUse> Clashes => [.. _uses.Values.Where(use => use.Does.Count > 1).OrderBy(use => use.Modifiers).ThenBy(use => use.Key)];

    /// <summary>What a key does, or null when that is nothing.</summary>
    public PanelAction? At(KeyModifiers modifiers, Key key)
    {
        return _uses.TryGetValue((modifiers, key), out var use) ? use.Does[0] : null;
    }

    /// <summary>What is held, and the key that is pressed with it. <see cref="Key.Unknown" /> when several are only held. A modifier alone is the left one.</summary>
    public static (KeyModifiers Modifiers, Key Key) PlaceOf(KeyStroke stroke)
    {
        ArgumentNullException.ThrowIfNull(stroke);
        var (modifiers, pressed) = (KeyModifiers.None, Key.Unknown);
        foreach (var key in stroke.Keys)
        {
            var modifier = ModifierOf(key);
            (modifiers, pressed) = modifier == KeyModifiers.None ? (modifiers, key) : (modifiers | modifier, pressed);
        }

        // Shift alone can do something too, such as going down.
        return pressed == Key.Unknown && stroke.Keys is [var only] ? (KeyModifiers.None, LeftOf(only)) : (modifiers, pressed);
    }

    /// <summary>The left one of two keys that mean the same, or the key itself.</summary>
    public static Key LeftOf(Key key)
    {
        return key switch
        {
            Key.RightShift => Key.LeftShift,
            Key.RightAlt => Key.LeftAlt,
            Key.RightControl => Key.LeftControl,
            Key.RightSuper => Key.LeftSuper,
            _ => key
        };
    }

    /// <summary>Which modifier a key is, or none.</summary>
    public static KeyModifiers ModifierOf(Key key)
    {
        return key switch
        {
            Key.LeftControl or Key.RightControl or Key.LeftSuper or Key.RightSuper => KeyModifiers.Command,
            Key.LeftAlt or Key.RightAlt => KeyModifiers.Alt,
            Key.LeftShift or Key.RightShift => KeyModifiers.Shift,
            _ => KeyModifiers.None
        };
    }
}
