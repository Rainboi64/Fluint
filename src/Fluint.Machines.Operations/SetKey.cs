//
// SetKey.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Operations;

/// <summary>Says what a key does to joints while the level plays.</summary>
public sealed record SetKeyRequest
{
    [Description("Names or ids of hinges and sliders; \"@selection\" for what is selected. Each of them gets the key.")]
    public required IReadOnlyList<string> Joints
    {
        get;
        init;
    }

    [Description("The key: \"W\", \"Space\", \"Up\", \"1\", \"Shift\". Not Esc, and not Cmd or Ctrl.")]
    public required string Key
    {
        get;
        init;
    }

    [Description("While it is held, the motor runs at this speed: turns per minute for a hinge, metres per second for a slider. Negative for the other way.")]
    public float? Speed
    {
        get;
        init;
    }

    [Description("While it is held, the motor goes to this place and holds it: degrees for a hinge, metres for a slider, counted from where it is at rest.")]
    public float? Place
    {
        get;
        init;
    }

    [Description("While it is held, the joint has this friction, as from a brake: N·m for a hinge, N for a slider.")]
    public float? Friction
    {
        get;
        init;
    }

    [Description("Takes the key away. Together with speed, place or friction only that, whatever its value.")]
    public bool Remove
    {
        get;
        init;
    }
}

public sealed class SetKey : LevelOperation<SetKeyRequest>
{
    public override string Name => "set_key";

    public override string Description =>
        "Says what a key does to joints while it is held: the motor runs at a speed, goes to a place, or the joint is braked. It works while the level plays and somebody has taken the machine over (a click on it, or machine-take). When no key is held, the joint does what the level says, so give a motor speed 0 that should rest then. What several held keys want is added up. The strength is that of the motor (set_motor strongest).";

    protected override void Execute(SetKeyRequest request, IEditContext context)
    {
        if (!KeyNames.TryParse(request.Key, out var key))
        {
            throw new LevelEditException("unknown_key", $"There is no key \"{request.Key}\".", "For example W, Space, Up, 1 or Shift.");
        }

        if (!JointKey.IsFree(key))
        {
            throw new LevelEditException("key_is_taken", $"{KeyNames.Of(key)} always belongs to the program.", "Use a letter, a digit, an arrow, Space, Shift or Alt.");
        }

        var wishes = new List<JointKey>();
        Add(KeyDoes.Speed, request.Speed);
        Add(KeyDoes.Place, request.Place);
        Add(KeyDoes.Friction, request.Friction);
        if (wishes.Count == 0 && !request.Remove)
        {
            throw new LevelEditException("missing_parameter", "This says nothing about what the key does.", "Give speed, place or friction, or remove: true.");
        }

        if (request.Speed != null && request.Place != null && !request.Remove)
        {
            throw new LevelEditException("too_much", "A motor cannot run on and go to a place at once.", "Give speed or place.");
        }

        foreach (var name in request.Joints.SelectMany(name => name == "@selection" ? context.FindAll([name]).Select(entity => context.Document.IdOf(entity).ToString()) : [name]))
        {
            var entity = context.FindJoint(name);
            var registry = context.Document.Registry;
            if (!registry.TryGet<Joint>(entity, out var joint) || !JointParts.CanBeDriven(joint.Kind))
            {
                throw new LevelEditException("wrong_kind", $"{context.Document.NameOf(entity)} is not a hinge or a slider, so no key can move it.");
            }

            registry.TryGet<JointKeys>(entity, out var keys);
            if (request.Remove)
            {
                keys = wishes.Count == 0 ? keys.Without(key) : wishes.Aggregate(keys, (left, wish) => left.Without(key, wish.Does));
            }
            else
            {
                // The same key does one of the two to a motor.
                keys = request.Speed != null ? keys.Without(key, KeyDoes.Place) : request.Place != null ? keys.Without(key, KeyDoes.Speed) : keys;
                keys = wishes.Aggregate(keys, (all, wish) => all.With(wish));
            }

            if (keys.Items.Length > JointKeys.Most)
            {
                throw new LevelEditException("too_many", $"{context.Document.NameOf(entity)} has {JointKeys.Most} keys already, which is the most.");
            }

            if (keys.Items.Length == 0)
            {
                context.Remove<JointKeys>(entity);
            }
            else
            {
                context.Set(entity, keys);
            }
        }

        void Add(KeyDoes does, float? value)
        {
            if (value is not { } given)
            {
                return;
            }

            switch (does)
            {
                case KeyDoes.Speed:
                    JointParts.CheckSpeed(given);
                    break;
                case KeyDoes.Place:
                    JointParts.CheckPlace("place", given);
                    break;
                default:
                    JointParts.CheckForce("friction", given);
                    break;
            }

            wishes.Add(new JointKey(key, does, given));
        }
    }
}
