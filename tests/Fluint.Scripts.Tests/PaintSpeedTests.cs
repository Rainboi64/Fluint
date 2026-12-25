//
// PaintSpeedTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Scripts.Tests;

/// <summary>Many small things on one large one. The limits of the work are far away from what it takes, so that they only notice when something is done once for each pair.</summary>
public class PaintSpeedTests(ITestOutputHelper output)
{
    private const string Ground = """
        {"fluint_script":1}
        {"variable":"high","type":"number","default":0.5,"setting":true}
        {"name":"area","box":"grow-from-area","then":"each"}
        {"name":"high","box":"get:high"}
        {"name":"lie","box":"points-in-area","set":{"every":0.5,"chance":0,"turn":false},"from":{"points":"area.points"}}
        {"name":"each","box":"for-each","from":{"list":"lie"},"then":{"each":"piece"}}
        {"name":"piece","box":"make-block","set":{"thick":0.5},"from":{"at":"each.item","long":"high"}}
        """;

    private const string Small = """
        {"fluint_script":1}
        {"name":"seed","box":"grow-from-point","then":"stem"}
        {"name":"on","box":"on-surface","from":{"at":"seed.place"}}
        {"name":"stem","box":"make-block","set":{"long":0.6,"thick":0.1},"from":{"at":"on.place"},"then":"five"}
        {"name":"five","box":"repeat","set":{"times":5},"then":{"each":"twig"}}
        {"name":"around","box":"times","set":{"b":72},"from":{"a":"five.number"}}
        {"name":"side","box":"turn","set":{"tilt":40},"from":{"from":"stem.top","around":"around"}}
        {"name":"twig","box":"make-block","set":{"long":0.4,"thick":0.07},"from":{"at":"side"}}
        """;

    [Fact]
    public void AStrokeOf500ThingsOnSomethingWith20000PiecesStaysCheap()
    {
        using var host = new ScriptHost();
        host.Write("scripts/ground.script", Ground);
        host.Write("scripts/small.script", Small);
        host.Do("""{"op":"paint","script":"ground","points":[[0,0,0],[50,0,0],[50,0,100],[0,0,100]]}""");
        var ground = host.Level.IdOf(host.Level.FindByName("ground-1")[0]);
        Grow("the ground grows", 1_000);
        Assert.Equal(20000, host.Level.Growths.Of(ground).Pieces.Length);

        var stroke = new Stroke(new Brush("scripts/small.script", StrokeKind.Point, 1, 4, 0.5f), [new Vector3(5, 0.5f, 5), new Vector3(45, 0.5f, 50), new Vector3(8, 0.5f, 90)]);
        var strokes = host.Packet.GetSingleton<IStrokes>();
        Time("the first preview", () => strokes.Plan(host.Level, stroke), 5000, 60_000);
        Time("the next previews, each", () => { for (var i = 0; i < 20; i++) { strokes.Plan(host.Level, stroke with { Seed = i }); } }, 20 * 250, 4_000, 20);
        var count = strokes.Plan(host.Level, stroke).Length;
        Assert.InRange(count, 400, 600);
        Time($"paint {count} things", () => host.Do("""{"op":"paint","script":"small","points":[[5,0.5,5],[45,0.5,50],[8,0.5,90]],"spacing":1,"width":4,"chance":0.5}"""), 5000, 170_000);
        Grow($"{count} things grow", 10_000);
        var before = Recipes();
        Time("move the ground", () => host.Do("""{"op":"translate","objects":["ground-1"],"by":[3,1,0]}"""), 5000, 180_000);
        Grow("after moving", 1_000);
        Assert.Equal(before, Recipes()); // They went along, and none of them had to grow.
        host.Do("""{"op":"set_growth","objects":["ground-1"],"settings":{"high":0.8}}""");
        Grow("the ground gets another form and everything grows again", 40_000);
        Assert.NotEqual(before, Recipes());
        var things = host.Level.Objects().Where(entity => host.Level.NameOf(entity).StartsWith("small", StringComparison.Ordinal)).ToList();
        Assert.All(things, thing => Assert.Equal(1.8, host.Level.PoseOf(thing).ToWorld((Double3)host.Level.Growths.Of(host.Level.IdOf(thing)).Pieces.Single(piece => piece.Name.Path == "stem").Pose.Position).Y, 2));

        string?[] Recipes()
        {
            return [.. host.Level.Objects().Select(entity => host.Level.Growths.Of(host.Level.IdOf(entity)).Recipe)];
        }

        void Grow(string what, long kilobytes)
        {
            var (prefabs, grower, longest) = (host.Packet.GetSingleton<IPrefabs>(), host.Packet.GetSingleton<IGrower>(), 0.0);
            // It looks again when something is ready and not all the time, so it costs the same however long the threads take.
            Time(what, () =>
            {
                for (Update(); host.Level.Growths.Unfinished.Count > 0; Update())
                {
                    Assert.True(grower.Wait(host.Level, Patient.Limit), $"{what}: this did not happen in {Patient.Limit.TotalMinutes} minutes.");
                }
            }, 30000, kilobytes);
            Assert.Empty(host.Level.Growths.Unfinished);
            output.WriteLine($"    the longest pause for the window: {longest:0.0} ms");

            void Update()
            {
                var clock = Stopwatch.StartNew();
                prefabs.Update(host.Level);
                longest = Math.Max(longest, clock.Elapsed.TotalMilliseconds);
            }
        }

        void Time(string what, Action action, double most, long kilobytes, int times = 1)
        {
            var clock = Stopwatch.StartNew();
            var work = Measured.Bytes(action) / times;
            var took = clock.Elapsed.TotalMilliseconds;
            output.WriteLine($"{what}: {took / times:0.0} ms, {work / 1000} kB");
            Assert.True(work / 1000 <= kilobytes, $"{what}: {work / 1000} kB, and it should be at most {kilobytes}.");
            Measured.Under(most, took, what);
        }
    }
}
