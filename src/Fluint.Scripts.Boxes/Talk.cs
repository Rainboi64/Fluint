//
// Talk.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Boxes;

/// <summary>Boxes that reach others: scripts on other objects, and the joints of machines.</summary>
public sealed class Talk : IScriptBoxes
{
    [ScriptBox("tell", "Says something to scripts. Their event \"told\" happens in the next moment, or later.", Acts = true)]
    public static void Tell(IScript script, [Value("What to say, such as \"open\".")] string message, [Value("A number that goes with it.")] double number = 0,
        [Value("Whom: an object, or a copy of a prefab with everything in it. Without a wire, all scripts of the level.")] [NoneWithoutWire] ScriptBlock to = default,
        [Value("Only itself, whoever is meant otherwise. Together with \"after\" the script can go on later.")] bool itself = false, [Value("How many seconds later.", Min = 0)] double after = 0,
        [Value("An object that goes with it. When it is gone by then, it is none.")] [NoneWithoutWire] ScriptBlock about = default, [Value("A place that goes with it.")] Pose place = default)
    {
        script.Change.Tell(new ScriptSignal(ScriptSignal.Told) { To = itself ? script.Self : to, Text = message, Number = number, After = after, About = about, Place = place });
    }

    [ScriptBox("is-key-held", "Whether somebody holds a key and has taken over what the script is on: its object, or the machine that this belongs to. Together with \"when\" it tells when a key goes down or up.")]
    public static bool IsKeyHeld(IScript script, [Value("Such as W, Space, Up or 1. Not Esc.")] string key = "Space")
    {
        return script.IsKeyHeld(key);
    }
}
