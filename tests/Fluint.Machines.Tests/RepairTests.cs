//
// RepairTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>What is wrong with a machine is said in one sentence, and what is offered for it really repairs it.</summary>
public class RepairTests(ITestOutputHelper output)
{
    private static ILevelChecker Checker(MachineHost host)
    {
        return host.Packet.GetSingleton<ILevelChecker>();
    }

    private static IReadOnlyList<LevelFinding> Notes(MachineHost host)
    {
        var rules = Checker(host).RulesForNotes(host.Level);
        return rules.Count == 0 ? [] : [.. Checker(host).Check(host.Level, rules).Findings.Where(finding => finding.Short != null)];
    }

    // The finding, and the ids of what is offered. The first one is done, and taken back again.
    private string[] Offered(MachineHost host, string code)
    {
        var finding = Assert.Single(Notes(host), finding => finding.Code == code);
        var repairs = Checker(host).RepairsFor(host.Level, finding);
        output.WriteLine($"{finding.Short} {finding.Reason} [{string.Join("] [", repairs.Select(repair => repair.Title))}]");
        Assert.NotNull(finding.Reason);
        foreach (var repair in repairs)
        {
            var before = host.State();
            var steps = host.Session.History.Undo.Count;
            Assert.True(host.Editor.ExecuteJson(host.Session, repair.Operations, repair.Title.ToString()).Ok);
            Assert.DoesNotContain(Notes(host), one => one.Code == code);
            Assert.Equal(steps + 1, host.Session.History.Undo.Count);
            host.Editor.Undo(host.Session);
            Assert.Equal(before, host.State());
        }

        return [.. repairs.Select(repair => repair.Id)];
    }

    private static MachineHost HeldCart(string more = "", bool ground = true)
    {
        var host = new MachineHost();
        if (ground)
        {
            host.Do("""{"op": "create_box", "name": "floor", "min": [-20, -1, -20], "max": [20, 0, 20]}""");
        }

        FreeTests.Cart(host, "cart", 0, 0, 0);
        host.Do($$"""[{"op": "set_loose", "objects": ["cart"], "loose": false}, {"op": "set_motor", "joint": "cart-axle-0", "speed": 60}{{more}}]""");
        return host;
    }

    [Fact]
    public void ACartThatIsHeldIsSetFree_AndThenItDrives()
    {
        using var host = HeldCart();
        Assert.Equal(["set_free"], Offered(host, "stands_still"));
        var finding = Assert.Single(Notes(host));
        Assert.Equal(host.Id("cart"), finding.About[0]);
        Assert.Equal("The wheels turn, but \"cart\" cannot drive.", finding.Short!.ToString());
        host.Do(Checker(host).RepairsFor(host.Level, finding)[0].Operations);
        host.Runner.RunTo(host.Level, 3);
        Assert.True(Math.Abs(host.Shown("cart", default).X) > 1);
    }

    [Fact]
    public void TheWholeGroupIsSetFree_ButNotTheGround()
    {
        using var host = HeldCart(""", {"op": "create_box", "name": "seat", "min": [-0.2, 0.45, -0.2], "max": [0.2, 0.7, 0.2]}, {"op": "group", "objects": ["cart", "seat"], "name": "car"}, {"op": "group", "objects": ["car", "floor"], "name": "scene"}""");
        Offered(host, "stands_still");
        host.Do(Checker(host).RepairsFor(host.Level, Assert.Single(Notes(host)))[0].Operations);
        Assert.True(host.Level.Registry.Has<Loose>(host.Find("car")));
        Assert.False(host.Level.Registry.Has<Loose>(host.Find("scene")));
    }

