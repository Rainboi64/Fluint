//
// LanguageTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>What the boxes of a script mean.</summary>
public sealed class LanguageTests : IDisposable
{
    // What a surface can glow is never below 0, so a number is moved up on the way out.
    private const double Up = 50;

    private readonly ScriptHost _host = new();

    public void Dispose()
    {
        _host.Dispose();
    }

    /// <summary>What the box "x" gives, which is a number.</summary>
    private double Number(string lines, string output = "")
    {
        return _host.Look($$$"""
            {{{lines}}}
            {"name":"moved","box":"plus","from":{"a":"x{{{(output.Length == 0 ? "" : $".{output}")}}}"},"set":{"b":{{{Up}}}}}
            {"name":"surface","box":"surface","from":{"glow":"moved"}}
            """).Glow - Up;
    }

    private double Number(string box, string set, string output)
    {
        return Number($$$"""{"name":"x","box":"{{{box}}}",{{{set}}}}""", output);
    }

    private bool Truth(string box, string set)
    {
        return Number($$$"""
            {"name":"is","box":"{{{box}}}",{{{set}}}}
            {"name":"x","box":"choose","from":{"is":"is"},"set":{"yes":1,"no":0}}
            """) > 0.5;
    }

    [Theory]
    [InlineData("plus", 7, 2, 9)]
    [InlineData("minus", 7, 2, 5)]
    [InlineData("times", 7, 2, 14)]
    [InlineData("divided-by", 7, 2, 3.5)]
    [InlineData("divided-by", 7, 0, 0)]
    [InlineData("remainder", -7, 3, 2)]
    [InlineData("remainder", 7, 0, 0)]
    [InlineData("power", 2, 5, 32)]
    [InlineData("power", -1, 0.5, 0)]
    [InlineData("smaller-of", 7, 2, 2)]
    [InlineData("larger-of", 7, 2, 7)]
    public void TwoNumbers(string box, double a, double b, double expected)
    {
        Assert.Equal(expected, Number(box, string.Create(CultureInfo.InvariantCulture, $"\"set\":{{\"a\":{a},\"b\":{b}}}"), ""), 10);
    }

    [Theory]
    [InlineData("absolute", -2.5, 2.5)]
    [InlineData("round", 2.5, 3)]
    [InlineData("round", -2.5, -3)]
    [InlineData("round-down", -2.5, -3)]
    [InlineData("round-up", 2.1, 3)]
    [InlineData("square-root", 9, 3)]
    [InlineData("square-root", -9, 0)]
    [InlineData("sine", 90, 1)]
    [InlineData("cosine", 180, -1)]
    public void OneNumber(string box, double a, double expected)
    {
        Assert.Equal(expected, Number(box, string.Create(CultureInfo.InvariantCulture, $"\"set\":{{\"a\":{a}}}"), ""), 10);
    }

    [Theory]
    [InlineData(-3, 1)]
    [InlineData(2, 2)]
    [InlineData(9, 4)]
    public void ALimit(double value, double expected)
    {
        Assert.Equal(expected, Number("limit", string.Create(CultureInfo.InvariantCulture, $"\"set\":{{\"value\":{value},\"least\":1,\"most\":4}}"), ""), 10);
    }

    [Theory]
    [InlineData("equal", "1", "1", true)]
    [InlineData("equal", "[1,2,3]", "[1,2,4]", false)]
    [InlineData("equal", "\"#ff0000\"", "\"#ff0000\"", true)]
    [InlineData("not-equal", "1", "1", false)]
    [InlineData("more-than", "2", "1", true)]
    [InlineData("less-than", "2", "1", false)]
    [InlineData("at-least", "1", "1", true)]
    [InlineData("at-most", "2", "1", false)]
    public void Comparing(string box, string a, string b, bool expected)
    {
        Assert.Equal(expected, Truth(box, $"\"set\":{{\"a\":{a},\"b\":{b}}}"));
    }

    [Theory]
    [InlineData("all-of", "\"set\":{\"a\":true,\"c\":true}", true)]
    [InlineData("all-of", "\"set\":{\"a\":true,\"c\":false}", false)]
    [InlineData("any-of", "\"set\":{\"b\":false,\"h\":true}", true)]
    [InlineData("not", "\"set\":{\"a\":true}", false)]
    public void Truths(string box, string set, bool expected)
    {
        Assert.Equal(expected, Truth(box, set));
    }

