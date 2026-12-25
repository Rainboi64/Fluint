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

namespace Fluint.Flows.Tests;

/// <summary>Many small things on one large one. The limits of the work are far away from what it takes, so that they only notice when something is done once for each pair.</summary>
public class PaintSpeedTests(ITestOutputHelper output)
{
    private const string Ground = """
        {"fluint_flow":1,"takes":["area"],"settings":{"high":0.5}}
        {"name":"lie","box":"scatter","set":{"every":0.5,"chance":0,"turn":false},"to":{"out":["size.in"]}}
        {"name":"size","box":"size","set":{"width":0.5,"height":"$high","depth":0.5},"to":{"out":["piece.in"]}}
        {"name":"piece","box":"piece"}
        """;

    private const string Small = """
        {"fluint_flow":1}
        {"name":"seed","box":"grown-from","to":{"out":["size.in"]}}
        {"name":"size","box":"size","set":{"width":0.1,"height":0.6,"depth":0.1},"to":{"out":["on.in"]}}
        {"name":"on","box":"on","set":{"turn":"away"},"to":{"out":["piece.in","split.in"]}}
        {"name":"split","box":"split","set":{"count":5},"to":{"out":["piece.in"]}}
        {"name":"piece","box":"piece","set":{"name":"stem"}}
        """;

    [Fact]
    public void AStrokeOf500ThingsOnSomethingWith20000PiecesStaysCheap()
    {
        using var host = new FlowHost();
        host.Write("flows/ground.flow", Ground);
        host.Write("flows/small.flow", Small);
        host.Do("""{"op":"paint","flow":"ground","points":[[0,0,0],[50,0,0],[50,0,100],[0,0,100]]}""");
        var ground = host.Level.IdOf(host.Level.FindByName("ground-1")[0]);
        Grow("the ground grows");
        Assert.Equal(20000, host.Level.Growths.Of(ground).Pieces.Length);

        var stroke = new Stroke(new Brush("flows/small.flow", StrokeKind.Point, 1, 4, 0.5f), [new Vector3(5, 0.5f, 5), new Vector3(45, 0.5f, 50), new Vector3(8, 0.5f, 90)]);
        var strokes = host.Packet.GetSingleton<IStrokes>();
        Time("the first preview", () => strokes.Plan(host.Level, stroke), 5000, 60_000);
        Time("the next previews, each", () => { for (var i = 0; i < 20; i++) { strokes.Plan(host.Level, stroke with { Seed = i }); } }, 20 * 250, 4_000, 20);
        var count = strokes.Plan(host.Level, stroke).Length;
        Assert.InRange(count, 400, 600);
        Time($"paint {count} things", () => host.Do("""{"op":"paint","flow":"small","points":[[5,0.5,5],[45,0.5,50],[8,0.5,90]],"spacing":1,"width":4,"chance":0.5}"""), 5000, 170_000);
        Grow($"{count} things grow");
        var before = Recipes();
        Time("move the ground", () => host.Do("""{"op":"translate","objects":["ground-1"],"by":[3,1,0]}"""), 5000, 180_000);
        Grow("after moving");
        Assert.Equal(before, Recipes()); // They went along, and none of them had to grow.
        host.Do("""{"op":"set_growth","objects":["ground-1"],"settings":{"high":0.8}}""");
        Grow("the ground gets another form and everything grows again");
        Assert.NotEqual(before, Recipes());
        var things = host.Level.Objects().Where(entity => host.Level.NameOf(entity).StartsWith("small", StringComparison.Ordinal)).ToList();
        Assert.All(things, thing => Assert.Equal(1.8, host.Level.PoseOf(thing).ToWorld((Double3)host.Level.Growths.Of(host.Level.IdOf(thing)).Pieces.Single(piece => piece.Name.Path == "stem").Pose.Position).Y, 2));

        string?[] Recipes()
        {
            return [.. host.Level.Objects().Select(entity => host.Level.Growths.Of(host.Level.IdOf(entity)).Recipe)];
        }

        void Grow(string what)
        {
            var (prefabs, longest) = (host.Packet.GetSingleton<IPrefabs>(), 0.0);
            Time(what, () =>
            {
                Update();
                Patient.Until(() => host.Level.Growths.Unfinished.Count == 0, Update);
            }, 30000, 240_000);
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
