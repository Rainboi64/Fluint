//
// LanguageTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>What boxes mean when they run.</summary>
public class LanguageTests
{
    /// <summary>Works out one box and gives its result.</summary>
    private static string Result(string type, string box, string set, string output = "", string more = "")
    {
        return ScriptHost.Run($$"""
            {"variable":"r","type":"{{type}}"}
            {"name":"go","box":"start","then":"s"}
            {"name":"s","box":"set:r","from":{"to":"x{{(output.Length == 0 ? "" : "." + output)}}"} }
            {"name":"x","box":"{{box}}",{{set}}}
            {{more}}
            """)["r"];
    }

    [Theory]
    [InlineData("plus", 7, 2, 9)]
    [InlineData("minus", 7, 2, 5)]
    [InlineData("times", 7, 2, 14)]
    [InlineData("divided-by", 7, 2, 3.5)]
    [InlineData("divided-by", 7, 0, 0)]
    [InlineData("remainder", -7, 3, 2)]
    [InlineData("remainder", 7, 0, 0)]
    [InlineData("power", 2, 10, 1024)]
    [InlineData("power", -1, 0.5, 0)]
    [InlineData("smaller-of", 7, 2, 2)]
    [InlineData("larger-of", 7, 2, 7)]
    public void TwoNumbers(string box, double a, double b, double expected)
    {
        Assert.Equal(expected, double.Parse(Result("number", box, string.Create(CultureInfo.InvariantCulture, $"\"set\":{{\"a\":{a},\"b\":{b}}}")), CultureInfo.InvariantCulture), 12);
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
        Assert.Equal(expected, double.Parse(Result("number", box, string.Create(CultureInfo.InvariantCulture, $"\"set\":{{\"a\":{a}}}")), CultureInfo.InvariantCulture), 12);
    }

    [Theory]
    [InlineData("equal", 1, 1, true)]
    [InlineData("not-equal", 1, 1, false)]
    [InlineData("more-than", 2, 1, true)]
    [InlineData("less-than", 2, 1, false)]
    [InlineData("at-least", 1, 1, true)]
    [InlineData("at-most", 2, 1, false)]
    public void Comparing(string box, double a, double b, bool expected)
    {
        Assert.Equal(expected ? "true" : "false", Result("truth", box, $"\"set\":{{\"a\":{a},\"b\":{b}}}"));
    }

    [Theory]
    [InlineData("equal", "\"set\":{\"a\":\"x\",\"b\":\"x\"}", "true")]
    [InlineData("equal", "\"set\":{\"a\":[1,2,3],\"b\":[1,2,4]}", "false")]
    [InlineData("equal", "\"set\":{\"a\":\"#ff0000\",\"b\":\"#ff0000\"}", "true")]
    [InlineData("all-of", "\"set\":{\"a\":true,\"c\":true}", "true")]
    [InlineData("all-of", "\"set\":{\"a\":true,\"c\":false}", "false")]
    [InlineData("any-of", "\"set\":{\"b\":false,\"h\":true}", "true")]
    [InlineData("not", "\"set\":{\"a\":true}", "false")]
    [InlineData("chance", "\"set\":{\"of\":1}", "true")]
    [InlineData("chance", "\"set\":{\"of\":0}", "false")]
    public void Truths(string box, string set, string expected)
    {
        Assert.Equal(expected, Result("truth", box, set));
    }

    [Fact]
    public void OtherTypes()
    {
        Assert.Equal("\"#ff0000\"", Result("color", "color", "\"set\":{\"red\":1}"));
        Assert.Equal("[1,2,3]", Result("place", "place", "\"set\":{\"east\":1,\"up\":2,\"south\":3}"));
        Assert.Equal("2", Result("number", "parts-of-place", "\"set\":{\"place\":[1,2,3]}", "up"));
        Assert.Equal("5", Result("number", "distance", "\"set\":{\"a\":[0,0,0],\"b\":[3,0,4]}"));
        Assert.Equal("[1,0,0]", Result("place", "mix", "\"set\":{\"a\":[0,0,0],\"b\":[4,0,0],\"by\":0.25}"));
        Assert.Equal("\"b\"", Result("text", "choose", "\"set\":{\"is\":false,\"yes\":\"a\",\"no\":\"b\"}"));
        Assert.Equal("\"ab\"", Result("text", "join-texts", "\"set\":{\"a\":\"a\",\"b\":\"b\"}"));
        Assert.Equal("3", Result("whole", "count-items", "\"set\":{\"list\":[1,2,3]}"));
        Assert.Equal("2", Result("number", "item", "\"set\":{\"list\":[1,2,3],\"number\":2}"));
        Assert.Equal("[1,2,3]", Result("list of number", "add-item", "\"set\":{\"list\":[1,2],\"item\":3}"));
        Assert.Equal("[[0,0,0,0,-90,0],[1,0,0,0,-90,0],[2,0,0,0,-90,0]]", Result("list of place", "points-along", "\"set\":{\"points\":[[0,0,0],[2,0,0]],\"every\":0.9}"));
    }