    [Theory]
    [InlineData("engine")]
    [InlineData("crane")]
    [InlineData("four-pistons")]
    [InlineData("cam-shaft")]
    [InlineData("two-winches")]
    [InlineData("springs-and-flywheel")]
    [InlineData("cart-on-a-hill")]
    [InlineData("cart-with-a-motor")]
    [InlineData("course")]
    [InlineData("bricks-and-dominoes")]
    [InlineData("air/glider")]
    [InlineData("air/parachute")]
    [InlineData("air/plane")]
    [InlineData("air/windmill")]
    public void WhatWorksHasNoNote(string sample)
    {
        using var host = new MachineHost();
        // Without the scripts, which belong to other modules and make no problems.
        var steps = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", $"{sample}.json"))).RootElement.EnumerateArray();
        host.Do(JsonSerializer.Serialize(steps.Where(step => step.GetProperty("op").GetString() != "add_script")));
        Assert.Empty(Notes(host).Select(finding => $"{finding.Code}: {finding.Message}"));
    }

    [Fact]
    public void WheelsInTheAirOrWithoutAMotorAreLeftAlone()
    {
        using var air = HeldCart(ground: false);
        Assert.Empty(Notes(air));
        using var still = HeldCart(""", {"op": "set_motor", "joint": "cart-axle-0", "speed": 0}""");
        Assert.Empty(Notes(still));
    }

    // A gear with teeth of 0.1 m, as one block.
    private static string Gear(string name, int teeth, double x)
    {
        var points = new List<double[]>();
        for (var i = 0; i < teeth; i++)
        {
            foreach (var (part, radius) in new[] { (-0.3, -0.05), (-0.15, 0.05), (0.15, 0.05), (0.3, -0.05) })
            {
                var (angle, size) = ((i + part) * Math.Tau / teeth, teeth * 0.05 + radius);
                points.Add([x + size * Math.Cos(angle), size * Math.Sin(angle), 0]);
            }
        }

        return LevelJson.Serialize(new { op = "create_prism", name, points, by = new[] { 0, 0, 0.2 } });
    }

    // A small gear with a handle on its axle, and a large one. They need 1.5 m.
    private static MachineHost Gears(double apart)
    {
        var host = new MachineHost();
        host.Do(Gear("small", 10, 0));
        host.Do(Gear("large", 20, apart));
        host.Block("handle", 0, 0, 0.5);
        host.Joint("hinge", "turn-small", "small", null, "\"at\": [0, 0, 0], \"axis\": [0, 0, 1]");
        host.Joint("fixed", "on-small", "handle", "small", "");
        host.Joint("hinge", "turn-large", "large", null, FormattableString.Invariant($"\"at\": [{apart}, 0, 0], \"axis\": [0, 0, 1]"));
        host.Joint("gears", "mesh", "small", "large", "\"teeth\": 10, \"on_teeth\": 20");
        return host;
    }

    [Theory]
    [InlineData(1.85, "do not reach each other")]
    [InlineData(1.3, "are inside each other")]
    public void GearsAreMovedTogether_AndWhatIsOnTheAxleComesAlong(double apart, string words)
    {
        using var host = Gears(apart);
        Assert.Equal(["move_together"], Offered(host, "gears_apart"));
        var finding = Assert.Single(Notes(host));
        Assert.Contains(words, finding.Short!.ToString());
        var (small, large, handle) = (host.Shown("small").Position.X, host.Shown("large").Position.X, host.Shown("handle").Position.X);
        host.Do(Checker(host).RepairsFor(host.Level, finding)[0].Operations);
        // The large one has nothing on it, so it is the one that moves, and its hinge goes along.
        Assert.Equal((small, handle), (host.Shown("small").Position.X, host.Shown("handle").Position.X));
        Assert.Equal(1.5 - apart, host.Shown("large").Position.X - large, 0.02);
        Assert.Equal(1.5, host.Level.PoseOf(host.Find("turn-large")).Position.X, 0.02);
    }

    [Fact]
    public void GearsWithOtherTeethThanTheirJointSaysAreCounted()
    {
        using var host = MachineHost.WithEngine();
        host.Do("""{"op": "set_joint", "joint": "pinion-gear", "teeth": 21}""");
        Assert.Equal(["count_teeth"], Offered(host, "gear_teeth"));
        host.Editor.Undo(host.Session);
        Assert.Empty(Notes(host));
    }

    [Fact]
    public void GearsThatFitHaveNoNote()
    {
        using var host = Gears(1.5);
        Assert.Empty(Notes(host));
    }

