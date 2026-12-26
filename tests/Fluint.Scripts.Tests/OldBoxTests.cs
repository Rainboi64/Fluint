//
// OldBoxTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using System.Text;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Scripts from before there was one way to get and set a property. They are read as what they mean now, and saved that way.</summary>
public sealed class OldBoxTests : IDisposable
{
    private const string Start = """
        {"fluint_script":1}
        {"variable":"Out","type":"number"}
        {"variable":"Said","type":"text"}
        {"variable":"Is","type":"truth"}
        """;

    private readonly ScriptHost _host = new();

    public void Dispose()
    {
        _host.Dispose();
    }

    // What is saved after reading, without the first lines. Reading that again changes nothing more.
    private string Turned(string boxes)
    {
        var text = $"{Start}\n{boxes}";
        var saved = _host.Format.Write(_host.Read(text));
        Assert.Equal(Encoding.UTF8.GetString(saved), Encoding.UTF8.GetString(_host.Format.Write(_host.Format.Read("scripts/again.script", saved))));
        Assert.Equal("", _host.Problems(text));
        return string.Join('\n', Encoding.UTF8.GetString(saved).Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(line => line.StartsWith("""{"name":""", StringComparison.Ordinal)));
    }

    private ScriptBox Box(string text, string kind)
    {
        return Assert.Single(_host.Read($"{Start}\n{text}").Boxes, box => box.Kind == kind);
    }

    [Theory]
    [InlineData("set-material", "\"material\":\"brick\"", "material", "\"brick\"")]
    [InlineData("set-class", "\"class\":\"trigger\"", "class", "\"trigger\"")]
    [InlineData("set-loose", "\"loose\":true", "loose", "true")]
    [InlineData("set-loose", "\"loose\":false", "loose", "false")]
    [InlineData("set-loose", "\"loose\":true,\"apart\":true", "loose.apart", "true")]
    [InlineData("set-property", "\"property\":\"wood\",\"value\":3", "own.wood", "3")]
    public void WhatSetSomethingOnABlock_SetsAProperty(string old, string set, string property, string value)
    {
        var text = $$$"""
            {"name":"start","box":"start","then":"it"}
            {"name":"me","box":"own-block"}
            {"name":"it","box":"{{{old}}}","from":{"block":"me"},"set":{{{{set}}}}}
            """;
        Turned(text);
        var box = Box(text, $"set-property:{property}");
        Assert.Equal("it", box.Name);
        Assert.Equal("me", Assert.Single(box.From, wire => wire.Input == "item").Box);
        Assert.Equal(value, box.Set["to"] ?? box.Set["value"]);
    }

    [Theory]
    [InlineData("set-motor-speed", "speed", "motor.speed")]
    [InlineData("set-motor-place", "place", "motor_place.place")]
    [InlineData("set-joint-friction", "friction", "joint_resistance.friction")]
    public void WhatHadTheNameOfAJoint_PointsAtIt(string old, string pin, string property)
    {
        var text = $$$"""
            {"name":"start","box":"start","then":"one"}
            {"name":"one","box":"{{{old}}}","set":{"joint":"left wheel","{{{pin}}}":5},"then":"two"}
            {"name":"two","box":"{{{old}}}","set":{"joint":"left wheel","{{{pin}}}":7}}
            """;
        Turned(text);
        var script = _host.Read($"{Start}\n{text}");
        // Both have the same box to point at it.
        var item = Assert.Single(script.Boxes, box => box.Kind == ScriptKinds.Item);
        Assert.Equal("\"left wheel\"", item.Set["name"]);
        Assert.Equal(["5", "7"], script.Boxes.Where(box => box.Kind == $"set-property:{property}").Select(box => box.Set["to"]!));
        Assert.All(script.Boxes.Where(box => box.Kind.StartsWith("set-property:", StringComparison.Ordinal)), box => Assert.Equal(item.Name, Assert.Single(box.From).Box));
    }

    [Fact]
    public void AJointWithANameFromAWire_IsLookedFor()
    {
        const string text = """
            {"name":"start","box":"start","then":"set"}
            {"name":"name","box":"get:Said"}
            {"name":"set","box":"set-motor-speed","from":{"joint":"name"},"set":{"speed":5}}
            """;
        Turned(text);
        var finder = Box(text, "find-block");
        Assert.Equal("name", Assert.Single(finder.From).Box);
        Assert.Equal(finder.Name, Assert.Single(Box(text, "set-property:motor.speed").From).Box);
    }