    [Fact]
    public void ANumberIsRoundedWhereAWholeOneIsWanted_AndBroughtBackIntoTheLimits()
    {
        Assert.Equal("3", Result("whole", "plus", "\"set\":{\"a\":2.4,\"b\":0.1}"));
        Assert.Equal("true", Result("truth", "chance", "\"from\":{\"of\":\"much\"}", "", """{"name":"much","box":"plus","set":{"a":5}}"""));
        Assert.Equal("2147483647", Result("whole", "power", "\"set\":{\"a\":10,\"b\":20}"));
    }

    [Fact]
    public void TextAndListsFromAModuleAreNeverNull()
    {
        Assert.Equal("\"\"", Result("text", "test-nothing", "\"at\":[0,0]", "text"));
        Assert.Equal("0", Result("whole", "count-items", "\"from\":{\"list\":\"n.list\"}", "", """{"name":"n","box":"test-nothing"}"""));
    }

    [Fact]
    public void LoopsCountTheirRounds_AndWhatTheyGaveStays()
    {
        var found = ScriptHost.Run("""
            {"variable":"last","type":"whole"}
            {"variable":"list","type":"list of number","default":[2,3,4]}
            {"variable":"product","type":"number","default":1}
            {"variable":"rounds","type":"whole"}
            {"variable":"sum","type":"whole"}
            {"name":"go","box":"start","then":"three"}
            {"name":"three","box":"repeat","set":{"times":3},"then":{"each":"two","after":"items"}}
            {"name":"two","box":"repeat","from":{"times":"three.number"},"then":{"each":"add"}}
            {"name":"add","box":"increase:sum","from":{"by":"two.number"}}
            {"name":"items","box":"for-each","from":{"list":"the list"},"then":{"each":"multiply","after":"while"}}
            {"name":"the list","box":"get:list"}
            {"name":"product","box":"get:product"}
            {"name":"times","box":"times","from":{"a":"product","b":"items.item"}}
            {"name":"multiply","box":"set:product","from":{"to":"times"}}
            {"name":"while","box":"repeat-while","from":{"is":"small"},"then":{"each":"count","after":"keep"}}
            {"name":"rounds","box":"get:rounds"}
            {"name":"small","box":"less-than","from":{"a":"rounds"},"set":{"b":7}}
            {"name":"count","box":"increase:rounds"}
            {"name":"keep","box":"set:last","from":{"to":"while.number"}}
            """);
        Assert.Equal(("10", "24", "7", "7"), (found["sum"], found["product"], found["rounds"], found["last"]));
    }

    [Fact]
    public void WhiteWiresCanMeetAgain()
    {
        var found = ScriptHost.Run("""
            {"variable":"a","type":"whole"}
            {"variable":"b","type":"whole"}
            {"name":"go","box":"start","then":"both"}
            {"name":"both","box":"repeat","set":{"times":4},"then":{"each":"odd"}}
            {"name":"half","box":"remainder","from":{"a":"both.number"},"set":{"b":2}}
            {"name":"is odd","box":"equal","from":{"a":"half"},"set":{"b":1}}
            {"name":"odd","box":"if","from":{"is":"is odd"},"then":{"yes":"ten","no":"end"}}
            {"name":"ten","box":"increase:a","set":{"by":10},"then":"end"}
            {"name":"end","box":"increase:b"}
            """);
        Assert.Equal(("20", "4"), (found["a"], found["b"]));
    }

    [Fact]
    public void AFunctionCanCallItself_AndOnlyWhatIsNeededIsWorkedOut()
    {
        var found = ScriptHost.Run("""
            {"variable":"r","type":"number"}
            {"function":"Fib","takes":[{"name":"n","type":"whole"}],"gives":[{"name":"value","type":"number"}]}
            {"name":"go","box":"start","then":"s"}
            {"name":"s","box":"set:r","from":{"to":"fib"}}
            {"name":"fib","box":"call:Fib","set":{"n":15}}
            {"in":"Fib","name":"in","box":"function"}
            {"in":"Fib","name":"small","box":"less-than","from":{"a":"in"},"set":{"b":2}}
            {"in":"Fib","name":"one","box":"minus","from":{"a":"in"},"set":{"b":1}}
            {"in":"Fib","name":"two","box":"minus","from":{"a":"in"},"set":{"b":2}}
            {"in":"Fib","name":"f1","box":"call:Fib","from":{"n":"one"}}
            {"in":"Fib","name":"f2","box":"call:Fib","from":{"n":"two"}}
            {"in":"Fib","name":"twice","box":"plus","from":{"a":"f1","b":"f2"}}
            {"in":"Fib","name":"again","box":"larger-of","from":{"a":"twice","b":"f1"}}
            {"in":"Fib","name":"which","box":"choose","from":{"is":"small","yes":"in","no":"again"}}
            {"in":"Fib","name":"out","box":"return","from":{"value":"which"}}
            """);
        Assert.Equal("610", found["r"]);
    }

