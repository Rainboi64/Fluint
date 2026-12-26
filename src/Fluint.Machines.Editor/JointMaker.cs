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

    private float StiffnessOf(LevelDocument document, JointGuess guess)
    {
        return SpringChoice.StiffnessFor(document, matter, guess.Part, guess.Kind, guess.At, guess.Axis);
    }
}
