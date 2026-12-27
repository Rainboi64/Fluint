//
// PageEvents.cs
//
// Copyright (C) 2026 Yaman Alhalabi

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Windowing.Browser;

/// <summary>What the page has heard from mouse, keyboard and fingers, dealt out frame by frame.</summary>
/// <remarks>
///     A page hears everything at the moment when it happens, and Fluint asks once per frame. A key that goes down and up again between two frames would be missed, so
///     what comes after the first change of a button waits for the next frame.
/// </remarks>
public sealed class PageEvents
{
    /// <summary>Numbers for each event: what it is, and four that depend on that. The other half is <c>window.js</c>.</summary>
    public const int Length = 5;

    private readonly HashSet<int> _changed = [];
    private readonly HashSet<int> _down = [];
    private readonly HashSet<int> _before = [];
    private readonly Dictionary<Key, string> _labels = [];
    private readonly Queue<(PageEvent What, double A, double B, double C, double D)> _waiting = [];

    /// <summary>Where the pointer is, in points.</summary>
    public Vector2 Pointer
    {
        get;
        private set;
    }

    public Vector2 LastPointer
    {
        get;
        private set;
    }

    /// <summary>How the hand has moved, also while the pointer is held.</summary>
    public Vector2 Moved
    {
        get;
        private set;
    }

    /// <summary>In notches, positive away from the hand.</summary>
    public Vector2 Wheel
    {
        get;
        private set;
    }

    public GestureSnapshot Fingers
    {
        get;
        private set;
    }

    /// <summary>What was typed, as letters and not as keys.</summary>
    public string Text
    {
        get;
        private set;
    } = "";

    /// <summary>Whether the pointer is a finger on the screen, which cannot be held anywhere.</summary>
    public bool IsTouch
    {
        get;
        private set;
    }

    public ButtonState StateOf(Key key)
    {
        return new ButtonState(_down.Contains((int)key), _before.Contains((int)key));
    }

    public ButtonState StateOf(MouseButton button)
    {
        return new ButtonState(_down.Contains(NumberOf((int)button)), _before.Contains(NumberOf((int)button)));
    }

    /// <summary>Whether the person has pressed a key or a button in this frame.</summary>
    public bool HasPressed => _changed.Overlaps(_down);

    /// <summary>Whether the person does nothing: nothing was heard since the last frame, and no button or key is down.</summary>
    public bool IsQuiet
    {
        get;
        private set;
    }

    /// <summary>What the page has heard since the last time.</summary>
    public void Add(ReadOnlySpan<double> events)
    {
        for (var at = 0; at + Length <= events.Length; at += Length)
        {
            _waiting.Enqueue(((PageEvent)(int)events[at], events[at + 1], events[at + 2], events[at + 3], events[at + 4]));
        }
    }

    /// <summary>The next frame begins.</summary>
    public void Next()
    {
        _before.Clear();
        _before.UnionWith(_down);
        _changed.Clear();
        LastPointer = Pointer;
        IsQuiet = _waiting.Count == 0 && _down.Count == 0;
        (Moved, Wheel, Fingers, Text) = (Vector2.Zero, Vector2.Zero, default, "");
        while (_waiting.TryPeek(out var next) && Take(next.What, next.A, next.B, next.C, next.D))
        {
            _waiting.Dequeue();
        }
    }

    /// <returns>False when it has to wait for the next frame.</returns>
    private bool Take(PageEvent what, double a, double b, double c, double d)
    {
        switch (what)
        {
            case PageEvent.Move:
                Pointer = new Vector2((float)a, (float)b);
                Moved += new Vector2((float)c, (float)d);
                break;
            case PageEvent.ButtonDown:
                return Set(NumberOf((int)a), true);
            case PageEvent.ButtonUp:
                return Set(NumberOf((int)a), false);
            case PageEvent.KeyDown:
                return Set((int)a, true);
            case PageEvent.KeyUp:
                return Set((int)a, false);
            case PageEvent.Wheel:
                Wheel += new Vector2((float)a, (float)b);
                break;
            case PageEvent.Slide:
                Fingers = Fingers with { PanDelta = Fingers.PanDelta + new Vector2((float)a, (float)b), IsTouchpadScroll = true, HasBegun = Fingers.HasBegun || c != 0 };
                break;
            case PageEvent.Pinch:
                Fingers = Fingers with { MagnificationDelta = Fingers.MagnificationDelta + (float)a, RotationDelta = Fingers.RotationDelta + (float)b, HasBegun = Fingers.HasBegun || c != 0 };
                break;
            case PageEvent.Text:
                Text += char.ConvertFromUtf32((int)a);
                break;
            case PageEvent.Label:
                _labels[(Key)(int)a] = char.ConvertFromUtf32((int)b);
                KeyNames.Learn(_labels.GetValueOrDefault);
                break;
            case PageEvent.Kind:
                IsTouch = a != 0;
                break;
            case PageEvent.LetGoOfAll:
                if (_changed.Count > 0)
                {
                    return false;
                }

                _changed.UnionWith(_down);
                _down.Clear();
                break;
        }

        return true;
    }

    private bool Set(int number, bool isDown)
    {
        if (_down.Contains(number) == isDown)
        {
            return true; // A key that is held is told again and again.
        }

        if (!_changed.Add(number))
        {
            return false;
        }

        if (isDown)
        {
            _down.Add(number);
        }
        else
        {
            _down.Remove(number);
        }

        return true;
    }

    // Keys are positive.
    private static int NumberOf(int button)
    {
        return -2 - button;
    }
}

/// <summary>What <see cref="PageEvents" /> hears. The same numbers are in <c>window.js</c>.</summary>
public enum PageEvent
{
    /// <summary>To x, y, by x, y.</summary>
    Move = 1,

    /// <summary>Which one. A finger on the screen is the left one.</summary>
    ButtonDown = 2,
    ButtonUp = 3,

    /// <summary>The number of a <see cref="Key" />.</summary>
    KeyDown = 4,
    KeyUp = 5,

    /// <summary>Sideways and away from the hand, in notches.</summary>
    Wheel = 6,

    /// <summary>Two fingers by x, y, and 1 when they have just begun.</summary>
    Slide = 7,

    /// <summary>Apart and around, and 1 when they have just begun.</summary>
    Pinch = 8,

    /// <summary>The page has lost the keyboard, so nobody will say when a key comes up.</summary>
    LetGoOfAll = 9,

    /// <summary>From now on the pointer is a finger on the screen, with 1, or a mouse or touchpad.</summary>
    Kind = 10,

    /// <summary>A letter was typed: its number in Unicode.</summary>
    Text = 11,

    /// <summary>What the person's keyboard prints on a key: the number of the <see cref="Key" />, and the letter's number in Unicode.</summary>
    Label = 12
}
