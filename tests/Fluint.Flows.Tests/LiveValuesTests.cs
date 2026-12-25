//
// LiveValuesTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Xunit;

namespace Fluint.Flows.Tests;

/// <summary>What there is to see of a flow while it runs: numbers on the wires and a small picture of the grid. It must never change what the flow does.</summary>
public class LiveValuesTests
{
    [Fact]
    public void AWireSaysWhatWentThroughIt()
    {
        using var host = new FlowHost();
        host.Start("""
                   {"fluint_flow":1,"beat":1,"grid":{"size":[4,1,2],"layers":{"heat":"number"}}}
                   {"name":"clock","box":"clock","to":{"out":["all.when"]}}
                   {"name":"all","box":"cells","to":{"out":["seven"]}}
                   {"name":"seven","box":"calculate","set":{"by":7},"to":{"out":["write"]}}
                   {"name":"write","box":"write-cells","set":{"layer":"heat"}}
                   """);
        var status = host.Step(1);
        var wire = Assert.Single(status.Wires, wire => wire.From == "seven.out");
        Assert.Equal((8L, 8L), (wire.Last, wire.Total));
        Assert.Equal(7, wire.Value);
        Assert.Equal(16, host.Step(1).Wires.Single(other => other.From == "seven.out").Total);
    }

    [Fact]
    public void ASmallGridIsShownCellForCell()
    {
        using var host = new FlowHost();
        host.Start(LifeTests.Flow(8, 6, ".#./..#/###", 1, 1));
        host.Step(1);
        var picture = host.Runner.Look(host.Level, "alive");
        Assert.NotNull(picture);
        Assert.Equal((8, 6), (picture.Width, picture.Height));
        Assert.Equal(host.Runner.ReadGrid(host.Level, "alive"), picture.Values);
        Assert.Same(picture, host.Runner.Look(host.Level, "alive"));
        host.Step(1);
        Assert.NotSame(picture, host.Runner.Look(host.Level, "alive"));
        Assert.Null(host.Runner.Look(host.Level, "nothing"));
    }

    [Fact]
    public void LookingAtARunThatPlaysChangesNothing()
    {
        // The same flow twice, once with somebody who looks all the time.
        string Run(bool look)
        {
            using var host = new FlowHost();
            host.Start(LifeTests.Flow(300, 300, "", 0, 0, "wrap", start: "chance"));
            host.Runner.Step(host.Level, 120);
            var seen = new HashSet<long>();
            while (look && host.Runner.GetStatus(host.Level) is { State: RunState.Playing })
            {
                if (host.Runner.Look(host.Level, "alive", 40) is { } picture)
                {
                    Assert.Equal((40, 40), (picture.Width, picture.Height));
                    seen.Add(picture.Ticks);
                }

                Thread.Sleep(5);
            }

            Assert.True(!look || seen.Count > 0, "There was no picture while it played.");
            return host.Wait().Fingerprint!;
        }

        Assert.Equal(Run(false), Run(true));
    }

    [Fact]
    public void AGrownObjectSaysWhatWentThroughItsWires()
    {
        using var host = new FlowHost();
        host.Write("flows/tree.flow", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "tree.flow")));
        host.Do("""{"op":"grow","flow":"tree","position":[0,0,0],"seed":3,"settings":{"levels":2},"name":"oak"}""");
        host.Packet.GetSingleton<IPrefabs>().Update(host.Level, TimeSpan.MaxValue);
        var growth = host.Level.Growths.Of(host.Level.IdOf(Assert.Single(host.Level.FindByName("oak"))));
        Assert.Equal(3 + 9, growth.Wires.Single(wire => wire is { From: "branches.out", To: "bark.in" }).Total);
    }

    [Fact]
    public void ABoxThatHoldsOneThatGrowsGrowsToo()
    {
        using var host = new FlowHost();
        host.Write("flows/twig.flow", """
                                      {"fluint_flow":1}
                                      {"name":"in","box":"input"}
                                      {"name":"piece","box":"piece"}
                                      """);
        host.Write("flows/tree.flow", """
                                      {"fluint_flow":1}
                                      {"name":"twig","box":"flows/twig.flow"}
                                      """);
        host.Write("flows/clock.flow", """
                                       {"fluint_flow":1}
                                       {"name":"clock","box":"clock"}
                                       """);
        var grows = host.Runner.GetNodes().Where(node => node.Grows).Select(node => node.Name).ToList();
        Assert.Contains("piece", grows);
        Assert.Contains("flows/twig.flow", grows);
        Assert.Contains("flows/tree.flow", grows);
        Assert.DoesNotContain("flows/clock.flow", grows);
        Assert.DoesNotContain("clock", grows);
    }
}
