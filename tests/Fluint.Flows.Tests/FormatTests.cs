//
// FormatTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Values;
using Xunit;

namespace Fluint.Flows.Tests;

public sealed class FormatTests : IDisposable
{
    private readonly FlowHost _host = new();

    public void Dispose()
    {
        _host.Dispose();
    }

    [Theory]
    [InlineData("tree.flow")]
    [InlineData("snowflake.flow")]
    [InlineData("life.flow")]
    [InlineData("ants.flow")]
    public void TheSamplesAreWrittenAsTheyAre_AndCanRun(string name)
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "samples", name));
        var flow = _host.Format.Read(name, bytes);
        Assert.Equal(Encoding.UTF8.GetString(bytes), Encoding.UTF8.GetString(_host.Format.Write(flow)));
        Assert.Empty(_host.Runner.Check(flow));
    }

    [Fact]
    public void TheOrderOfLinesAndWiresDoesNotMatter()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "samples", "ants.flow"));
        var turned = string.Join("\r\n", lines.Take(1).Concat(lines.Skip(1).Reverse())).Replace("[\"move\",\"wait\"]", "[\"wait\",\"move\"]");
        Assert.Equal(_host.Format.Write(_host.Read(string.Join('\n', lines))), _host.Format.Write(_host.Read(turned)));
    }

    [Theory]
    [InlineData("hello", "Line 1")]
    [InlineData("""{"fluint_level":1}""", "a flow starts with")]
    [InlineData("""{"fluint_flow":2}""", "version 2")]
    [InlineData("""{"fluint_flow":1,"bat":3}""", "\"bat\" is not known here")]
    [InlineData("""{"fluint_flow":1,"beat":0}""", "beat")]
    [InlineData("""{"fluint_flow":1,"grid":{"size":[3,3]}}""", "3 numbers")]
    [InlineData("""{"fluint_flow":1,"grid":{"size":[3,3,3],"layers":{"a":"byte"}}}""", "should be \"small\"")]
    [InlineData("{\"fluint_flow\":1}\n{\"name\":\"a\"}", "Line 2")]
    [InlineData("{\"fluint_flow\":1}\n{\"name\":\"a.b\",\"box\":\"if\"}", "no name for a box")]
    [InlineData("{\"fluint_flow\":1}\n\n{\"name\":\"a\",\"box\":\"if\"}\n{\"name\":\"a\",\"box\":\"if\"}", "already in line 3")]
    [InlineData("{\"fluint_flow\":1}\n<<<<<<< HEAD", "merge conflict at line 2")]
    public void AMistakeIsReportedWithItsLine(string text, string says)
    {
        Assert.Contains(says, Assert.Throws<LevelEditException>(() => _host.Read(text)).Message);
    }

    [Fact]
    public void EveryBoxExplainsItself()
    {
        var nodes = _host.Runner.GetNodes();
        Assert.True(nodes.Count >= 25);
        Assert.All(nodes, node =>
        {
            Assert.Matches("^[a-z][a-z-]*$", node.Name);
            Assert.EndsWith(".", node.Description);
            Assert.All(node.Inputs.Concat(node.Outputs), port => Assert.EndsWith(".", port.Description));
            Assert.All(node.Settings, setting =>
            {
                Assert.EndsWith(".", setting.Description);
                Assert.True(setting.Kind != ValueKind.Choice || setting.Choices!.Count > 1);
            });
        });
        var around = nodes.Single(node => node.Name == "cells-around");
        Assert.True(around is { AllCores: true, ChangesLevel: false });
        Assert.Equal(["layer", "reach", "what", "which"], around.Settings.Select(setting => setting.Name).Order());
    }
}
