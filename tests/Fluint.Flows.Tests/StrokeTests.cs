//
// StrokeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Xunit;

namespace Fluint.Flows.Tests;

/// <summary>Flows that grow from a line or an area, and what a flow says it takes.</summary>
public class StrokeTests
{
    private const string Posts = """
        {"fluint_flow":1,"takes":["line"]}
        {"name":"walk","box":"along","set":{"every":2},"to":{"out":["post size.in"],"between":["rail size.in"]}}
        {"name":"post size","box":"size","set":{"width":0.1,"height":1,"depth":0.1},"to":{"out":["post.in"]}}
        {"name":"post","box":"piece"}
        {"name":"rail size","box":"size","set":{"height":0.1,"depth":0.05},"to":{"out":["rail.in"]}}
        {"name":"rail","box":"piece"}
        """;

    private const string Stones = """
        {"fluint_flow":1,"takes":["area"]}
        {"name":"lie","box":"scatter","to":{"out":["size.in"]}}
        {"name":"size","box":"size","set":{"width":0.3,"height":0.2,"depth":0.3},"to":{"out":["stone.in"]}}
        {"name":"stone","box":"piece"}
        """;

    private static readonly GrownFrom Square = new([new Vector3(-5, 0, -5), new Vector3(5, 0, -5), new Vector3(5, 0, 5), new Vector3(-5, 0, 5)], 0);

    private static GrowthResult Grow(string text, GrownFrom from, int cores = 1)
    {
        using var host = new FlowHost();
        host.Write("flows/test.flow", text);
        return host.Packet.GetSingleton<IGrowthCalculator>().Grow(new GrowthStart("flows/test.flow", 1, PropertyMap.Empty, from) { Cores = cores }, null, CancellationToken.None);
    }

    [Fact]
    public void EveryCornerOfALineGetsAStep()
    {
        // 7 m to the east and 5 m to the south: 4 steps of 1.75 m and 3 of 1.67 m (rounded from 3.5 and 2.5).
        var grown = Grow(Posts, new GrownFrom([Vector3.Zero, new Vector3(7, 0, 0), new Vector3(7, 0, 5)], 0, true));
        Assert.Empty(grown.Warnings);
        var posts = grown.Pieces.Where(piece => piece.Name.Path.StartsWith("step", StringComparison.Ordinal)).ToList();
        var rails = grown.Pieces.Where(piece => piece.Name.Path.StartsWith("between", StringComparison.Ordinal)).ToList();
        Assert.Contains(posts, post => (post.Pose.Position - new Vector3(7, 0, 0)).Length() < 1e-4);
        Assert.Contains(posts, post => (post.Pose.Position - new Vector3(7, 0, 5)).Length() < 1e-4);
        Assert.Equal(Vector3.Zero, posts[0].Pose.Position);
        Assert.Equal(posts.Count - 1, rails.Count);

        // Each rail reaches from one post to the next.
        for (var i = 0; i < rails.Count; i++)
        {
            Double3 half = new Vector3(rails[i].Size.X / 2, 0, 0);
            Assert.InRange((rails[i].Pose.ToWorld(-half) - posts[i].Pose.Position).Length, 0, 1e-4);
            Assert.InRange((rails[i].Pose.ToWorld(half) - posts[i + 1].Pose.Position).Length, 0, 1e-4);
        }
    }

    [Fact]
    public void ALineDrawnByHandHasNoStepAtEveryPointAndClimbsWithTheLine()
    {
        var points = Enumerable.Range(0, 101).Select(i => new Vector3(i * 0.1f, i * 0.05f, MathF.Sin(i * 0.1f) * 0.3f)).ToArray();
        var grown = Grow(Posts, new GrownFrom([.. points], 0, true));
        Assert.InRange(grown.Pieces.Count(piece => piece.Name.Path.StartsWith("step", StringComparison.Ordinal)), 6, 7);
        Assert.All(grown.Pieces.Where(piece => piece.Name.Path.StartsWith("step", StringComparison.Ordinal)),
            post => Assert.InRange(post.Pose.DirectionToWorld(new Double3(0, 1, 0)).Y, 0.99999, 1.00001));
        Assert.All(grown.Pieces.Where(piece => piece.Name.Path.StartsWith("between", StringComparison.Ordinal)),
            rail => Assert.InRange(rail.Pose.DirectionToWorld(new Double3(1, 0, 0)).Y, 0.3, 0.6));
    }

    [Fact]
    public void AnOutlineIsWalkedAllAround()
    {
        var grown = Grow(Posts.Replace("\"line\"", "\"area\""), Square);
        Assert.Equal(20, grown.Pieces.Count(piece => piece.Name.Path.StartsWith("step", StringComparison.Ordinal)));
        Assert.Equal(20, grown.Pieces.Count(piece => piece.Name.Path.StartsWith("between", StringComparison.Ordinal)));
    }