    [Fact]
    public void EveryOutputThatIsUsed_BecomesABoxOfItsOwn()
    {
        const string text = """
            {"name":"start","box":"start","then":"out"}
            {"name":"turn","box":"joint","set":{"name":"hinge"}}
            {"name":"out","box":"set:Out","from":{"value":"turn.value"},"then":"is"}
            {"name":"is","box":"set:Is","from":{"value":"turn.exists"},"then":"again"}
            {"name":"again","box":"set:Out","from":{"value":"turn.speed"}}
            """;
        Turned(text);
        var script = _host.Read($"{Start}\n{text}");
        Assert.Equal(["get-property:exists", "get-property:joint.at", "get-property:joint.speed"], script.Boxes.Select(box => box.Kind).Where(kind => kind.StartsWith("get-property:", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        foreach (var (user, kind) in new[] { ("out", "joint.at"), ("is", "exists"), ("again", "joint.speed") })
        {
            var source = Assert.Single(script.Boxes.First(box => box.Name == user).From);
            Assert.Equal($"get-property:{kind}", script.Boxes.First(box => box.Name == source.Box).Kind);
        }
    }

    [Fact]
    public void TurnsInASecond_StayTurnsInASecond()
    {
        const string text = """
            {"name":"start","box":"start","then":"out"}
            {"name":"me","box":"own-block"}
            {"name":"fast","box":"speed-of","from":{"block":"me"}}
            {"name":"out","box":"set:Out","from":{"value":"fast.turning"}}
            """;
        Turned(text);
        var less = Box(text, "divided-by");
        Assert.Equal("60", less.Set["b"]);
        Assert.Equal(less.Name, Assert.Single(Box(text, "set:Out").From).Box);
        Assert.Equal("fast", Assert.Single(less.From).Box);
    }

    [Fact]
    public void WhetherItIsLooseFromAWire_KeepsItsMeaningWithApart()
    {
        const string text = """
            {"name":"start","box":"start","then":"free"}
            {"name":"me","box":"own-block"}
            {"name":"is","box":"get:Is"}
            {"name":"free","box":"set-loose","from":{"block":"me","loose":"is"},"set":{"apart":true}}
            """;
        Turned(text);
        var fork = Box(text, "if");
        Assert.Equal("free", fork.Name);
        var script = _host.Read($"{Start}\n{text}");
        Assert.Equal("set-property:loose.apart", script.Boxes.First(box => box.Name == fork.Then.First(step => step.Output == "yes").Box).Kind);
        Assert.Equal("set-property:loose", script.Boxes.First(box => box.Name == fork.Then.First(step => step.Output == "no").Box).Kind);
    }

    [Fact]
    public void ANameOfAPropertyFromAWire_IsAProblemInWords()
    {
        const string text = $$$"""
            {{{Start}}}
            {"name":"start","box":"start","then":"out"}
            {"name":"me","box":"own-block"}
            {"name":"name","box":"get:Said"}
            {"name":"what","box":"property-of","from":{"block":"me","property":"name"}}
            {"name":"out","box":"set:Out","from":{"value":"what"}}
            """;
        Assert.Contains("what", _host.Problems(text));
    }

    [Fact]
    public void WhatHasNoOldBox_IsTheSameScript()
    {
        const string text = $$$"""
            {{{Start}}}
            {"name":"start","box":"start","then":"out"}
            {"name":"out","box":"set:Out","set":{"value":3}}
            """;
        Assert.Equal(text, Encoding.UTF8.GetString(_host.Format.Write(_host.Read(text))).TrimEnd('\n'));
    }

    // TEMP
    [Fact]
    public void Convert()
    {
        if (Environment.GetEnvironmentVariable("SP_CONVERT") is not { } files)
        {
            return;
        }

        foreach (var file in files.Split(':'))
        {
            var bytes = System.IO.File.ReadAllBytes(file);
            System.IO.File.WriteAllBytes(file + ".new", _host.Format.Write(_host.Format.Read("scripts/a.script", bytes)));
        }
    }
}
