//
// JointMaker.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Editor;

/// <summary>Does what a tool says to a part that was found: makes the joint, or adds to the one there is. The tools and the wheel share it.</summary>
internal sealed class JointMaker(IJointFinder? finder, IMatter? matter, ILocalizationManager? texts)
{
    // What a new motor does: slow enough to see how it turns, and fast enough to see that it does.
    public const float UsualTurns = 30, UsualSpeed = 0.3f;

    // A new spring gives way this much under the weight of the part: metres, or degrees for a bar that is held at one end.
    private const double Sag = 0.05, Bend = 10;

    /// <summary>What would happen to an object, or null when nothing can be found.</summary>
    public JointGuess? Find(LevelDocument document, MachineVerb verb, JointQuestion question)
    {
        if (finder == null)
        {
            return null;
        }

        JointKind? kind = verb switch { MachineVerb.Hinge => JointKind.Hinge, MachineVerb.Slider => JointKind.Slider, _ => null };
        var found = finder.Find(document, question with { Kind = kind });
        // A spring that holds something in the air lets it bounce. It does not wind it up.
        return verb == MachineVerb.Spring && found is { Joint: null, Kind: JointKind.Hinge, On: null } && question.Round == null
            ? finder.Find(document, question with { Kind = JointKind.Slider }) : found;
    }

    /// <summary>Why this cannot be done, in a short sentence, or null when it can.</summary>
    public string? ProblemOf(LevelDocument document, MachineVerb verb, JointGuess? guess)
    {
        if (guess == null)
        {
            return finder == null ? texts.Text("no_engine", "The module that runs machines is not loaded.") : texts.Text("no_form", "That has no form that could move.");
        }

        var name = document.NameOf(guess.Part);
        return guess.Joint == null ? null
            : guess.Kind == JointKind.Fixed ? texts.Text("is_fixed", "{0} is fixed. Remove that joint first.", name)
            : verb == MachineVerb.Hinge && guess.Kind == JointKind.Slider ? texts.Text("is_slider", "{0} slides already. Remove that joint first.", name)
            : verb == MachineVerb.Slider && guess.Kind == JointKind.Hinge ? texts.Text("is_hinge", "{0} turns already. Remove that joint first.", name)
            : null;
    }

    /// <summary>Does it, as one undo step, and selects the joint, so that its card is open. False when it could not be done; the person has been told why.</summary>
    public bool Do(IMapContext context, MachineVerb verb, JointGuess guess)
    {
        var document = context.Document;
        if (ProblemOf(document, verb, guess) is { } problem)
        {
            context.Say(problem, true);
            return false;
        }

        if (guess.Joint is { } joint)
        {
            return Add(context, verb, guess, joint);
        }

        var request = new Dictionary<string, object>
        {
            ["op"] = "create_joint", ["kind"] = guess.Kind.ToString().ToLowerInvariant(), ["part"] = document.IdOf(guess.Part).ToString(), ["at"] = guess.At.ToVector3(), ["axis"] = guess.Axis.ToVector3()
        };
        if (guess.On is { } on)
        {
            request["on"] = document.IdOf(on).ToString();
        }

        if (verb == MachineVerb.Motor)
        {
            request["speed"] = SpeedOf(guess.Kind);
        }
        else if (verb == MachineVerb.Spring)
        {
            request["stiffness"] = StiffnessOf(document, guess);
        }

        if (context.ExecuteJson(LevelJson.Serialize(request), texts.TitleOf(verb)) is not { Ok: true, Created: [var made, ..] })
        {
            return false;
        }

        context.Session.Selection = LevelSelection.Of(made.Id);
        return true;
    }

    private bool Add(IMapContext context, MachineVerb verb, JointGuess guess, Entity joint)
    {
        var id = context.Document.IdOf(joint);
        var registry = context.Document.Registry;
        object? request = verb switch
        {
            MachineVerb.Motor when !registry.Has<Motor>(joint) => new { op = "set_motor", joint = id.ToString(), speed = SpeedOf(guess.Kind) },
            MachineVerb.Spring when !registry.Has<JointSpring>(joint) => new { op = "set_joint", joint = id.ToString(), stiffness = StiffnessOf(context.Document, guess) },
            _ => null
        };
        if (request != null && context.ExecuteJson(LevelJson.Serialize(request), texts.TitleOf(verb)) is not { Ok: true })
        {
            return false;
        }

        context.Session.Selection = LevelSelection.Of(id);
        return true;
    }

    public static float SpeedOf(JointKind kind)
    {
        return kind == JointKind.Slider ? UsualSpeed : UsualTurns;
    }

    /// <summary>A spring that suits the weight of the part, as a round number: N for each metre, or N·m for each degree.</summary>
    private float StiffnessOf(LevelDocument document, JointGuess guess)
    {
        const double gravity = 9.81;
        double kilograms = 0, reach = 0;
        foreach (var piece in matter == null ? [] : document.AllMembersOf(guess.Part).Prepend(guess.Part).SelectMany(one => matter.PiecesOf(document, one)))
        {
            var mass = matter!.MassOf(piece);
            kilograms += mass.Kilograms;
            reach = Math.Max(reach, Double3.Cross(mass.Middle - guess.At, guess.Axis).Length);
        }

        var weight = kilograms * gravity;
        var wanted = guess.Kind == JointKind.Slider ? weight / Sag : weight * Math.Max(reach, 0.05) / Bend;
        return Round(wanted > 0 ? wanted : guess.Kind == JointKind.Slider ? 1000 : 1);
    }

    /// <summary>The nearest of 1, 2, 5, 10, 20 and so on.</summary>
    public static float Round(double value)
    {
        return StepOf((int)Math.Round(StepsTo(value)));
    }

    /// <summary>The next one up or down in the row of 1, 2, 5, 10, 20 and so on.</summary>
    public static float Next(double value, int steps)
    {
        var at = StepsTo(value);
        return StepOf(steps > 0 ? (int)Math.Floor(at + 0.01) + steps : (int)Math.Ceiling(at - 0.01) + steps);
    }

    private static double StepsTo(double value)
    {
        return Math.Log10(Math.Max(value, 1e-3)) * 3;
    }

    private static float StepOf(int step)
    {
        var tens = Math.DivRem(step + 300, 3, out var part) - 100;
        return (float)(Math.Pow(10, tens) * (part == 0 ? 1 : part == 1 ? 2 : 5));
    }
}