    [Fact]
    public void WhatIsScatteredStaysWhereItIsWhenTheAreaGrows()
    {
        var small = Grow(Stones, Square).Pieces;
        Assert.InRange(small.Length, 80, 120);
        Assert.All(small, stone => Assert.True(Math.Abs(stone.Pose.Position.X) <= 5 && Math.Abs(stone.Pose.Position.Z) <= 5));
        var large = Grow(Stones, Square with { Points = [.. Square.Points.Select(point => point * 2)] }, 4).Pieces.ToDictionary(piece => piece.Name);
        Assert.All(small, stone => Assert.Equal(stone, large[stone.Name]));
        Assert.True(large.Count > small.Length * 3);
    }

    [Fact]
    public void AFlowThatSaysWhatItTakesRefusesTheRest()
    {
        var exception = Assert.Throws<LevelEditException>(() => Grow(Posts, GrownFrom.Point));
        Assert.Equal("flow_takes", exception.Code);
        Assert.Contains("grows from a line, and this is a point", exception.Message);
        Assert.Equal("flow_takes", Assert.Throws<LevelEditException>(() => Grow(Posts, Square)).Code);
        Assert.NotEmpty(Grow(Stones, Square with { Height = 3 }).Pieces); // The height does no harm.
        Assert.Throws<LevelEditException>(() => Grow(Stones.Replace("area", "volume"), Square));
        Assert.Contains("a single point", Assert.Throws<ScriptException>(() => Grow(Posts.Replace(",\"takes\":[\"line\"]", ""), GrownFrom.Point)).Message);
    }

    [Fact]
    public void WhatAFlowTakesIsInItsFirstLineAndOnlyWhenItSaysSo()
    {
        using var host = new FlowHost();
        var flow = host.Read("""{"fluint_flow":1,"takes":["volume","point"]}""");
        Assert.Equal(new[] { StrokeKind.Point, StrokeKind.Volume }, flow.Takes.ToArray());
        Assert.Contains("\"takes\":[\"point\",\"volume\"]", Encoding.UTF8.GetString(host.Format.Write(flow)));
        Assert.DoesNotContain("takes", Encoding.UTF8.GetString(host.Format.Write(host.Read("""{"fluint_flow":1}"""))));
        Assert.Contains("known are point, line, area, volume", Assert.Throws<LevelEditException>(() => host.Read("""{"fluint_flow":1,"takes":["circle"]}""")).Message);
        host.Write("flows/plain.flow", """{"fluint_flow":1}""");
        Assert.Equal(StrokeKind.Point, Assert.Single(host.Packet.GetSingleton<IGrowthCalculator>().TakesOf("flows/plain.flow")));
    }

    [Fact]
    public void AFlowIsTriedWithWhatItTakes()
    {
        using var host = new FlowHost();
        host.Write("flows/posts.flow", Posts);
        host.Write("flows/stones.flow", Stones);
        Assert.Empty(host.Runner.Check("flows/posts.flow"));
        Assert.Empty(host.Runner.Check("flows/stones.flow"));
    }

    [Fact]
    public void ALineInAFileIsReadBackAndAnOldOutlineStaysWhatItWas()
    {
        const string old = """{"height":2,"outline":[[0,0,0],[4,0,0],[4,0,4]]}""";
        var area = LevelJson.Deserialize<GrownFrom>(old);
        Assert.Equal(StrokeKind.Volume, area.Kind);
        Assert.Equal(old, LevelJson.Serialize(area));
        var line = new GrownFrom(area.Points, 0, true);
        Assert.Equal(StrokeKind.Line, line.Kind);
        Assert.Equal(line, LevelJson.Deserialize<GrownFrom>(LevelJson.Serialize(line)));
        Assert.NotEqual(line, line with { IsLine = false });
    }

    [Fact]
    public void AxesBecomeTheRotationThatHasThem()
    {
        var random = new Random(5);
        for (var i = 0; i < 1000; i++)
        {
            var (up, east) = (Any(), Any());
            var pose = new Pose(Vector3.Zero, Pose.RotationFromAxes(up, east));
            Assert.InRange((pose.DirectionToWorld(new Double3(0, 1, 0)) - up.Normalized()).Length, 0, 1e-5);
            Assert.InRange(Math.Abs(Double3.Dot(pose.DirectionToWorld(new Double3(0, 0, 1)), east)), 0, 1e-5);
            Assert.True(Double3.Dot(pose.DirectionToWorld(new Double3(1, 0, 0)), east) > 0);
        }

        Assert.Equal(Quaternion.Identity, Pose.RotationFromAxes(new Double3(0, 1, 0), new Double3(1, 0, 0)));

        Double3 Any()
        {
            return new Double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
        }
    }
}
