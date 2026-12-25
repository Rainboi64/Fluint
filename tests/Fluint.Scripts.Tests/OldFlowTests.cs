//
// OldFlowTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.RegularExpressions;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Scripts.Tests;

/// <summary>The samples against the old flows that they come from, turned into scripts. <see cref="FromFlowTests" /> shows that those do what the flows did.</summary>
public sealed partial class OldFlowTests(ITestOutputHelper output) : IDisposable
{
    private readonly ScriptHost _host = new();

    internal static readonly GrownFrom Bent = new([new Vector3(0, 0, 0), new Vector3(9, 0, 0), new Vector3(9, 0, 7), new Vector3(4, 0, 9)], 0, true);
    internal static readonly GrownFrom Square = new([new Vector3(-6, 0, -5), new Vector3(5, 0, -5), new Vector3(6, 0, 5), new Vector3(-5, 0, 4)], 0);

    public void Dispose()
    {
        _host.Dispose();
    }

    public static string OldSample(string name)
    {
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "flows", $"{name}.flow"));
    }

    private static string Convert(ScriptHost host, string text)
    {
        host.Write("flows/old.flow", text);
        return host.Packet.GetSingleton<IOldFlows>().Convert("flows/old.flow", CommandCaller.Console).Script;
    }

    private string Write(string text)
    {
        _host.Write("scripts/new.script", text);
        return "scripts/new.script";
    }

    private GrowthResult Grow(string path, GrownFrom from, int seed, ISurface? on = null)
    {
        return _host.Packet.GetSingleton<IGrowthCalculator>().Grow(new GrowthStart(path, seed, PropertyMap.Empty, from) { On = on }, null, CancellationToken.None);
    }

    /// <summary>Whether they fill the same space, however their axes and pieces are called.</summary>
    internal static void AssertSame(IEnumerable<Piece> before, IEnumerable<Piece> after)
    {
        var rest = after.Select(piece => (piece.Material, piece.Name, Corners: Corners(piece))).ToList();
        foreach (var piece in before)
        {
            var corners = Corners(piece);
            var found = rest.FindIndex(other => other.Material == piece.Material && corners.TrueForAll(corner => other.Corners.Exists(at => (at - corner).LengthSquared() < 1e-6)));
            Assert.True(found >= 0, $"Nothing fills the space of {piece.Name}, {piece.Size} at {piece.Pose.Position}.");
            rest.RemoveAt(found);
        }

        Assert.Empty(rest);

        static List<Vector3> Corners(Piece piece)
        {
            return [.. Enumerable.Range(0, 8).Select(i => piece.Pose.ToWorld(Pose.At(new Vector3(((i & 1) - 0.5f) * piece.Size.X, (i >> 1 & 1) * piece.Size.Y, ((i >> 2) - 0.5f) * piece.Size.Z))).Position)];
        }
    }

    [Theory]
    [InlineData("tree", "leafy-tree", "point")]
    [InlineData("snowflake", "snowflake", "point")]
    [InlineData("ivy", "ivy", "point")]
    [InlineData("stones", "stones", "area")]
    [InlineData("fence", "fence", "line")]
    [InlineData("fence", "fence", "area")]
    public void ASampleIsLikeItsOldFlow(string old, string sample, string kind)
    {
        var from = kind == "point" ? GrownFrom.Point : kind == "line" ? Bent : Square;
        ISurface? wall = old == "ivy" ? new Corner() : null;

        // Without chance they fill the same space.
        var calmFlow = ByChance().Replace(OldSample(old), "\"$1_by_chance\":0").Replace("\"box\":\"scatter\",\"set\":{", "\"box\":\"scatter\",\"set\":{\"chance\":0,\"turn\":false,");
        var calmScript = Random().Replace(ScriptHost.Sample(sample), match => $"\"from\":{Middle(match)},\"to\":{Middle(match)}").Replace("\"box\":\"points-in-area\"", "\"box\":\"points-in-area\",\"set\":{\"chance\":0,\"turn\":false}");
        if (old == "stones")
        {
            calmScript = calmScript.Replace("\"from\":180,\"to\":180", "\"from\":0,\"to\":0");
        }

        var (before, after) = (Grow(Convert(_host, calmFlow), from, 1, wall), Grow(Write(calmScript), from, 1, wall));
        output.WriteLine($"{old} {kind}: {before.Pieces.Length} and {after.Pieces.Length} pieces");
        AssertSame(before.Pieces, after.Pieces);

        // With chance they are as large on average.
        var seeds = Enumerable.Range(1, 60).ToList();
        _host.Project.Delete("scripts/old.script");
        var sizes = new[] { Convert(_host, OldSample(old)), Write(ScriptHost.Sample(sample)) }.Select(path => seeds.Select(seed => Grow(path, from, seed, wall)).SelectMany(grown => grown.Pieces).ToList()).ToList();
        foreach (var material in sizes[0].Select(piece => piece.Material).Distinct())
        {
            var (a, b) = (Of(sizes[0]), Of(sizes[1]));
            output.WriteLine($"{material}: {a.Count} and {b.Count}, {a.High:0.000} and {b.High:0.000} m long, {a.Wide:0.000} and {b.Wide:0.000} m thick, {a.Up:0.00} and {b.Up:0.00} m above the ground, {a.Out:0.00} and {b.Out:0.00} m from the middle");
            Assert.InRange(b.Count, a.Count * 0.97, a.Count * 1.03);
            Assert.Equal(a.High, b.High, a.High * 0.05);
            Assert.Equal(a.Wide, b.Wide, a.Wide * 0.05);
            Assert.Equal(a.Up, b.Up, Math.Abs(a.Up) * 0.05 + 0.03);
            Assert.Equal(a.Out, b.Out, a.Out * 0.05 + 0.03);

            (int Count, double High, double Wide, double Up, double Out) Of(List<Piece> pieces)
            {
                var some = pieces.Where(piece => piece.Material == material).ToList();
                return (some.Count, some.Average(piece => piece.Size.Y), some.Average(piece => piece.Size.X * piece.Size.Z), some.Average(piece => piece.Pose.Position.Y),
                    some.Average(piece => (piece.Pose.Position with { Y = 0 }).Length()));
            }
        }

        static string Middle(Match match)
        {
            return ((double.Parse(match.Groups[1].Value) + double.Parse(match.Groups[2].Value)) / 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    [Fact]
    public void LifeIsTheSameInEveryGeneration()
    {
        using var old = new ScriptHost();
        old.Runner.Start(old.Session, new RunStart { Path = Convert(old, OldSample("life")), Speed = 0, Ticks = 0 });
        _host.Start(ScriptHost.Sample("life"));
        old.Step();
        _host.Step();
        for (var generation = 0; generation < 150; generation++)
        {
            var (a, b) = (old.Player.ReadGrid(old.Level, "alive"), _host.Player.ReadGrid(_host.Level, "Alive"));
            Assert.Equal(a, b);
            old.Step();
            _host.Step();
        }

        output.WriteLine($"{_host.Player.ReadGrid(_host.Level, "Alive").Sum()} alive");
    }

    [Fact]
    public void AntsWalkAndMarkAsMuch()
    {
        using var old = new ScriptHost();
        old.Runner.Start(old.Session, new RunStart { Path = Convert(old, OldSample("ants")), Speed = 0, Ticks = 0, Seed = 3 });
        _host.Start(ScriptHost.Sample("ants"), 3);
        foreach (var seconds in new[] { 2, 10, 20 })
        {
            Until(old);
            Until(_host);
            var (a, b) = (old.Player.ReadGrid(old.Level, "trail").Sum(), _host.Player.ReadGrid(_host.Level, "Trail").Sum());
            output.WriteLine($"after {seconds} s: {a} and {b} cells are marked");
            Assert.InRange(b, a * 0.8, a * 1.2);

            void Until(ScriptHost host)
            {
                while (host.Player.GetStatus(host.Level)!.Time < seconds)
                {
                    host.Player.Step(host.Level, 100);
                    host.Wait();
                }
            }
        }
    }

    [GeneratedRegex("\"([a-z]+)_by_chance\":[0-9.]+")]
    private static partial Regex ByChance();

    [GeneratedRegex("(?<=\"box\":\"random\".*)\"from\":(-?[0-9.]+),\"to\":(-?[0-9.]+)")]
    private static partial Regex Random();

    /// <summary>A floor and a wall one metre to the north.</summary>
    internal sealed class Corner : ISurface
    {
        public SurfacePoint? Find(Vector3 point, Vector3 along = default)
        {
            return point.Y < point.Z + 1 ? new SurfacePoint(point with { Y = 0 }, new Vector3(0, 1, 0)) : new SurfacePoint(point with { Z = -1 }, new Vector3(0, 0, 1));
        }
    }
}
