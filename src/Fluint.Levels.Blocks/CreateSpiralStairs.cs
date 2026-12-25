//
// CreateSpiralStairs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Blocks;

public sealed record CreateSpiralStairsRequest
{
    [Description("The middle of the staircase at floor height, in metres as [x, y, z].")]
    public required Vector3 Center
    {
        get;
        init;
    }

    [Description("How high to climb, in metres. The last step is this high.")]
    public required float Height
    {
        get;
        init;
    }

    [Description("Distance from the middle to the outer edge, in metres.")]
    public float Radius
    {
        get;
        init;
    } = 1.2f;

    [Count(3, 200)]
    [Description("Number of steps, 3 to 200. Chosen for steps of about 0.18 m when left out.")]
    public int? Steps
    {
        get;
        init;
    }

    [Description("How many full turns. More than one means walking under the upper steps: height / turns is the space there.")]
    public float Turns
    {
        get;
        init;
    } = 1;

    [Description("Where the first step is, seen from the middle.")]
    public HorizontalDirection Start
    {
        get;
        init;
    } = HorizontalDirection.South;

    [Description("Whether it climbs clockwise, seen from above.")]
    public bool Clockwise
    {
        get;
        init;
    }

    [Description("Radius of the post in the middle, in metres.")]
    public float PostRadius
    {
        get;
        init;
    } = 0.12f;

    [Description("Whether there is a railing at the outer edge.")]
    public bool Railing
    {
        get;
        init;
    } = true;

    [Description("Height of the top of the handrail above the steps, in metres.")]
    public float RailingHeight
    {
        get;
        init;
    } = 0.95f;

    [Description("Material of steps and post.")]
    public string Material
    {
        get;
        init;
    } = "stone";

    [Description("Material of the railing.")]
    public string RailingMaterial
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

    [Description("Name or id of the group to put it in. Created when there is none with that name.")]
    public string? Group
    {
        get;
        init;
    }
}

public sealed class CreateSpiralStairs : LevelOperation<CreateSpiralStairsRequest>
{
    private const int PartsPerStep = 4;

    public override string Name => "create_spiral_stairs";

    public override string Description =>
        "Creates a spiral staircase around a post, as a group of four solids: post, steps, and a railing with a smooth handrail.";

    protected override void Execute(CreateSpiralStairsRequest request, IEditContext context)
    {
        Requirements.Check("height", request.Height, 0.3, 100);
        Requirements.Check("post_radius", request.PostRadius, 0.02, 5);
        Requirements.Check("radius", request.Radius, request.PostRadius + 0.3, 50);
        Requirements.Check("turns", request.Turns, 0.1, 50, "");
        Requirements.Check("railing_height", request.RailingHeight, 0.2, 3);
        var steps = request.Steps ?? Math.Max(3, (int)Math.Ceiling(request.Height / 0.18 - 1e-6));
        Requirements.Check("steps", steps, 3, 200, "");
        var turn = 2 * Math.PI * request.Turns / steps;
        if (turn > Math.PI / 3)
        {
            throw new LevelEditException("out_of_range", FormattableString.Invariant($"Each step would turn by {turn * 180 / Math.PI:0} degrees."),
                "Use more steps or fewer turns: 60 degrees per step at most.");
        }

        Double3 center = context.Snap(request.Center);
        double height = request.Height;
        var rise = height / steps;
        var first = request.Start switch
        {
            HorizontalDirection.East => 0,
            HorizontalDirection.North => 0.5,
            HorizontalDirection.West => 1,
            _ => 1.5
        } * Math.PI;

        var block = Block.Start(context, request.Name, request.Group, null, "spiral-stairs");
        var post = new SolidBuilder { Material = request.Material };
        AddPrism(post, Enumerable.Range(0, 16).Select(i => On(request.PostRadius, i * Math.PI / 8 / turn)).ToList(), 0, height);
        block.Add("post", post.Build());

        // The steps start at the flat sides of the post. Each reaches a little under the next one, but is not so thick
        // that they touch.
        var tread = new SolidBuilder { Material = request.Material };
        var thickness = Math.Min(0.12, rise * 0.6);
        for (var i = 0; i < steps; i++)
        {
            var outer = Enumerable.Range(0, PartsPerStep + 1).Select(part => On(request.Radius, i + part * 1.15 / PartsPerStep));
            AddPrism(tread, [.. outer, .. PostEdge(i + 1.15, i)], rise * (i + 1) - thickness, rise * (i + 1));
        }

        block.Add("steps", tread.Build());
        if (request.Railing)
        {
            var railing = new RailingShape(request.RailingMaterial);
            var edge = request.Radius - 0.05;
            var line = new List<Double3>();
            var sideways = new List<Double3>();
            for (var i = 0; i <= steps * PartsPerStep; i++)
            {
                // Over the middle of every step it has the right height, and between them it climbs evenly.
                var at = (double)i / PartsPerStep;
                line.Add(On(edge, at) + new Double3(0, rise * (at + 0.5) + request.RailingHeight - RailingShape.RailHeight, 0));
                sideways.Add(On(RailingShape.RailWidth / 2, at) - center);
            }

            railing.AddRail(line, sideways);
            for (var i = 0; i < steps; i++)
            {
                var outwards = On(1, i + 0.5) - center;
                railing.AddPost(On(edge, i + 0.5) + new Double3(0, rise * (i + 1), 0), new Double3(-outwards.Z, 0, outwards.X));
            }

            block.Add("posts", railing.Posts);
            block.Add("rail", railing.Rails);
        }

        block.Finish();
        return;

        // A point at a distance from the middle, at an angle counted in steps.
        Double3 On(double radius, double step)
        {
            var angle = first + (request.Clockwise ? -1 : 1) * step * turn;
            return center + new Double3(radius * Math.Cos(angle), 0, -radius * Math.Sin(angle));
        }

        // Along the surface of the post, which has 16 flat sides: the points at both angles and the corners between them.
        IEnumerable<Double3> PostEdge(double from, double to)
        {
            var side = Math.PI / 8 / turn; // The post's corners are this many steps apart.
            yield return OnPost(from);
            for (var corner = (int)Math.Ceiling(from / side - 1e-6) - 1; corner * side > to + 1e-6; corner--)
            {
                yield return On(request.PostRadius, corner * side);
            }

            yield return OnPost(to);

            Double3 OnPost(double step)
            {
                var into = (step / side - Math.Floor(step / side) - 0.5) * Math.PI / 8;
                return On(request.PostRadius * Math.Cos(Math.PI / 16) / Math.Cos(into), step);
            }
        }

        void AddPrism(SolidBuilder builder, IReadOnlyList<Double3> outline, double from, double to)
        {
            var low = outline.Select(point => builder.AddVertex(point + new Double3(0, from, 0))).ToArray();
            var high = outline.Select(point => builder.AddVertex(point + new Double3(0, to, 0))).ToArray();
            builder.AddFace(low.Reverse().ToArray());
            builder.AddFace(high);
            for (var i = 0; i < low.Length; i++)
            {
                var next = (i + 1) % low.Length;
                builder.AddFace(low[i], low[next], high[next], high[i]);
            }
        }
    }
}
