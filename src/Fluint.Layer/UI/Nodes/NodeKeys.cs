//
// NodeKeys.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Input;
using Fluint.Layer.UI.Panels;

namespace Fluint.Layer.UI.Nodes;

/// <summary>The keys of every drawing of boxes, in one table. <see cref="IPanelUi.Nodes" /> follows them, and whoever shows keys has them from here.</summary>
public static class NodeKeys
{
    private static readonly (NodeOrder Order, KeyModifiers Held, Key Key)[] Orders =
    [
        (NodeOrder.Delete, KeyModifiers.None, Key.Delete), (NodeOrder.Delete, KeyModifiers.None, Key.Backspace), (NodeOrder.Delete, KeyModifiers.None, Key.X),
        (NodeOrder.Copy, KeyModifiers.Command, Key.C), (NodeOrder.Cut, KeyModifiers.Command, Key.X), (NodeOrder.Paste, KeyModifiers.Command, Key.V),
        (NodeOrder.Duplicate, KeyModifiers.Command, Key.D), (NodeOrder.Undo, KeyModifiers.Command, Key.Z),
        (NodeOrder.Redo, KeyModifiers.Command | KeyModifiers.Shift, Key.Z), (NodeOrder.Redo, KeyModifiers.Command, Key.Y),
        (NodeOrder.Frame, KeyModifiers.None, Key.C), (NodeOrder.Leave, KeyModifiers.None, Key.Tab), (NodeOrder.Leave, KeyModifiers.Shift, Key.Tab)
    ];

    // Whatever is held with them, they mean the same.
    private static readonly Key[] Always = [Key.Tab, Key.Delete, Key.Backspace];

    /// <summary>A new box, see <see cref="NodeWanted" />.</summary>
    public static KeyStroke Add => KeyStroke.Of(Key.Space);

    /// <summary>All of the drawing is shown.</summary>
    public static KeyStroke ShowAll => KeyStroke.Of(Key.F);

    public static KeyStroke SelectAll => KeyStroke.Of(Key.LeftControl, Key.A);

    /// <summary>Selects nothing, or gives up what the mouse is doing.</summary>
    public static KeyStroke Nothing => KeyStroke.Of(Key.Escape);

    /// <summary>Into the one box that is selected, see <see cref="NodeOpened" />. Without one the same key is <see cref="NodeOrder.Leave" />.</summary>
    public static KeyStroke Open => KeyStroke.Of(Key.Tab);

    /// <summary>The keys of an order, the usual one first.</summary>
    public static IReadOnlyList<KeyStroke> Of(NodeOrder order)
    {
        return [.. Orders.Where(known => known.Order == order).Select(known => KeyStroke.Of([.. Held(known.Held), known.Key]))];
    }

    /// <summary>What a key orders, or null. Shift only matters where it makes a difference.</summary>
    public static NodeOrder? OrderOf(Key key, bool isCommand, bool isShift)
    {
        var held = (isCommand ? KeyModifiers.Command : 0) | (isShift ? KeyModifiers.Shift : 0);
        return Find(held) ?? Find(held & ~KeyModifiers.Shift) ?? (Array.IndexOf(Always, key) >= 0 ? Find(KeyModifiers.None) : null);

        NodeOrder? Find(KeyModifiers with)
        {
            foreach (var known in Orders)
            {
                if (known.Key == key && known.Held == with)
                {
                    return known.Order;
                }
            }

            return null;
        }
    }

    private static IEnumerable<Key> Held(KeyModifiers modifiers)
    {
        (KeyModifiers Which, Key Key)[] all = [(KeyModifiers.Command, Key.LeftControl), (KeyModifiers.Alt, Key.LeftAlt), (KeyModifiers.Shift, Key.LeftShift)];
        return all.Where(one => modifiers.HasFlag(one.Which)).Select(one => one.Key);
    }
}
