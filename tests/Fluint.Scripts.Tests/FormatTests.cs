//
// FormatTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Scripts.Tests;

public class FormatTests
{
    public static TheoryData<string> Samples => new(ScriptHost.SampleNames);

    [Theory]
    [MemberData(nameof(Samples))]
    public void ASampleIsWrittenAsItWasRead_AndHasNoMistake(string name)
    {
        using var host = new ScriptHost();
        var text = ScriptHost.Sample(name);
        Assert.Equal(text, Encoding.UTF8.GetString(host.Format.Write(host.Read(text))));
        Assert.Equal("", host.Problems(text));
    }

    [Theory]
    [InlineData("""{"name":"a"}""", "Line 2")]
    [InlineData("""{"name":"a","box":"point"}#""", "Line 2")]
    [InlineData("""{"variable":"a"}""", "type")]
    [InlineData("""{"variable":"a","type":"number","per":"day"}""", "day")]
    [InlineData("{\"name\":\"a\",\"box\":\"point\"}\n{\"name\":\"a\",\"box\":\"point\"}", "already")]
    [InlineData("""{"name":"a","box":"point","color":"red"}""", "color")]
    public void ADamagedFileSaysWhere(string lines, string expected)
    {
        using var host = new ScriptHost();
        Assert.Contains(expected, Assert.Throws<LevelEditException>(() => host.Read(lines)).Message);
    }
}
