//
// Surfaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Queries;

/// <summary>The outside of blocks, ground, copies and groups. Whatever has the same content shares its triangles, so a thousand copies cost them once.</summary>
internal sealed class Surfaces(ISolidTriangulator triangulator)
{
    private readonly ShapeCache _shapes = new(triangulator);

    /// <param name="document">The level.</param>
    /// <param name="things">Objects in it. A group stands for what is in it.</param>
    public ISurface Of(LevelDocument document, IEnumerable<Entity> things)
    {
        var parts = ImmutableArray.CreateBuilder<Part>();
        var grounds = ImmutableArray.CreateBuilder<HeightField>();
        foreach (var entity in things.SelectMany(thing => document.AllMembersOf(thing).Prepend(thing)).Distinct())
        {
            if (document.GroundOf(entity) is { } ground)
            {
                grounds.Add(ground);
            }
            else if (document.ContentOf(entity) is { } content)
            {
                parts.Add(new Part(_shapes.Of(content), document.PoseOf(entity)));
            }
            else if (document.TryGetSolid(entity, out var solid))
            {
                parts.Add(new Part(_shapes.Of(solid), document.PoseOf(entity)));
            }
        }

        return new Surface(parts.ToImmutable(), grounds.ToImmutable());
    }

    private readonly record struct Part(Shape Shape, Pose Place);

    private sealed class Surface(ImmutableArray<Part> parts, ImmutableArray<HeightField> grounds) : ISurface
    {
        private readonly BoxTree _tree = new([.. parts.Select(part =>
            part.Shape.Bounds is { } box ? Box.Around(box.Corners().Select(corner => part.Place.ToWorld(corner))) : new Box(new Double3(1e30, 1e30, 1e30), new Double3(1e30, 1e30, 1e30)))]);

        public SurfacePoint? Find(Vector3 point, Vector3 along = default)
        {
            var direction = ((Double3)along).Normalized();
            var best = new Best();
            _tree.Search(point, direction, () => best.Distance, index =>
            {
                var part = parts[index];
                var found = best;
                if (part.Shape.Find(part.Place.ToLocal(point), direction == Double3.Zero ? direction : part.Place.DirectionToLocal(direction), index, ref found))
                {
                    (found.Position, found.Direction) = (part.Place.ToWorld(found.Position), part.Place.DirectionToWorld(found.Direction).Normalized());
                    best = found;
                }
            });
            SurfacePoint? answer = double.IsFinite(best.Distance) ? new SurfacePoint(best.Position.ToVector3(), best.Direction.ToVector3()) : null;
            foreach (var ground in grounds)
            {
                if (ground.Find(point, along) is { } on && ((Double3)on.Position - point).Length is var away && away < best.Distance)
                {
                    (answer, best.Distance) = (on, away);
                }
            }

            return answer;
        }
    }
}