    [Fact]
    public void WhatHoldsItselfLosesTheJointThatWasMadeLast()
    {
        using var host = new MachineHost();
        foreach (var (name, x, y) in new[] { ("a", 0.0, 0.0), ("b", 1, 0), ("c", 0.5, 0.8) })
        {
            host.Block(name, x, y);
            host.Joint("hinge", $"turn-{name}", name, null, FormattableString.Invariant($"\"at\": [{x}, {y}, 0], \"axis\": [0, 0, 1]"));
        }

        host.Do("""{"op": "set_motor", "joint": "turn-a", "speed": 10}""");
        host.Joint("gears", "ab", "a", "b", "\"teeth\": 20, \"on_teeth\": 20");
        host.Joint("gears", "bc", "b", "c", "\"teeth\": 20, \"on_teeth\": 20");
        host.Joint("gears", "ca", "c", "a", "\"teeth\": 20, \"on_teeth\": 20");
        Assert.Equal(["remove_joint"], Offered(host, "locked"));
        Assert.Equal("Remove \"ca\"", Checker(host).RepairsFor(host.Level, Assert.Single(Notes(host)))[0].Title.ToString());
    }

    [Theory]
    [InlineData(0.5, "cam_apart", "move_together", ", \"least\": 0, \"most\": 0.2")]
    [InlineData(-0.02, "cam_inside", "move_out", "")]
    public void WhatRidesOnACamIsMovedToItsOutline(double by, string code, string repair, string slide)
    {
        using var host = Cam(1, slide);
        Assert.Empty(Notes(host));
        host.Do(FormattableString.Invariant($$"""{"op": "translate", "objects": ["plate"], "by": [0, {{by}}, 0]}"""));
        Assert.Equal([repair], Offered(host, code));
    }

    [Fact]
    public void WhatHangsBelowACamGetsASpring()
    {
        using var host = Cam(-1, "", ", \"strongest\": 500");
        Assert.Equal(["add_spring"], Offered(host, "cam_returns"));
    }

    private static MachineHost Cam(int side, string slide, string motor = "")
    {
        var host = new MachineHost();
        var (low, high) = side > 0 ? (0.1, 0.12) : (-0.12, -0.1);
        host.Do(FormattableString.Invariant($$"""
                 [{"op": "create_cylinder", "name": "cam", "min": [-0.08, -0.1, -0.05], "max": [0.12, 0.1, 0.05], "axis": "z", "sides": 64},
                  {"op": "create_box", "name": "plate", "min": [-0.15, {{low}}, -0.05], "max": [0.15, {{high}}, 0.05]},
                  {"op": "create_joint", "kind": "hinge", "name": "shaft", "part": "cam", "at": [0, 0, 0], "axis": [0, 0, 1], "speed": 30{{motor}}},
                  {"op": "create_joint", "kind": "slider", "name": "slide", "part": "plate", "axis": [0, 1, 0]{{slide}}},
                  {"op": "create_joint", "kind": "cam", "name": "ride", "part": "plate", "on": "cam"}]
                 """));
        return host;
    }

    [Fact]
    public void WhatCannotFallIsLeftStanding_AndOfARepeatNormalObjectsAreMade()
    {
        using var host = new MachineHost();
        host.Block("open", 1, 1);
        host.Do("""[{"op": "set_loose", "objects": ["open"]}, {"op": "delete_faces", "object": "open", "faces": ["up"]}]""");
        Assert.Equal(["let_stand"], Offered(host, "no_volume"));

        using var row = new MachineHost();
        row.Block("a", 0, 1);
        row.Block("b", 0, 3);
        row.Do("""[{"op": "group", "objects": ["a", "b"], "name": "pair"}, {"op": "repeat", "objects": ["pair"], "count": 2, "step": [0, 0, 5], "name": "pairs"}, {"op": "set_loose", "objects": ["b"]}]""");
        Assert.Equal(["make_plain"], Offered(row, "partly_loose_repeat"));
    }

