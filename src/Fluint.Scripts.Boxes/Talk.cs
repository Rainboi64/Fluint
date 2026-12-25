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

    [ScriptBox("set-motor-speed", "Gives the motor of a joint another speed, as long as the level plays.", Acts = true)]
    public static void SetSpeed(IScript script, [Value("The name of the joint.")] string joint, [Value("Turns in a minute for a hinge, metres in a second for a slider.")] double speed)
    {
        script.Change.SetSpeed(joint, speed);
    }
}