    [Fact]
    public void ColoursAndPlaces()
    {
        Assert.Equal(1, Number("parts-of-color", "\"set\":{\"color\":\"#ff0000\"}", "red"), 6);
        Assert.Equal(2, Number("parts-of-place", "\"set\":{\"place\":[1,2,3]}", "up"), 6);
        Assert.Equal(5, Number("distance", "\"set\":{\"a\":[0,0,0],\"b\":[3,0,4]}", ""), 6);
        Assert.Equal(1, Number("""
            {"name":"to","box":"place","set":{"east":4,"up":2}}
            {"name":"between","box":"mix","from":{"b":"to"},"set":{"a":[0,0,0],"by":0.25}}
            {"name":"x","box":"parts-of-place","from":{"place":"between"}}
            """, "east"), 6);
        Assert.Equal(0.5, Number("""
            {"name":"own","box":"color","set":{"red":1,"green":0,"blue":0}}
            {"name":"between","box":"mix","from":{"a":"own"},"set":{"b":"#000000","by":0.5}}
            {"name":"x","box":"parts-of-color","from":{"color":"between"}}
            """, "red"), 6);
    }

    [Fact]
    public void ANumberIsRoundedWhereAWholeOneIsWanted_AndBroughtBackIntoTheLimits()
    {
        const string rounds = """
            {"variable":"n","type":"number","per":"run"}
            {"name":"p","box":"point","then":"loop"}
            {"name":"much","box":"plus","set":{"a":2.4,"b":0.1}}
            {"name":"loop","box":"repeat","from":{"times":"much"},"then":{"each":"more","after":"surface"}}
            {"name":"more","box":"increase:n"}
            {"name":"n","box":"get:n"}
            """;
        Assert.Equal(3, _host.Look(rounds + "\n" + """{"name":"surface","box":"surface","from":{"glow":"n"}}""").Glow);
        Assert.Equal(1, _host.Look(rounds + "\n" + """{"name":"surface","box":"surface","from":{"metalness":"n"}}""").Metalness);
    }

    [Fact]
    public void LoopsCountTheirRounds_AndWhiteWiresCanMeetAgain()
    {
        // Three rounds with 1, 2 and 3 rounds in them, and every second of the outer ones adds ten more.
        var look = _host.Look("""
            {"variable":"sum","type":"whole","per":"run"}
            {"variable":"ends","type":"whole","per":"run"}
            {"name":"p","box":"point","then":"three"}
            {"name":"three","box":"repeat","set":{"times":3},"then":{"each":"two","after":"surface"}}
            {"name":"two","box":"repeat","from":{"times":"three.number"},"then":{"each":"add","after":"odd"}}
            {"name":"add","box":"increase:sum","from":{"by":"two.number"}}
            {"name":"half","box":"remainder","from":{"a":"three.number"},"set":{"b":2}}
            {"name":"is odd","box":"equal","from":{"a":"half"},"set":{"b":1}}
            {"name":"odd","box":"if","from":{"is":"is odd"},"then":{"yes":"ten","no":"end"}}
            {"name":"ten","box":"increase:sum","set":{"by":10},"then":"end"}
            {"name":"end","box":"increase:ends"}
            {"name":"sum","box":"get:sum"}
            {"name":"ends","box":"get:ends"}
            {"name":"third","box":"divided-by","from":{"a":"ends"},"set":{"b":6}}
            {"name":"surface","box":"surface","from":{"glow":"sum","roughness":"third"}}
            """);
        Assert.Equal((30, 0.5), (look.Glow, look.Roughness));
    }

