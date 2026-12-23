//
// Chord.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System.Collections.Generic;

namespace Fluint.Layer.Input;

/// <summary>
///     Evaluates a chord: a set of keys that act together, such as Ctrl+S.
///     <para>
///         A chord is made of <b>modifiers</b> (Ctrl, Shift, Alt, Super) and <b>trigger</b> keys (everything else).
///         Modifiers are read as levels: they only need to be held. The trigger is read as an edge: the chord
///         fires on the one frame the trigger goes down. That is why Ctrl+S works whether you rest your finger on
///         Ctrl for a second first or hit both almost together, and why holding it does not fire it 60 times a
///         second.
///     </para>
///     A chord that has no modifier (S+B) or only modifiers (Ctrl+Shift) treats every key as a trigger, so it
///     fires on the frame its last key goes down, in any order.
/// </summary>
public static class Chord
{
    private static readonly Key[] Modifiers =
    [
        Key.LeftControl, Key.RightControl,
        Key.LeftShift, Key.RightShift,
        Key.LeftAlt, Key.RightAlt,
        Key.LeftSuper, Key.RightSuper
    ];

    public static bool IsModifier(Key key)
    {
        return key is Key.LeftControl or Key.RightControl
            or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt
            or Key.LeftSuper or Key.RightSuper;
    }

    /// <summary>Level: every key of the chord is down right now.</summary>
    public static bool IsHeld(IInputManager input, IReadOnlyList<Key> keys)
    {
        if (input is null || keys is null || keys.Count == 0)
        {
            return false;
        }

        foreach (var key in keys)
        {
            if (!input.IsKeyHeld(key))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Edge: the chord fired this frame. All of its keys are down, one of its trigger keys went down this frame,
    ///     and no modifier outside the chord is held (so Ctrl+Z does not also fire on Ctrl+Shift+Z, and a plain S
    ///     does not fire on Ctrl+S).
    /// </summary>
    public static bool IsJustPressed(IInputManager input, IReadOnlyList<Key> keys)
    {
        if (!IsHeld(input, keys))
        {
            return false;
        }

        var hasTrigger = false;
        foreach (var key in keys)
        {
            hasTrigger |= !IsModifier(key);
        }

        var triggered = false;
        foreach (var key in keys)
        {
            var isTrigger = !hasTrigger || !IsModifier(key);
            triggered |= isTrigger && input.IsKeyJustPressed(key);
        }

        if (!triggered)
        {
            return false;
        }

        foreach (var modifier in Modifiers)
        {
            if (input.IsKeyHeld(modifier) && !Contains(keys, modifier))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Contains(IReadOnlyList<Key> keys, Key key)
    {
        foreach (var candidate in keys)
        {
            if (candidate == key)
            {
                return true;
            }
        }

        return false;
    }
}
