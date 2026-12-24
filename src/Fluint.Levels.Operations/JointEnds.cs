//
// JointEnds.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>
///     Gears and cables say where the other gear or wheel is, seen from the joint. The joint goes with its own part, so when only one of the two
///     is moved, that has to be said anew. Take the ends before objects are moved, and call <see cref="Keep" /> afterwards.
/// </summary>
internal sealed class JointEnds
{
    private readonly IEditContext _context;
    private readonly List<(Entity Joint, Double3 Other)> _ends = [];

    /// <param name="context">The edit.</param>
    /// <param name="objects">Everything that is about to be moved, with what is in groups.</param>
    /// <param name="map">Where a point goes.</param>
    public JointEnds(IEditContext context, IReadOnlyCollection<Entity> objects, Func<Double3, Double3> map)
    {
        _context = context;
        var document = context.Document;
        HashSet<Entity>? moved = null;
        foreach (var row in document.Registry.View<Joint>())
        {
            if (row.Item1.Carries || OtherOf(row.Entity) is not { } other || !document.Registry.TryGetEntity(row.Item1.On, out var on))
            {
                continue;
            }

            moved ??= [.. objects];
            var isOnMoved = moved.Contains(on) || document.AllMembersOf(on).Any(member => !document.Registry.Has<Joint>(member) && moved.Contains(member));
            if (isOnMoved != moved.Contains(row.Entity))
            {
                var place = (Double3)document.PoseOf(row.Entity).Position + document.PoseOf(row.Entity).DirectionToWorld(other);
                _ends.Add((row.Entity, isOnMoved ? map(place) : place));
            }
        }
    }

    public void Keep()
    {
        foreach (var (joint, place) in _ends)
        {
            var pose = _context.Document.PoseOf(joint);
            var other = pose.DirectionToLocal(place - pose.Position).ToVector3();
            if (_context.Document.Registry.TryGet<GearPair>(joint, out var gears))
            {
                _context.Set(joint, gears with { Other = other });
            }
            else if (_context.Document.Registry.TryGet<Cable>(joint, out var cable))
            {
                _context.Set(joint, cable with { Other = other });
            }
        }
    }

    private Vector3? OtherOf(Entity joint)
    {
        var registry = _context.Document.Registry;
        return registry.TryGet<GearPair>(joint, out var gears) ? gears.Other : registry.TryGet<Cable>(joint, out var cable) ? cable.Other : null;
    }
}