    [Fact]
    public void WhatIsOnlyJoinedToEachOtherIsSetFreeOrHeld()
    {
        using var host = new MachineHost();
        host.Block("a", 0, 1);
        host.Block("b", 1, 1);
        host.Joint("hinge", "one", "a", "b", "\"at\": [0, 1, 0], \"axis\": [0, 0, 1]");
        host.Joint("hinge", "two", "b", "a", "\"at\": [1, 1, 0], \"axis\": [0, 0, 1]");
        Assert.Contains("hold", Offered(host, "nothing_holds"));
    }

    [Fact]
    public void AJointWhosePartIsGoneIsRemoved()
    {
        using var host = Cam(1, "");
        // Somebody else in a shared level has deleted it.
        host.Editor.Edit(host.Session, "break", context =>
        {
            context.Document.Registry.TryGet<Joint>(host.Find("ride"), out var joint);
            context.Set(host.Find("ride"), joint with { On = new Layer.Ecs.StableId(12345, 678) });
        });
        Assert.Equal(["remove_joint"], Offered(host, "missing_part"));
    }

    [Fact]
    public void AnotherModuleHasItsOwnRepairs_AndOnlyWhatWorksIsOffered()
    {
        using var host = new MachineHost(add: collection => collection.AddModule(typeof(FromAnotherModule)));
        host.Do("""{"op": "create_box", "name": "floor", "min": [-20, -1, -20], "max": [20, 0, 20]}""");
        FreeTests.Cart(host, "cart", 0, 0, 0);
        host.Do("""[{"op": "set_loose", "objects": ["cart"], "loose": false}, {"op": "set_motor", "joint": "cart-axle-0", "speed": 60}]""");
        var offered = Checker(host).RepairsFor(host.Level, Assert.Single(Notes(host))).Select(repair => repair.Id).Order().ToList();
        Assert.Equal(["set_free", "stop_it"], offered);
    }

    public sealed class FromAnotherModule : ILevelRepair
    {
        public IReadOnlyCollection<string> Codes => ["stands_still"];

        public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
        {
            yield return new LevelRepair("nonsense", new LocalText("x.a", "Nonsense"), """{"op": "there_is_no_such_thing"}""");
            yield return new LevelRepair("useless", new LocalText("x.b", "Useless"), """{"op": "translate", "objects": ["floor"], "by": [1, 0, 0]}""");
            yield return new LevelRepair("stop_it", new LocalText("x.c", "Stop it"), """{"op": "set_motor", "joint": "cart-axle-0", "speed": 0}""");
            throw new InvalidOperationException("It is broken as well.");
        }
    }

    [Fact]
    public void AnAgentReadsTheRepairsAndDoesOne()
    {
        using var host = HeldCart();
        foreach (var command in new[] { "level-check", "machine-check" })
        {
            var data = JsonSerializer.Serialize(Ask(host, command).Data);
            Assert.Contains("stands_still", data);
            Assert.Contains("set_free", data);
        }

        Assert.Contains("level-repair stands_still can repair it: set_free", Ask(host, "machine-check").Message);
        Assert.Contains("unknown_problem", Ask(host, "level-repair", new { problem = "gears_apart" }, false).Data!.ToString());
        Assert.Contains("unknown_repair", Ask(host, "level-repair", new { problem = "stands_still", repair = "pray" }, false).Data!.ToString());
        Assert.Contains("unknown_problem", Ask(host, "level-repair", new { problem = "stands_still", objects = new[] { "floor" } }, false).Data!.ToString());
        Assert.Contains("Set it free: repaired", Ask(host, "level-repair", new { problem = "stands_still", objects = new[] { "cart" } }).Message);
        Assert.Empty(Notes(host));
        Assert.True(host.Level.Registry.Has<Loose>(host.Find("cart")));
    }

    private static CommandResult Ask(MachineHost host, string command, object? arguments = null, bool ok = true)
    {
        var result = host.Packet.GetSingleton<ICommandGateway>().Invoke(CommandCaller.Agent("tester", "1"), command, JsonSerializer.SerializeToElement(arguments ?? new { }));
        Assert.True((result.Status == CommandStatus.Success) == ok, result.Message);
        return result;
    }
}
