//
// CreateRailing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Blocks;

public enum RailingSide
{
    Both,
    Left,
    Right
}

public sealed record CreateRailingRequest
{
    [Description("The line it follows at floor height, as two or more points in metres: [[0, 3, 0], [4, 3, 0]]. Or give stairs.")]
    public IReadOnlyList<Vector3> Path
    {
        get;
        init;
    } = [];

    [Description("Name or id of a straight staircase to put it on: a solid or a group with one flight of steps.")]
    public string? Stairs
    {
        get;
        init;
    }

    [Description("With stairs: on which side, seen on the way up.")]
    public RailingSide Side
    {
        get;
        init;
    }

    [Description("Height of the top of the rail above the floor or the steps, in metres.")]
    public float Height
    {
        get;
        init;
    } = 0.95f;

    [Description("Distance between posts in metres, at most. On stairs there is never more than one per step.")]
    public float Spacing
    {
        get;
        init;
    } = 0.2f;

    [Description("Material of rail and posts.")]
    public string Material
    {
        get;
        init;
    } = "iron";

    [Description("The new group's name, unique in the level. Chosen automatically when left out.")]
    public string? Name
    {
        get;
        init;
    }

    [Description("Name or id of the group to put it in. That of the stairs when left out.")]
    public string? Group
    {
        get;
        init;
    }
}

public sealed class CreateRailing : LevelOperation<CreateRailingRequest>
{
    public override string Name => "create_railing";

    public override string Description =>
        "Creates a railing with a smooth handrail and posts, along the edge of a floor or up a straight staircase.";

    protected override void Execute(CreateRailingRequest request, IEditContext context)
    {
        Requirements.Check("height", request.Height, 0.2, 5);
        Requirements.Check("spacing", request.Spacing, 0.06, 10);
        if (request.Path.Count == 0 == (request.Stairs == null))
        {
            throw new LevelEditException("missing_parameter", "create_railing needs either path or stairs.",
                "path is a list of points at floor height; stairs is the name of a staircase.");
        }

        var shape = new RailingShape(request.Material);
        Entity? stairs = null;
        if (request.Stairs != null)
        {
            stairs = context.Find(request.Stairs);
            UpStairs(request, context, shape);
        }
        else
        {
            AlongPath(request, context, shape);
        }

        var block = Block.Start(context, request.Name, request.Group, stairs, "railing");
        block.Add("posts", shape.Posts);
        block.Add("rail", shape.Rails);
        block.Finish();
    }

    private static void AlongPath(CreateRailingRequest request, IEditContext context, RailingShape shape)
    {
        var path = request.Path.Select(point => (Double3)context.Snap(point)).ToList();
        var ways = path.Zip(path.Skip(1), (from, to) => (to - from) with { Y = 0 }).ToList();
        if (ways.Count == 0 || ways.Exists(way => way.Length < 2 * RailingShape.PostWidth))
        {
            throw new LevelEditException("invalid_path", "The points of path must be at least 0.08 m apart, seen from above.",
                "Give two points or more, such as [[0, 3, 0], [4, 3, 0]].");
        }

        var directions = ways.ConvertAll(way => way.Normalized());
        var sideways = new List<Double3>();
        for (var i = 0; i < path.Count; i++)
        {
            var before = Right(directions[Math.Max(0, i - 1)]);
            var after = Right(directions[Math.Min(i, directions.Count - 1)]);
            var straight = 1 + Double3.Dot(before, after);
            if (straight < 0.1)
            {
                throw new LevelEditException("invalid_path", FormattableString.Invariant($"The path turns back too sharply at point {i} (counted from 0)."),
                    "Make two railings instead.");
            }

            sideways.Add((before + after) * (RailingShape.RailWidth / 2 / straight));
        }

        var under = new Double3(0, request.Height - RailingShape.RailHeight, 0);
        shape.AddRail(path.ConvertAll(point => point + under), sideways);
        for (var i = 0; i < ways.Count; i++)
        {
            // Posts stand in the corners and evenly between them. At both ends of the railing they are moved in to be under the rail.
            var (start, length, direction) = (path[i], ways[i].Length, directions[i]);
            var climb = (path[i + 1].Y - start.Y) / length;
            var from = i == 0 ? RailingShape.PostWidth / 2 : 0;
            var to = length - (i == ways.Count - 1 ? RailingShape.PostWidth / 2 : 0);
            var gaps = Math.Max(1, (int)Math.Ceiling((to - from) / request.Spacing - 1e-6));
            for (var post = i == 0 ? 0 : 1; post <= gaps; post++)
            {
                var foot = start + direction * (from + (to - from) * post / gaps);
                foot = foot with { Y = Ground(foot) };
                shape.AddPost(foot, direction, climb == 0 ? null : Ground);
            }

            double Ground(Double3 point)
            {
                return start.Y + climb * Math.Clamp(Double3.Dot((point - start) with { Y = 0 }, direction), 0, length);
            }
        }
    }

