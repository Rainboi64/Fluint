//
// UnfinishedJsonTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using System.Text.Json.Nodes;
using Fluint.Layer.Commands;

namespace Fluint.Commands.Tests;

/// <summary>Reading a call while it is written: only what is complete, wherever the text is cut.</summary>
public class UnfinishedJsonTests
{
    private const string List = """[{"op":"create_box","name":"crate \"a\" \\ [1] {","min":[0,0,-1.5e1],"max":[1,1,1]}, {"op":"note","text":"ق 🏠 \ud83c\udfe0 \n,]}"},{"op":"c","deep":{"a":[{"b":[]}],"b":null}}]""";

    private static readonly string[] Calls =
    [
        $$"""{"operations":{{List}},"label":"Red roof","details":true}""",
        $$"""{ "label" : "Red roof" , "details" : true , "operations" : {{List}} }""",
        $$"""{"label":"Red roof","operations":{{JsonSerializer.Serialize(List)}},"details":true}""", // A list inside of a text.
        $$"""{"label":"Red roof","operations":{{new JsonArray(List).ToJsonString()[1..^1]}},"details":true}"""
    ];

    public static TheoryData<int> Each => [.. Enumerable.Range(0, Calls.Length)];

    private static string[] Texts(IEnumerable<JsonElement> items)
    {
        return [.. items.Select(item => JsonSerializer.Serialize(item))];
    }

    private static readonly string[] Expected = Texts(JsonDocument.Parse(List).RootElement.EnumerateArray());

    [Theory]
    [MemberData(nameof(Each))]
    public void WhereverItIsCut_OnlyCompleteItemsAreThere_AndAllInTheEnd(int which)
    {
        var call = Calls[which];
        for (var cut = 0; cut <= call.Length; cut++)
        {
            var json = new UnfinishedJson();
            json.Write(call[..cut]);
            Check(json, call[..cut]);
            json.Write(call[cut..]);
            Check(json, call);
            Assert.Equal(Expected, Texts(json.ItemsOf("operations")));
        }
    }

    [Theory]
    [MemberData(nameof(Each))]
    public void InPiecesOfAnyLength_NothingIsLostOrThereTwice(int which)
    {
        var call = Calls[which];
        for (var length = 1; length < 12; length++)
        {
            var json = new UnfinishedJson();
            var most = 0;
            for (var at = 0; at < call.Length; at += length)
            {
                json.Write(call.Substring(at, Math.Min(length, call.Length - at)));
                Check(json, call[..Math.Min(at + length, call.Length)]);
                Assert.InRange(json.ItemsOf("operations").Count, most, 3);
                most = json.ItemsOf("operations").Count;
            }

            Assert.Equal(Expected, Texts(json.ItemsOf("operations")));
            Assert.Equal("Red roof", json.Values["label"].GetString());
            Assert.True(json.Values["details"].GetBoolean());
        }
    }

    private static void Check(UnfinishedJson json, string soFar)
    {
        Assert.False(json.IsBroken);
        Assert.Equal(soFar, json.Text);
        var items = Texts(json.ItemsOf("operations"));
        Assert.Equal(Expected.Take(items.Length), items);
        if (json.Values.TryGetValue("label", out var label))
        {
            Assert.Equal("Red roof", label.GetString());
        }
    }

    [Fact]
    public void AnItemIsThereWithItsLastBracket()
    {
        var json = new UnfinishedJson();
        json.Write("""{"operations":[{"op":"a","min":[0,0,0]""");
        Assert.Empty(json.ItemsOf("operations"));
        json.Write("}");
        Assert.Single(json.ItemsOf("operations"));

        json = new UnfinishedJson();
        json.Write("""{"operations":"[{\"op\":\"a\",\"min\":[0,0,0]""");
        Assert.Empty(json.ItemsOf("operations"));
        json.Write("}");
        Assert.Single(json.ItemsOf("operations"));
    }

    [Theory]
    [InlineData("""{"operations":{"op":"a"},"label":"x"}""")]
    [InlineData("""{"operations":"{\"op\":\"a\"}","label":"x"}""")]
    [InlineData("""{"operations":[{"op":"a"},],"label":"x"}""")]
    [InlineData("""{"operations":"[{\"op\":\"a\"}, // one\n]","label":"x"}""")]
    public void WhatTheEditorTakes_IsReadToo(string call)
    {
        var json = new UnfinishedJson();
        foreach (var character in call)
        {
            json.Write(character.ToString());
        }

        Assert.Equal(["""{"op":"a"}"""], Texts(json.ItemsOf("operations")));
        Assert.Equal("x", json.Values["label"].GetString());
        Assert.Empty(json.ItemsOf("label"));
        Assert.Empty(json.ItemsOf("nothing"));
    }

    [Theory]
    [InlineData("""{"operations":[{"op":"a"}, oh, {"op":"b"}]}""")]
    [InlineData("""{"operations":[{"op":"a"}]]""")]
    [InlineData("""{"operations":[{"op":"a"},{"op":"\q"}""")]
    public void AfterAMistake_NothingNewIsFound_AndNothingIsThrown(string call)
    {
        var json = new UnfinishedJson();
        json.Write(call);
        json.Write(""", {"op":"c"}]}""");
        Assert.Equal("""{"op":"a"}""", Texts(json.ItemsOf("operations"))[0]);
        Assert.DoesNotContain("""{"op":"c"}""", Texts(json.ItemsOf("operations")));
    }

    [Fact]
    public void AnythingElseIsNoReasonToFail()
    {
        foreach (var text in new[] { "", "null", "12", "\"text\"", "[1,[2],{\"a\":3}]", "}", "{\"a\":\"\\u12", "{\"a\":\"\\u12zz\"}", new string('[', 200) })
        {
            var json = new UnfinishedJson();
            json.Write(text);
            json.Write(text);
            Assert.Empty(json.Values);
        }
    }

    [Fact]
    public void ALongCallTakesNoTime()
    {
        var call = $$"""{"operations":[{{string.Join(',', Enumerable.Repeat("""{"op":"create_box","min":[0,0,0],"max":[1,1,1]}""", 5000))}}]}""";
        var json = new UnfinishedJson();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var work = Measured.Bytes(() =>
        {
            for (var at = 0; at < call.Length; at += 20)
            {
                json.Write(call.Substring(at, Math.Min(20, call.Length - at)));
            }
        });

        Assert.Equal(5000, json.ItemsOf("operations").Count);
        Assert.InRange(work, 0, 25_000_000);
        Measured.Under(2000, clock.ElapsedMilliseconds, "a long call");
    }
}