    [Fact]
    public void AFunctionThatActs_EndsWhereItReturns_AndGivesSeveralThings()
    {
        var found = ScriptHost.Run("""
            {"variable":"at","type":"whole"}
            {"variable":"found","type":"truth"}
            {"variable":"mine","type":"whole","per":"run","default":5}
            {"variable":"tries","type":"whole"}
            {"function":"Look","takes":[{"name":"for","type":"number"}],"gives":[{"name":"at","type":"whole"},{"name":"found","type":"truth"}]}
            {"name":"go","box":"start","then":"look"}
            {"name":"look","box":"call:Look","set":{"for":3},"then":"at"}
            {"name":"at","box":"set:at","from":{"to":"look.at"},"then":"found"}
            {"name":"found","box":"set:found","from":{"to":"look.found"},"then":"tries"}
            {"name":"mine","box":"get:mine"}
            {"name":"tries","box":"set:tries","from":{"to":"mine"}}
            {"in":"Look","name":"in","box":"function","then":"all"}
            {"in":"Look","name":"all","box":"repeat","set":{"times":10},"then":{"each":"try","after":"none"}}
            {"in":"Look","name":"try","box":"increase:mine","then":"hit"}
            {"in":"Look","name":"same","box":"equal","from":{"a":"all.number","b":"in"}}
            {"in":"Look","name":"hit","box":"if","from":{"is":"same"},"then":{"yes":"yes"}}
            {"in":"Look","name":"yes","box":"return","from":{"at":"all.number"},"set":{"found":true}}
            {"in":"Look","name":"none","box":"return","set":{"at":0,"found":false}}
            """);
        Assert.Equal(("3", "true", "8"), (found["at"], found["found"], found["tries"]));
    }

    [Fact]
    public void AFunctionOfAnotherScript()
    {
        using var host = new ScriptHost();
        host.Write("scripts/maths.script", """
            {"fluint_script":1}
            {"function":"Double","takes":[{"name":"a","type":"number"}],"gives":[{"name":"r","type":"number"}]}
            {"in":"Double","name":"in","box":"function"}
            {"in":"Double","name":"x","box":"times","from":{"a":"in"},"set":{"b":2}}
            {"in":"Double","name":"out","box":"return","from":{"r":"x"}}
            """);
        host.Start("""
            {"variable":"r","type":"number"}
            {"name":"go","box":"start","then":"s"}
            {"name":"s","box":"set:r","from":{"to":"d"}}
            {"name":"d","box":"scripts/maths.script:Double","set":{"a":21}}
            """);
        host.Step();
        Assert.Equal("42", host.Value("r"));
        Assert.Contains(host.Runner.GetBoxes(), box => box is { Name: "scripts/maths.script:Double", OnlyCalculates: true });
    }

    [Fact]
    public void ALongCalculationAndALongScriptWork()
    {
        var lines = new List<string> { """{"variable":"r","type":"number"}""", """{"variable":"n","type":"whole"}""", """{"name":"go","box":"start","then":"i0"}""", """{"name":"p0","box":"plus","set":{"a":1,"b":0}}""" };
        for (var i = 1; i < 300; i++)
        {
            lines.Add($"{{\"name\":\"p{i}\",\"box\":\"plus\",\"from\":{{\"a\":\"p{i - 1}\"}},\"set\":{{\"b\":1}}}}");
            lines.Add($"{{\"name\":\"i{i - 1}\",\"box\":\"increase:n\",\"then\":\"{(i == 299 ? "s" : $"i{i}")}\"}}");
        }

        lines.Add("""{"name":"s","box":"set:r","from":{"to":"p299"}}""");
        var found = ScriptHost.Run(string.Join('\n', lines));
        Assert.Equal(("300", "299"), (found["r"], found["n"]));
    }

    [Fact]
    public void ChanceIsTheSameForTheSameBoxInTheSameRound_AndAnotherOneInTheNext()
    {
        var found = ScriptHost.Run("""
            {"variable":"different","type":"whole"}
            {"variable":"list","type":"list of number"}
            {"variable":"other","type":"list of number"}
            {"name":"go","box":"start","then":"many"}
            {"name":"many","box":"repeat","set":{"times":50},"then":{"each":"a"}}
            {"name":"dice","box":"random"}
            {"name":"own dice","box":"test-dice"}
            {"name":"list","box":"get:list"}
            {"name":"more","box":"add-item","from":{"item":"dice","list":"list"}}
            {"name":"a","box":"set:list","from":{"to":"more"},"then":"b"}
            {"name":"other","box":"get:other"}
            {"name":"more other","box":"add-item","from":{"item":"dice","list":"other"}}
            {"name":"b","box":"set:other","from":{"to":"more other"}}
            """);
        var numbers = found["list"].Trim('[', ']').Split(',').Select(number => double.Parse(number, CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(found["list"], found["other"]);
        Assert.Equal(50, numbers.Distinct().Count());
        Assert.All(numbers, number => Assert.InRange(number, 0, 1));
        Assert.InRange(numbers.Average(), 0.3, 0.7);
    }

    [Fact]
    public void NoiseIsSmooth()
    {
        double At(double x)
        {
            return double.Parse(Result("number", "noise", string.Create(CultureInfo.InvariantCulture, $"\"set\":{{\"at\":[{x},0.3,-7.7],\"size\":2}}")), CultureInfo.InvariantCulture);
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
