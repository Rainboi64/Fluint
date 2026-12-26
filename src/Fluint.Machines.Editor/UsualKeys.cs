//
// UsualKeys.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Editor;

/// <summary>The keys that a joint gets with one click, by the way it moves, and the requests that give them.</summary>
internal static class UsualKeys
{
    private const float Angle = 30, Way = 0.3f;

    /// <summary>
    ///     What stands upright and turns is steered with A and D, what lies turns with W and S, and what goes up and down has the arrows. The motor stands still when none
    ///     is held. One list of requests is one undo step.
    /// </summary>
    public static string Give(LevelDocument document, Entity entity)
    {
        var joint = document.IdOf(entity).ToString();
        var kind = document.Registry.Get<Joint>(entity).Kind;
        var axis = document.PoseOf(entity).DirectionToWorld(new Double3(0, 1, 0)).Normalized();
        var hasMotor = document.Registry.TryGet<Motor>(entity, out var motor);
        var goal = document.Registry.TryGet<MotorPlace>(entity, out var place) ? place.To : (float?)null;
        var isUpright = Math.Abs(axis.Y) > 0.7;
        var speed = hasMotor && motor.Speed != 0 ? motor.Speed : JointMaker.SpeedOf(kind);
        var requests = new List<object>();
        if (goal != null || (kind == JointKind.Hinge && isUpright))
        {
            // Seen from above a positive angle goes to the left.
            var (left, right) = kind == JointKind.Hinge || !isUpright ? (Key.A, Key.D) : (Key.Up, Key.Down);
            var far = goal is { } to && to != 0 ? Math.Abs(to) : kind == JointKind.Hinge ? Angle : Way;
            far *= isUpright && axis.Y < 0 ? -1 : 1;
            requests.Add(new { op = "set_motor", joint, speed = Math.Abs(speed), to = 0f });
            requests.Add(new { op = "set_key", joints = new[] { joint }, key = KeyNames.Of(left), place = far });
            requests.Add(new { op = "set_key", joints = new[] { joint }, key = KeyNames.Of(right), place = -far });
        }
        else
        {
            var (there, back) = kind == JointKind.Slider && isUpright ? (Key.Up, Key.Down) : (Key.W, Key.S);
            speed = kind == JointKind.Slider && isUpright ? Math.Abs(speed) * Math.Sign(axis.Y) : speed;
            requests.Add(new { op = "set_motor", joint, speed = 0f });
            requests.Add(new { op = "set_key", joints = new[] { joint }, key = KeyNames.Of(there), speed });
            requests.Add(new { op = "set_key", joints = new[] { joint }, key = KeyNames.Of(back), speed = -speed });
        }

        return LevelJson.Serialize(requests);
    }

    /// <summary>The other way: all that keys do to the motor, with the opposite sign.</summary>
    public static IEnumerable<object> Turned(string joint, JointKeys keys)
    {
        return keys.Items.Where(key => key.Does != KeyDoes.Friction).Select(key => key.Does == KeyDoes.Speed
            ? new { op = "set_key", joints = new[] { joint }, key = KeyNames.Of(key.Key), speed = -key.Value }
            : (object)new { op = "set_key", joints = new[] { joint }, key = KeyNames.Of(key.Key), place = -key.Value });
    }

    public static string NamesOf(JointKeys keys)
    {
        return string.Join(" ", keys.Items.Select(key => KeyNames.Of(key.Key)).Distinct());
    }
}
