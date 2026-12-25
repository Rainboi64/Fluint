//
// GrowthTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Xunit;

namespace Fluint.Flows.Tests;

/// <summary>Flows that grow a living object, calculated without a level.</summary>
public class GrowthTests
{
    private const string Endless = """
        {"fluint_flow":1}
        {"name":"seed","box":"grown-from","to":{"out":["size.in"]}}
        {"name":"size","box":"size","set":{"width":1,"height":1,"depth":1},"to":{"out":["twig.in"]}}
        {"name":"twig","box":"split","set":{"count":COUNT,"length":1,"thickness":1,"name":"t"},"to":{"out":["back.in"]}}
        {"name":"back","box":"wait","set":{"seconds":0.001},"to":{"out":["twig.in"]}}
        {"name":"piece","box":"piece"}
        """;

    private static GrowthResult Grow(FlowHost host, string path, int seed = 1, PropertyMap? settings = null, int? cores = null, RunLimits? limits = null)
    {
        return host.Packet.GetSingleton<IGrowthCalculator>().Grow(new GrowthStart(path, seed, settings ?? PropertyMap.Empty, GrownFrom.Point) { Cores = cores, Limits = limits }, null, CancellationToken.None);
    }

    private static FlowHost Sample(string name)
    {
        var host = new FlowHost();
        host.Write($"flows/{name}.flow", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", $"{name}.flow")));
        return host;
    }

    /// <summary>To the last bit, which comparing the numbers would not show.</summary>
    private static string Bits(GrowthResult grown)
    {
        return string.Join('\n', grown.Pieces.Select(piece => $"{piece.Name} {piece.Material} {piece.Prefab} " + string.Join(' ', new[]
        {
            piece.Pose.Position.X, piece.Pose.Position.Y, piece.Pose.Position.Z, piece.Pose.Rotation.X, piece.Pose.Rotation.Y, piece.Pose.Rotation.Z, piece.Pose.Rotation.W,
            piece.Size.X, piece.Size.Y, piece.Size.Z
        }.Select(number => BitConverter.SingleToUInt32Bits(number).ToString("x8")))));
    }

    [Fact]
    public void TheSampleTreeHasATrunkBranchesAndLeaves()
    {
        using var host = Sample("tree");
        var tree = Grow(host, "flows/tree.flow");
        Assert.Empty(tree.Warnings);
        Assert.Equal(1 + 3 + 9 + 27 + 81 + 162, tree.Pieces.Length);
        Assert.Equal(tree.Pieces.Length, tree.Pieces.Select(piece => piece.Name).Distinct().Count());
        Assert.Contains(tree.Pieces, piece => piece.Name.Path == "trunk" && piece.Material == "wood");
        Assert.Contains(tree.Pieces, piece => piece.Name.Path == "trunk/branch 3/branch 1/branch 2/branch 1/leaves 2" && piece.Material == "leaves");
        Assert.Empty(host.Runner.Check("flows/tree.flow"));
        var top = tree.Pieces.Max(piece => piece.Pose.ToWorld(new Vector3(0, piece.Size.Y, 0)).Y);
        Assert.InRange(top, 3, 9);
    }

    [Fact]
    public void AWireKeepsSomeOfWhatWentThroughForAPicture()
    {
        using var host = Sample("tree");
        var wires = Grow(host, "flows/tree.flow").Wires;
        Assert.Equal("trunk", Assert.Single(wires.Single(wire => wire.To == "trunk.in").Forms!).Name.Path);
        var branches = wires.Single(wire => wire.To == "bark.in");
        Assert.Equal((120, 64), (branches.Total, branches.Forms!.Count));
        Assert.All(branches.Forms, form => Assert.StartsWith("trunk/branch", form.Name.Path, StringComparison.Ordinal));
        Assert.Equal(branches.Forms.Count, branches.Forms.Select(form => form.Name).Distinct().Count());
    }

    [Fact]
    public void AFractalNeedsNoOtherBoxes()
    {
        using var host = Sample("snowflake");
        Assert.Empty(host.Runner.Check("flows/snowflake.flow"));
        Assert.Equal(6 + 36 + 216, Grow(host, "flows/snowflake.flow").Pieces.Length);
    }

    [Fact]
    public void TheResultIsTheSameToTheLastBitOnOneCoreAndOnAll()
    {
        using var host = Sample("tree");
        var settings = PropertyMap.Empty.WithNumber("levels", 7);
        var alone = Bits(Grow(host, "flows/tree.flow", 5, settings, 1));
        Assert.Equal(alone, Bits(Grow(host, "flows/tree.flow", 5, settings, Environment.ProcessorCount)));
        Assert.Equal(alone, Bits(Grow(host, "flows/tree.flow", 5, settings, 3)));
        Assert.NotEqual(alone, Bits(Grow(host, "flows/tree.flow", 6, settings, 1)));
    }

    [Fact]
    public void ANameAndItsChanceStayWhenASettingChanges()
    {
        using var host = Sample("tree");
        var three = Grow(host, "flows/tree.flow", 1, PropertyMap.Empty.WithNumber("levels", 3).WithNumber("lean", 0)).Pieces.ToDictionary(piece => piece.Name);
        var four = Grow(host, "flows/tree.flow", 1, PropertyMap.Empty.WithNumber("levels", 3).WithNumber("lean", 0).WithNumber("branches", 4)).Pieces.ToDictionary(piece => piece.Name);
        Assert.All(three.Keys, name => Assert.Contains(name, four.Keys));

        // How long a branch is is left to chance, and it stays what it was with one more beside it.
        Assert.Equal(three[new PieceName("trunk/branch 2/branch 3")].Size, four[new PieceName("trunk/branch 2/branch 3")].Size);
    }

    [Fact]
    public void AFlowThatNeverEndsNamesTheBox()
    {
        using var host = new FlowHost(limits: new PatientLimits(10_000)); // Also for the check below.
        host.Write("flows/round.flow", Endless.Replace("COUNT", "1"));
        var exception = Assert.Throws<ScriptException>(() => Grow(host, "flows/round.flow", limits: new RunLimits { SecondsToGrow = 10_000, StepsToGrow = 100 }));
        Assert.Equal("back", exception.Box);
        Assert.Contains("100 steps", exception.Message);

        host.Write("flows/round.flow", Endless.Replace("COUNT", "3"));
        exception = Assert.Throws<ScriptException>(() => Grow(host, "flows/round.flow", limits: new RunLimits { SecondsToGrow = 10_000, WaitingThings = 10_000 }));
        Assert.Contains("10000", exception.Message);
        Assert.Contains(host.Runner.Check("flows/round.flow"), problem => problem.IsError);
    }

    [Fact]
    public void AFlowThatGrowsTooMuchNamesTheBox()
    {
        using var host = Sample("tree");
        var exception = Assert.Throws<ScriptException>(() => Grow(host, "flows/tree.flow", settings: PropertyMap.Empty.WithNumber("levels", 12)));
        Assert.Equal("bark", exception.Box);
        Assert.Contains("20000 pieces", exception.Message);
    }

    [Fact]
    public void ABoxThatHangsIsLeftBehind()
    {
        using var host = new FlowHost(modules => modules.AddInstanced(typeof(Hangs)));
        host.Write("flows/hang.flow", """
            {"fluint_flow":1}
            {"name":"seed","box":"grown-from","to":{"out":["stuck.in"]}}
            {"name":"stuck","box":"hangs","to":{"out":["piece.in"]}}
            {"name":"piece","box":"piece"}
            """);
        var exception = Assert.Throws<ScriptException>(() => Grow(host, "flows/hang.flow", limits: new RunLimits { SecondsPerTick = 1.5 }));
        Hangs.Release.Set(); // Only now, so nobody has waited for it.
        Assert.Equal("stuck", exception.Box);
    }

    [Fact]
    public void PiecesWithoutNamesOfTheirOwnAreWarnedAbout()
    {
        using var host = new FlowHost(modules => modules.AddInstanced(typeof(Nameless)));
        host.Write("flows/nameless.flow", """
            {"fluint_flow":1}
            {"name":"seed","box":"grown-from","to":{"out":["size.in"]}}
            {"name":"size","box":"size","set":{"width":1,"height":3,"depth":1},"to":{"out":["cut.in"]}}
            {"name":"cut","box":"nameless","to":{"out":["piece.in"]}}
            {"name":"piece","box":"piece"}
            """);
        var warning = Assert.Single(host.Runner.Check("flows/nameless.flow"));
        Assert.False(warning.IsError);
        Assert.Equal("piece", warning.Box);
        Assert.Equal(["piece", "piece (2)", "piece (3)"], Grow(host, "flows/nameless.flow").Pieces.Select(piece => piece.Name.Path));
    }

    [Fact]
    public void AGrowingFlowDoesNotRunOnALevelAndAnOrdinaryOneDoesNotGrow()
    {
        using var host = Sample("tree");
        Assert.Equal("flow_grows", Assert.Throws<LevelEditException>(() => host.Runner.Start(host.Session, new RunStart { Path = "flows/tree.flow" })).Code);
        host.Write("flows/plain.flow", """
            {"fluint_flow":1}
            {"name":"start","box":"start"}
            """);
        Assert.Equal("flow_grows_nothing", Assert.Throws<LevelEditException>(() => Grow(host, "flows/plain.flow")).Code);
    }

    [Fact]
    public void ASpaceIsNoPlaceInTheLevel()
    {
        using var host = new FlowHost();
        host.Write("flows/mixed.flow", """
            {"fluint_flow":1}
            {"name":"seed","box":"grown-from","to":{"out":["place.in"]}}
            {"name":"place","box":"place"}
            """);
        Assert.Contains(host.Runner.Check("flows/mixed.flow"), problem => problem is { IsError: true, Box: "place" });
    }

    [Fact]
    public void ASliceKeepsPlaceAndTilt()
    {
        var space = new Space(new Pose(new Vector3(1, 2, 3), Pose.About(LevelAxis.Z, 90)), new Vector3(2, 6, 4), default);
        var floors = space.Slice(LevelAxis.Y, 3);
        Assert.Equal(new Vector3(2, 2, 4), floors[1].Size);
        Assert.Equal(-1, floors[1].Place.Position.X, 5); // Up is to the west now.
        Assert.Equal("floor 2", floors[1].Named("floor", 2).Name.Path);
        var wide = space.Slice(LevelAxis.X, 2);
        Assert.Equal(new Vector3(1, 6, 4), wide[0].Size);
        Assert.Equal(1.5, wide[0].Place.Position.Y, 5);
    }

    [Fact]
    public void TheFingerprintFollowsTheFileAndTheFlowsInIt()
    {
        using var host = Sample("tree");
        host.Write("flows/outer.flow", """
            {"fluint_flow":1}
            {"name":"tree","box":"flows/tree.flow"}
            """);
        var calculator = host.Packet.GetSingleton<IGrowthCalculator>();
        var before = calculator.FingerprintOf("flows/outer.flow");
        Assert.Equal(before, calculator.FingerprintOf("flows/outer.flow"));
        host.Write("flows/tree.flow", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "tree.flow")).Replace("0.62", "0.61"));
        Assert.NotEqual(before, calculator.FingerprintOf("flows/outer.flow"));
    }

    [FlowNode("hangs", "Never comes back.")]
    [In<Space>("in")]
    [Out<Space>("out")]
    public sealed class Hangs : IFlowNode
    {
        public static readonly ManualResetEventSlim Release = new();

        public void Run(IFlow flow)
        {
            Release.Wait();
        }
    }

    [FlowNode("nameless", "Cuts without names.")]
    [Reach(0)]
    [In<Space>("in")]
    [Out<Space>("out")]
    public sealed class Nameless : IFlowNode
    {
        public void Run(IFlow flow)
        {
            foreach (var space in flow.Read<Space>("in"))
            {
                foreach (var part in space.Slice(LevelAxis.Y, 3))
                {
                    flow.Send("out", part);
                }
            }
        }
    }
}
