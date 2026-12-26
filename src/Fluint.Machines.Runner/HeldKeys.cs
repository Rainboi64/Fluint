//
// HeldKeys.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Runner;

/// <summary>Carries out at the beginning of a step what the keys that are held in it do to joints.</summary>
internal static class HeldKeys
{
    /// <returns>Why time cannot go on, as a sentence, or null.</returns>
    public static string? Carry(LevelDocument document, long step, IReadOnlyList<IMover> movers)
    {
        var motion = document.Motion;
        // Nearly no level has any.
        if (motion.KeyMoments.Count == 0 || !motion.NextKeys(step))
        {
            return null;
        }

        var members = MembersOf(document, motion.KeysAfter(step).What);
        motion.Hear(members.Parts.SelectMany(part => PartChoice.Around(document, part).Concat(document.AllMembersOf(part))).Concat(members.Joints));
        var wanted = new SortedDictionary<(StableId Joint, KeyDoes Does), double>();
        foreach (var use in Uses(document, members))
        {
            if (motion.Keys.Contains(use.Key.Key))
            {
                var at = (document.IdOf(use.Joint), use.Key.Does);
                wanted[at] = wanted.GetValueOrDefault(at) + use.Key.Value;
            }
        }

        if (movers.OfType<IMachines>().FirstOrDefault() is not { } machines)
        {
            return null;
        }

        var before = motion.PressedJoints;
        try
        {
            foreach (var joint in before.Keys.Concat(wanted.Keys).Select(one => one.Joint).Distinct().Order().ToList())
            {
                var (speed, place, friction) = (Of(joint, KeyDoes.Speed), Of(joint, KeyDoes.Place), Of(joint, KeyDoes.Friction));
                // A motor does one of the two. Going to a place is the more exact wish.
                if (place.Now != null && (place.Now != place.Before))
                {
                    machines.SetPlace(document, joint, place.Now);
                }
                else if (place.Now == null && (speed.Now != speed.Before || place.Before != null))
                {
                    machines.SetSpeed(document, joint, speed.Now);
                }

                if (friction.Now != friction.Before)
                {
                    machines.SetFriction(document, joint, friction.Now is { } given ? Math.Max(given, 0) : null);
                }
            }
        }
        catch (LevelEditException exception)
        {
            return exception.Message;
        }

        before.Clear();
        foreach (var (at, value) in wanted)
        {
            before.Add(at, value);
        }

        return null;

        (double? Before, double? Now) Of(StableId joint, KeyDoes does)
        {
            return (before.TryGetValue((joint, does), out var old) ? old : null, wanted.TryGetValue((joint, does), out var now) ? now : null);
        }
    }

    public static MachineMembers MembersOf(LevelDocument document, MotionId? what)
    {
        return what is { Object.IsNone: false } known && document.Registry.TryGetEntity(known.Object, out var entity) ? MachineMembers.Of(document, entity) : new MachineMembers([], []);
    }

    public static IEnumerable<KeyUse> Uses(LevelDocument document, MachineMembers members)
    {
        foreach (var joint in members.Joints)
        {
            if (document.Registry.TryGet<JointKeys>(joint, out var keys) && document.Registry.TryGet<Joint>(joint, out var own) && own.Kind is JointKind.Hinge or JointKind.Slider)
            {
                foreach (var key in keys.Items)
                {
                    yield return new KeyUse(joint, own.Kind, key);
                }
            }
        }
    }
}