    [Fact]
    public void AFunctionThatActs_EndsWhereItReturns_AndGivesSeveralThings()
    {
        var look = _host.Look("""
            {"function":"Look","takes":[{"name":"for","type":"number"}],"gives":[{"name":"at","type":"whole"},{"name":"found","type":"truth"}]}
            {"variable":"tries","type":"whole","per":"run","default":5}
            {"name":"p","box":"point","then":"look"}
            {"name":"look","box":"call:Look","set":{"for":3},"then":"surface"}
            {"name":"tries","box":"get:tries"}
            {"name":"tenth","box":"divided-by","from":{"a":"tries"},"set":{"b":10}}
            {"name":"is","box":"choose","from":{"is":"look.found"},"set":{"yes":0.25,"no":0.75}}
            {"name":"surface","box":"surface","from":{"glow":"look.at","roughness":"tenth","metalness":"is"}}
            {"in":"Look","name":"in","box":"function","then":"all"}
            {"in":"Look","name":"all","box":"repeat","set":{"times":10},"then":{"each":"try","after":"none"}}
            {"in":"Look","name":"try","box":"increase:tries","then":"hit"}
            {"in":"Look","name":"same","box":"equal","from":{"a":"all.number","b":"in"}}
            {"in":"Look","name":"hit","box":"if","from":{"is":"same"},"then":{"yes":"yes"}}
            {"in":"Look","name":"yes","box":"return","from":{"at":"all.number"},"set":{"found":true}}
            {"in":"Look","name":"none","box":"return","set":{"at":0,"found":false}}
            """);
        Assert.Equal((3, 0.25), (look.Glow, look.Metalness));
        Assert.Equal(0.8, look.Roughness, 10);
    }

    [Fact]
    public void AFunctionOfAnotherScript()
    {
        _host.Write("materials/maths.script", """
            {"function":"Double","takes":[{"name":"a","type":"number"}],"gives":[{"name":"r","type":"number"}]}
            {"in":"Double","name":"in","box":"function"}
            {"in":"Double","name":"x","box":"times","from":{"a":"in"},"set":{"b":2}}
            {"in":"Double","name":"out","box":"return","from":{"r":"x"}}
            """);
        Assert.Equal(42, Number("""{"name":"x","box":"materials/maths.script:Double","set":{"a":21}}"""), 10);
        Assert.Contains(_host.Scripts.GetBoxes(), box => box is { Name: "materials/maths.script:Double", OnlyCalculates: true });
    }

    [Fact]
    public void ALongCalculationAndALongScriptWork()
    {
        var lines = new List<string>
        {
            """{"variable":"n","type":"whole","per":"run"}""", """{"name":"p","box":"point","then":"i0"}""", """{"name":"p0","box":"plus","set":{"a":0.1,"b":0}}""",
            """{"name":"n","box":"get:n"}""", """{"name":"part","box":"divided-by","from":{"a":"n"},"set":{"b":1000}}""", """{"name":"surface","box":"surface","from":{"glow":"p299","roughness":"part"}}"""
        };
        for (var i = 1; i < 300; i++)
        {
            lines.Add($"{{\"name\":\"p{i}\",\"box\":\"plus\",\"from\":{{\"a\":\"p{i - 1}\"}},\"set\":{{\"b\":0.1}}}}");
            lines.Add($"{{\"name\":\"i{i - 1}\",\"box\":\"increase:n\",\"then\":\"{(i == 299 ? "surface" : $"i{i}")}\"}}");
        }

        var look = _host.Look(string.Join('\n', lines));
        Assert.Equal(30, look.Glow, 6);
        Assert.Equal(0.299, look.Roughness, 6);
    }

    [Fact]
    public void NoiseIsSmooth()
    {
        double At(double x)
        {
            return Number("noise", string.Create(CultureInfo.InvariantCulture, $"\"set\":{{\"at\":[{x},0.3,-7.7],\"size\":2}}"), "");
        }

        var values = new[] { -0.02, 0, 0.02, 5, 5.02 }.Select(At).ToList();
        Assert.All(values, value => Assert.InRange(value, 0, 1));
        Assert.InRange(Math.Abs(values[0] - values[1]), 0, 0.03);
        Assert.InRange(Math.Abs(values[3] - values[4]), 0, 0.03);
        Assert.NotEqual(values[1], values[3], 3);
    }

    [Fact]
    public void EveryOperationIsKnownToTheCompilerAndDescribed()
    {
        Assert.Equal(Enum.GetValues<ScriptOperation>(), ScriptOperations.All.Select(operation => operation.Operation));
        Assert.All(ScriptOperations.All, operation => Assert.False(string.IsNullOrWhiteSpace(operation.About)));
    }
}
