//
// CheckerTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Every mistake is said with the box, and with what to do.</summary>
public class CheckerTests
{
    private const string Start = """{"name":"go","box":"start","then":"do"}""";

    [Theory]
    [InlineData("""{"name":"do","box":"iff"}""", "error do: There is no box \"iff\". Did you mean \"if\"")]
    [InlineData("""{"name":"do","box":"if","set":{"was":true}}""", "has no input \"was\"")]
    [InlineData("""{"name":"do","box":"if","set":{"is":3}}""", "cannot be 3. It has to be true or false")]
    [InlineData("""{"name":"do","box":"if","from":{"is":"nobody"}}""", "comes from \"nobody\", which is no box here")]
    [InlineData("""{"name":"do","box":"if","then":"do"}""", "It has no white output \"\"")]
    [InlineData("""{"name":"do","box":"if","then":{"yes":"do"}}""", "leads back")]
    [InlineData("{\"name\":\"do\",\"box\":\"if\",\"from\":{\"is\":\"n\"}}\n{\"name\":\"n\",\"box\":\"plus\"}", "needs a truth, and \"n\" gives a number. Compare it first")]
    [InlineData("{\"name\":\"do\",\"box\":\"if\",\"from\":{\"is\":\"n\"}}\n{\"name\":\"n\",\"box\":\"not\",\"from\":{\"a\":\"n\"}}", "in a circle")]
    [InlineData("""{"name":"do","box":"set:x","set":{"to":1}}""", "There is no variable \"x\"")]
    [InlineData("""{"name":"do","box":"call:F"}""", "There is no function \"F\"")]
    [InlineData("""{"name":"do","box":"scripts/no.script:F"}""", "There is no script")]
    [InlineData("""{"name":"do","box":"test-wrong"}""", "cannot be used")]
    [InlineData("{\"name\":\"do\",\"box\":\"if\",\"from\":{\"is\":\"n\"}}\n{\"name\":\"n\",\"box\":\"equal\"}", "It cannot be known what goes through")]
    [InlineData("""{"name":"do","box":"show-cell"}""", "does not say which cell")]
    public void AMistakeIsSaid(string lines, string expected)
    {
        using var host = new ScriptHost();
        Assert.Contains(expected, host.Problems($"{Start}\n{lines}"));
    }

    [Fact]
    public void AllMistakesAreSaidAtOnce_AndWhatNeverRunsIsOnlyAWarning()
    {
        using var host = new ScriptHost();
        var problems = host.Problems("""
            {"variable":"n","type":"numbr"}
            {"name":"go","box":"start","then":"a"}
            {"name":"a","box":"if","set":{"is":1}}
            {"name":"b","box":"repeat","set":{"times":"x"}}
            {"name":"c","box":"repeat"}
            """);
        Assert.Contains("numbr", problems);
        Assert.Contains("error a:", problems);
        Assert.Contains("error b:", problems);
        Assert.Contains("warning c: Nothing leads to it", problems);
    }

    [Fact]
    public void ManyAtOnceCannotSetWhatTheyShare()
    {
        using var host = new ScriptHost();
        const string script = """
            {"fluint_script":1,"grid":{"size":[4,1,4],"cell":1}}
            {"variable":"n","type":"whole"}
            {"name":"all","box":"every-cell","then":"s"}
            {"name":"s","box":"set:n","set":{"to":1}}
            """;
        Assert.Contains("left to chance", host.Problems(script));
        Assert.Equal("", host.Problems(script.Replace("set:n\",\"set\":{\"to\"", "increase:n\",\"set\":{\"by\"")));
    }

    [Fact]
    public void AnInputHasLimits()
    {
        using var host = new ScriptHost();
        Assert.Contains("from 0 to 1", host.Problems("""
            {"name":"go","box":"start","then":"do"}
            {"name":"do","box":"if","from":{"is":"c"}}
            {"name":"c","box":"chance","set":{"of":2}}
            """));
    }
}