    private static void UpStairs(CreateRailingRequest request, IEditContext context, RailingShape shape)
    {
        var treads = Treads(context, context.FindSolids([request.Stairs!]));
        var name = request.Stairs!;
        if (treads.Count < 2)
        {
            throw new LevelEditException("not_stairs", $"{name} has fewer than two steps.", "Use path for the edge of a floor.");
        }

        var way = (treads[^1].Middle - treads[0].Middle) with { Y = 0 };
        var direction = way.Normalized();
        var right = Right(direction);
        var middle = treads[0].Middle;
        for (var i = 1; i < treads.Count; i++)
        {
            var offset = treads[i].Middle - middle;
            if (way.Length < 0.1 || Math.Abs(Double3.Dot(offset, right)) > 0.05
                                 || Math.Abs(Double3.Dot(offset, direction) - way.Length * i / (treads.Count - 1)) > 0.05
                                 || Math.Abs(offset.Y - (treads[^1].Middle.Y - middle.Y) * i / (treads.Count - 1)) > 0.02)
            {
                throw new LevelEditException("not_stairs", $"{name} is not one straight flight of equal steps.",
                    "Give path instead: the points at the edges of the steps where the railing starts, turns and ends.");
            }
        }

        // The part of the steps' width that all of them have.
        var left = treads.Max(tread => tread.Corners.Min(corner => Double3.Dot(corner - middle, right)));
        var width = treads.Min(tread => tread.Corners.Max(corner => Double3.Dot(corner - middle, right)));
        const double inset = 0.05;
        var run = way.Length / (treads.Count - 1);
        var under = request.Height - RailingShape.RailHeight;
        var climb = (treads[^1].Middle.Y - middle.Y) / way.Length;
        foreach (var side in request.Side switch
                 {
                     RailingSide.Left => (double[])[left + inset],
                     RailingSide.Right => [width - inset],
                     _ => [left + inset, width - inset]
                 })
        {
            // One straight line half a step longer than from the first post to the last.
            var line = new[] { -run / 2, way.Length + run / 2 }.Select(at =>
                middle + right * side + direction * at + new Double3(0, climb * at + under, 0)).ToList();
            var half = right * (RailingShape.RailWidth / 2);
            shape.AddRail(line, [half, half]);
            var every = Math.Max(1, (int)Math.Floor(request.Spacing / run + 1e-6));
            for (var i = 0; i < treads.Count; i++)
            {
                if (i % every == 0 || i == treads.Count - 1)
                {
                    var foot = middle + right * side + direction * (run * i);
                    shape.AddPost(foot with { Y = treads[i].Middle.Y }, direction);
                }
            }
        }
    }

    /// <summary>The horizontal faces one can step on, from the bottom up.</summary>
    private static List<(Double3 Middle, Double3[] Corners)> Treads(IEditContext context, IReadOnlyList<Entity> solids)
    {
        var treads = new List<(Double3, Double3[])>();
        foreach (var entity in solids)
        {
            var solid = context.SolidOf(entity);
            var pose = context.Document.PoseOf(entity);
            foreach (var face in solid.Faces.Where(face => pose.DirectionToWorld(solid.Normal(face)).Y > 0.999))
            {
                var corners = solid.Corners(face).Select(pose.ToWorld).ToArray();
                var min = new Double3(corners.Min(c => c.X), corners.Min(c => c.Y), corners.Min(c => c.Z));
                var max = new Double3(corners.Max(c => c.X), corners.Max(c => c.Y), corners.Max(c => c.Z));
                treads.Add(((min + max) / 2, corners));
            }
        }

        return treads.OrderBy(tread => tread.Item1.Y).ToList();
    }

    private static Double3 Right(Double3 direction)
    {
        return new Double3(-direction.Z, 0, direction.X);
    }
}

internal static class ContextExtensions
{
    public static Solid SolidOf(this IEditContext context, Entity entity)
    {
        return context.Document.TryGetSolid(entity, out var solid)
            ? solid
            : throw new LevelEditException("not_a_solid", $"{context.Document.NameOf(entity)} is not a solid.");
    }
}
