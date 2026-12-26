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

    [ScriptBox("joint", "What a joint of the level does now.")]
    public static (bool Exists, double Value, double Speed) Joint(IScript script, [Value("Its name.")] string name)
    {
        return script.Joint(name) is { } joint ? (true, joint.Value, joint.Speed ?? 0) : (false, 0, 0);
    }

    [ScriptBox("is-key-held", "Whether somebody holds a key and has taken over what the script is on: its object, or the machine that this belongs to. Together with \"when\" it tells when a key goes down or up.")]
    public static bool IsKeyHeld(IScript script, [Value("Such as W, Space, Up or 1. Not Esc.")] string key = "Space")
    {
        return script.IsKeyHeld(key);
    }

    [ScriptBox("set-motor-speed", "Gives the motor of a joint another speed, as long as the level plays.", Acts = true)]
    public static void SetSpeed(IScript script, [Value("The name of the joint.")] string joint, [Value("Turns in a minute for a hinge, metres in a second for a slider.")] double speed)
    {
        script.Change.SetSpeed(joint, speed);
    }

    [ScriptBox("set-motor-place", "Lets the motor of a joint go to a place and hold it, as long as the level plays.", Acts = true)]
    public static void SetPlace(IScript script, [Value("The name of the joint.")] string joint, [Value("Degrees for a hinge, metres for a slider, counted from where it is at rest.")] double place)
    {
        script.Change.SetPlace(joint, place);
    }

    [ScriptBox("set-joint-friction", "Gives a joint another friction, as a brake does, as long as the level plays. It only matters where the machine feels its weight.", Acts = true)]
    public static void SetFriction(IScript script, [Value("The name of the joint.")] string joint, [Value("N·m for a hinge, N for a slider. 0 for none.", Min = 0)] double friction)
    {
        script.Change.SetFriction(joint, friction);
    }
}
