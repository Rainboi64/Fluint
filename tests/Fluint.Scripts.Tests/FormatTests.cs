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
    [Theory]
    [InlineData("fire")]
    [InlineData("life")]
    [InlineData("tree")]
    public void ASampleIsWrittenAsItWasRead_AndHasNoMistake(string name)
    {
        using var host = new ScriptHost();
        var text = ScriptHost.Sample(name);
        Assert.Equal(text, Encoding.UTF8.GetString(host.Format.Write(host.Read(text))));
        Assert.Equal("", host.Problems(text));
    }

    [Theory]
    [InlineData("""{"name":"a"}""", "Line 2")]
    [InlineData("""{"name":"a","box":"start"}#""", "Line 2")]
    [InlineData("""{"variable":"a"}""", "type")]
    [InlineData("""{"variable":"a","type":"number","per":"day"}""", "day")]
    [InlineData("{\"name\":\"a\",\"box\":\"start\"}\n{\"name\":\"a\",\"box\":\"start\"}", "already")]
    [InlineData("""{"name":"a","box":"start","color":"red"}""", "color")]
    public void ADamagedFileSaysWhere(string lines, string expected)
    {
        using var host = new ScriptHost();
        Assert.Contains(expected, Assert.Throws<LevelEditException>(() => host.Read(lines)).Message);
    }
}
