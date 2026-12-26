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
    private const string Start = """
        {"name":"go","box":"point","then":"do"}
        {"name":"surface","box":"surface"}
        """;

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
    [InlineData("""{"name":"do","box":"materials/no.script:F"}""", "There is no script")]
    [InlineData("{\"name\":\"do\",\"box\":\"if\",\"from\":{\"is\":\"n\"}}\n{\"name\":\"n\",\"box\":\"equal\"}", "It cannot be known what goes through")]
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
            {"name":"go","box":"point","then":"a"}
            {"name":"a","box":"if","set":{"is":1},"then":{"yes":"surface"}}
            {"name":"b","box":"repeat","set":{"times":"x"}}
            {"name":"c","box":"repeat"}
            {"name":"surface","box":"surface"}
            """);
        Assert.Contains("numbr", problems);
        Assert.Contains("error a:", problems);
        Assert.Contains("error b:", problems);
        Assert.Contains("warning c: Nothing leads to it", problems);
    }

    [Fact]
    public void AnInputHasLimits()
    {
        using var host = new ScriptHost();
        Assert.Contains("from 0 to 1", host.Problems("""{"name":"surface","box":"surface","set":{"roughness":2}}"""));
    }

    [Fact]
    public void AScriptOnlyWithFunctionsIsForOthers_AndAnEmptyOneIsNoMaterialYet()
    {
        using var host = new ScriptHost();
        Assert.Equal("", host.Problems("""
            {"function":"F","takes":[{"name":"n","type":"number"}],"gives":[{"name":"r","type":"number"}]}
            {"in":"F","name":"in","box":"function"}
            {"in":"F","name":"out","box":"return","from":{"r":"in"}}
            """));
        Assert.Contains("warning : It has no surface", host.Problems("""{"name":"a","box":"plus"}"""));
    }
}
