//
// WindowInput.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.SDK.Commands.Base;

/// <summary>Plays a made-up mouse and keyboard in the real window, for testing the editor from end to end.</summary>
[Command("window-input", "Moves a made-up mouse and presses keys in the editor window, for tests. Only works when Fluint was started with --scripted-input. " +
                         "Steps are separated by \";\": move X Y, down|up left|right|middle, click X Y [left|right|middle], drag X1 Y1 X2 Y2 [button], " +
                         "wheel N, swipe DX DY (two fingers), pinch 0.2, twist DEGREES, doubletap, key Ctrl+Z, hold Shift, release Shift, text hello, wait FRAMES. Positions are in window points.",
    Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public sealed class WindowInput(IInputScript script = null) : Command<WindowInput.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        if (script is not { IsEnabled: true })
        {
            return CommandResult.Error("Scripted input is off. Start the editor with --scripted-input.");
        }

        List<InputScriptFrame> frames;
        try
        {
            frames = new Recorder(script.Current).Record(arguments.Steps);
        }
        catch (FormatException exception)
        {
            return CommandResult.Error(exception.Message);
        }

        return script.PlayAsync(frames).Wait(TimeSpan.FromSeconds(60))
            ? CommandResult.Text($"Played {frames.Count} frames.")
            : CommandResult.Error("The window did not play it within a minute.");
    }

    public sealed class Arguments
    {
        [Parameter("For example: click 300 200; key B; drag 300 200 500 320; key Enter", Rest = true)]
        public required string Steps
        {
            get;
            init;
        }
    }

    // Turns steps into one entry per frame.
    private sealed class Recorder
    {
        private const int GestureFrames = 8;

        private readonly List<InputScriptFrame> _frames = [];
        private ImmutableHashSet<MouseButton> _buttons;
        private ImmutableHashSet<Key> _keys;
        private Vector2 _pointer;

        public Recorder(InputScriptFrame last)
        {
            _pointer = last?.Pointer ?? Vector2.Zero;
            _buttons = last?.Buttons.ToImmutableHashSet() ?? [];
            _keys = last?.Keys.ToImmutableHashSet() ?? [];
        }

        public List<InputScriptFrame> Record(string steps)
        {
            foreach (var step in steps.Split([';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var words = step.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                switch (words[0].ToLowerInvariant())
                {
                    case "move":
                        Move(At(words, 1));
                        break;
                    case "down":
                        _buttons = _buttons.Add(Button(words, 1));
                        Frame();
                        break;
                    case "up":
                        _buttons = _buttons.Remove(Button(words, 1));
                        Frame();
                        break;
                    case "click":
                        Move(At(words, 1));
                        Press(Button(words, 3));
                        break;
                    case "drag":
                        Move(At(words, 1));
                        var (from, to, button) = (At(words, 1), At(words, 3), Button(words, 5));
                        _buttons = _buttons.Add(button);
                        Frame();
                        for (var i = 1; i <= 12; i++)
                        {
                            _pointer = Vector2.Lerp(from, to, i / 12f);
                            Frame();
                        }

                        Frame();
                        _buttons = _buttons.Remove(button);
                        Frame();
                        break;
                    case "wheel":
                        Frame(new Vector2(0, Number(words, 1)));
                        break;
                    case "swipe":
                        var way = new Vector2(Number(words, 1), Number(words, 2)) / GestureFrames;
                        Gesture(new GestureSnapshot { PanDelta = way, IsTouchpadScroll = true }, way / 10);
                        break;
                    case "pinch":
                        Gesture(new GestureSnapshot { MagnificationDelta = Number(words, 1) / GestureFrames });
                        break;
                    case "twist":
                        Gesture(new GestureSnapshot { RotationDelta = Number(words, 1) / GestureFrames * MathF.PI / 180 });
                        break;
                    case "doubletap":
                        _frames.Add(new InputScriptFrame(_pointer, _keys, _buttons, default, "", new GestureSnapshot { IsDoubleTap = true, HasBegun = true }));
                        break;
                    case "key":
                        var keys = Keys(words);
                        var held = _keys;
                        _keys = _keys.Union(keys);
                        Frame();
                        _keys = held;
                        Frame();
                        break;
                    case "hold":
                        _keys = _keys.Union(Keys(words));
                        Frame();
                        break;
                    case "release":
                        _keys = _keys.Except(Keys(words));
                        Frame();
                        break;
                    case "text":
                        Frame(default, step[4..].TrimStart());
                        break;
                    case "wait":
                        for (var i = 0; i < Math.Clamp(Number(words, 1), 1, 600); i++)
                        {
                            Frame();
                        }

                        break;
                    default:
                        throw new FormatException($"There is no step \"{words[0]}\".");
                }
            }

            return _frames;
        }

        private void Move(Vector2 to)
        {
            _pointer = to;
            Frame();
            Frame(); // The UI notices what is under the mouse one frame later.
        }

        // The wheel moves with it, like it does with a real touchpad.
        private void Gesture(GestureSnapshot step, Vector2 scroll = default)
        {
            for (var i = 0; i < GestureFrames; i++)
            {
                _frames.Add(new InputScriptFrame(_pointer, _keys, _buttons, scroll, "", step with { HasBegun = i == 0 }));
            }
        }

        private void Press(MouseButton button)
        {
            _buttons = _buttons.Add(button);
            Frame();
            _buttons = _buttons.Remove(button);
            Frame();
        }

        private void Frame(Vector2 scroll = default, string text = "")
        {
            _frames.Add(new InputScriptFrame(_pointer, _keys, _buttons, scroll, text));
        }

        private static float Number(string[] words, int index)
        {
            return index < words.Length && float.TryParse(words[index], CultureInfo.InvariantCulture, out var number)
                ? number
                : throw new FormatException($"\"{string.Join(' ', words)}\" needs a number in place {index}.");
        }

        private static Vector2 At(string[] words, int index)
        {
            return new Vector2(Number(words, index), Number(words, index + 1));
        }

        private static MouseButton Button(string[] words, int index)
        {
            return index >= words.Length ? MouseButton.Left
                : Enum.TryParse<MouseButton>(words[index], true, out var button) ? button
                : throw new FormatException($"There is no mouse button \"{words[index]}\".");
        }

        private static IEnumerable<Key> Keys(string[] words)
        {
            return words.Skip(1).SelectMany(word => word.Split('+')).Select(name => name.ToLowerInvariant() switch
            {
                "ctrl" => Key.LeftControl,
                "cmd" => Key.LeftSuper,
                "shift" => Key.LeftShift,
                "alt" => Key.LeftAlt,
                "esc" => Key.Escape,
                "[" => Key.LeftBracket,
                "]" => Key.RightBracket,
                "`" => Key.GraveAccent,
                _ => Enum.TryParse<Key>(name, true, out var key) ? key : throw new FormatException($"There is no key \"{name}\".")
            });
        }
    }
}
