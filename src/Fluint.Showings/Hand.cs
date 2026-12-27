//
// Hand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Showings;

/// <summary>A made-up hand on the mouse and the keyboard. Its movements are played one frame at a time, as quickly as a person can follow.</summary>
/// <param name="clock">Seconds, from whenever.</param>
internal sealed class Hand(Func<double> clock)
{
    // In seconds: how long a key or a button is down, and how long until the next one.
    private const double Down = 0.14, Between = 0.5;

    private ImmutableHashSet<MouseButton> _buttons = [];
    private ImmutableHashSet<Key> _keys = [];
    private int _scroll;
    private string _text = "";

    /// <summary>Where the pointer is, in the window.</summary>
    public Vector2 Pointer
    {
        get;
        set;
    }

    public bool IsPressed => _buttons.Count > 0;

    /// <summary>The keys of the step, and how many of them were pressed.</summary>
    public IReadOnlyList<string> Shown
    {
        get;
        private set;
    } = [];

    public int Played
    {
        get;
        private set;
    }

    public bool IsKeyDown => IsPressed || _keys.Any(key => !Chord.IsModifier(key));

    /// <summary>Whether everything that the step shows was done.</summary>
    public bool HasPlayed => Shown.Count > 0 && Played >= Shown.Count && !IsKeyDown;

    /// <summary>How much quicker than for a person. For tests.</summary>
    public double Hurry
    {
        get;
        init;
    } = 1;

    public InputScriptFrame Frame()
    {
        var frame = new InputScriptFrame(Pointer, _keys, _buttons, new Vector2(0, _scroll), _text);
        (_scroll, _text) = (0, "");
        return frame;
    }

    public void Show(IReadOnlyList<string> keys)
    {
        (Shown, Played) = (keys, 0);
    }

    /// <summary>Waits, and for at least three frames, in which the editor sees what was done.</summary>
    public IEnumerable<bool> Rest(double seconds)
    {
        var until = clock() + seconds / Hurry;
        for (var i = 0; i < 3 || clock() < until; i++)
        {
            yield return true;
        }
    }

    /// <summary>Goes somewhere. Where that is can change on the way, when the view moves.</summary>
    public IEnumerable<bool> Go(Func<Vector2> to, double? seconds = null)
    {
        var (from, began) = (Pointer, clock());
        var time = (seconds ?? Math.Clamp(Vector2.Distance(from, to()) / 700, 0.35, 1.1)) / Hurry;
        for (var part = 0.0; part < 1;)
        {
            // Never a jump: a tool has to see that the mouse moves.
            part = Math.Min((clock() - began) / time, part + 0.12);
            part = Math.Clamp(part, 0, 1);
            Pointer = Vector2.Lerp(from, to(), (float)(part * part * (3 - 2 * part)));
            yield return true;
        }

        foreach (var frame in Rest(0.12))
        {
            yield return frame;
        }
    }

    /// <summary>Presses keys, those of one stroke together.</summary>
    public IEnumerable<bool> Press(IReadOnlyList<Key> stroke)
    {
        foreach (var modifier in stroke.Where(Chord.IsModifier))
        {
            _keys = _keys.Add(modifier);
            yield return true;
        }

        _keys = _keys.Union(stroke);
        Played++;
        foreach (var frame in Rest(Down))
        {
            yield return frame;
        }

        _keys = [];
        foreach (var frame in Rest(Between))
        {
            yield return frame;
        }
    }

    /// <summary>Types signs. In a view they are keys, and in a field they are text.</summary>
    public IEnumerable<bool> Type(string text)
    {
        var hasKeys = !text.Any(char.IsLetter);
        Played += hasKeys ? 1 : 0; // A number is shown as one key.
        foreach (var sign in text)
        {
            _keys = KeyOf(sign) is { } key ? [key] : [];
            _text = sign.ToString();
            foreach (var frame in Rest(0.05).Concat(LetGo()).Concat(Rest(hasKeys ? 0.3 : 0.04)))
            {
                yield return frame;
            }
        }

        IEnumerable<bool> LetGo()
        {
            _keys = [];
            yield return true;
        }
    }

    public IEnumerable<bool> Click(bool adds, int times = 1)
    {
        foreach (var frame in Shift(adds))
        {
            yield return frame;
        }

        for (var i = 0; i < times; i++)
        {
            _buttons = [MouseButton.Left];
            Played = Shown.Count;
            foreach (var frame in Rest(times > 1 ? 0.05 : Down))
            {
                yield return frame;
            }

            _buttons = [];
            foreach (var frame in Rest(0.05))
            {
                yield return frame;
            }
        }

        _keys = [];
        // So that the next one is not a double click.
        foreach (var frame in Rest(0.45 * Hurry))
        {
            yield return frame;
        }
    }

    public IEnumerable<bool> Drag(Func<Vector2> to, bool adds)
    {
        foreach (var frame in Shift(adds))
        {
            yield return frame;
        }

        _buttons = [MouseButton.Left];
        Played = Shown.Count;
        foreach (var frame in Rest(0.2).Concat(Go(to, 1.1)).Concat(Rest(0.2)))
        {
            yield return frame;
        }

        _buttons = [];
        foreach (var frame in Rest(0.1))
        {
            yield return frame;
        }

        _keys = [];
        yield return true;
    }

    public IEnumerable<bool> Scroll(int steps)
    {
        for (var i = 0; i < Math.Abs(steps); i++)
        {
            _scroll = Math.Sign(steps);
            foreach (var frame in Rest(0.28))
            {
                yield return frame;
            }
        }
    }

    private IEnumerable<bool> Shift(bool isHeld)
    {
        _keys = isHeld ? [Key.LeftShift] : [];
        return isHeld ? Rest(0.15) : [];
    }

    /// <summary>The keys of a stroke as a person reads it, such as <c>Cmd+J</c>.</summary>
    public static IReadOnlyList<Key> Read(string stroke)
    {
        var keys = new List<Key>();
        foreach (var name in stroke.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            keys.Add(name == CommandKey.Name ? Key.LeftControl // Ctrl and Cmd are the same to everything in Fluint.
                : KeyNames.TryParse(name, out var key) ? key : throw new FormatException(name));
        }

        return keys;
    }

    private static Key? KeyOf(char sign)
    {
        return sign == ' ' ? Key.Space : KeyNames.TryParse(sign.ToString(), out var key) ? key : null;
    }
}
