//
// DescribedValuesTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Values;
using Xunit;

namespace Fluint.Layer.Tests;

public class DescribedValuesTests
{
    private static JsonElement Json(string text)
    {
        return JsonDocument.Parse(text).RootElement;
    }

    // The panel "Details" shows them like this, and one that cannot be described takes the whole panel with it.
    [Fact]
    public void EveryComponentWithDescribedValuesCanBeShown()
    {
        var types = typeof(ComponentAttribute).Assembly.GetTypes().Where(type => type.IsDefined(typeof(ComponentAttribute), false) && !type.ContainsGenericParameters).ToList();
        Assert.Contains(typeof(GearPair), types);
        Assert.All(types, type => Assert.NotNull(DescribedValues.Of(type).Values));
    }

    [Fact]
    public void ARecordStructTellsItsValuesWithTypeLimitsAndDefaults()
    {
        var values = DescribedValues.Of(typeof(Burnable)).Values;

        Assert.Equal(["burns", "seconds"], values.Select(value => value.Name));
        var burns = values[0];
        Assert.Equal(("Burns", "How well it burns.", ValueKind.Number, "0"), (burns.Title, burns.Description, burns.Kind, burns.Default));
        Assert.Equal((0, 1, 0.01, null), (burns.Min, burns.Max, burns.Step, burns.Unit));
        var seconds = values[1];
        Assert.Equal((ValueKind.WholeNumber, "3", 1, (double?)null, "s"), (seconds.Kind, seconds.Default, seconds.Min, seconds.Max, seconds.Unit));
        Assert.False(seconds.IsOptional);
    }

    [Fact]
    public void EveryTypeCanBeDescribedReadAndSet()
    {
        var described = DescribedValues.Of(typeof(Everything));
        Assert.Equal(["max_heat", "count", "is_on", "note", "mode", "tint", "image", "speed"], described.Values.Select(value => value.Name));
        Assert.Equal([ValueKind.Number, ValueKind.WholeNumber, ValueKind.Truth, ValueKind.Text, ValueKind.Choice, ValueKind.Color, ValueKind.File, ValueKind.Number],
            described.Values.Select(value => value.Kind));
        Assert.Equal(["0.5", "7", "true", "\"none\"", "\"very_slow\"", null, null, null], described.Values.Select(value => value.Default));
        Assert.Equal("The heat", described.Find("max_heat")!.Title);
        Assert.Equal("Is on", described.Find("is_on")!.Title);
        Assert.Equal(["quick", "very_slow"], described.Find("mode")!.Choices);
        Assert.Equal([".png", ".jpg"], described.Find("image")!.Endings);
        Assert.Equal([false, false, false, false, false, true, true, true], described.Values.Select(value => value.IsOptional));

        var target = described.CreateDefault();
        foreach (var (name, json) in new[]
                 {
                     ("max_heat", "0.25"), ("count", "9"), ("is_on", "false"), ("note", "\"é \\\" 木\""), ("mode", "\"quick\""), ("tint", "\"#7fa650\""),
                     ("image", "\"images/wood.PNG\""), ("speed", "2.5")
                 })
        {
            Assert.Null(described.Set(target, name, Json(json)));
            Assert.Equal(json, described.Get(target, name));
        }

        Assert.Equal(new Everything { MaxHeat = 0.25, Count = 9, IsOn = false, Note = "é \" 木", Mode = Mode.Quick, Tint = new MaterialColor(0x7f, 0xa6, 0x50), Image = "images/wood.PNG", Speed = 2.5f },
            target);
        Assert.Null(described.Set(target, "tint", Json("null")));
        Assert.Null(described.Get(target, "tint"));
    }

    [Fact]
    public void SettingChangesTheBoxAndNothingWhenItIsNotAllowed()
    {
        var described = DescribedValues.Of(typeof(Burnable));
        var target = described.CreateDefault();
        Assert.Equal(new Burnable(0, 3), target);

        Assert.Null(described.Set(target, "burns", Json("0.7")));
        Assert.Equal(new Burnable(0.7f, 3), target);

        Assert.Equal("burns cannot be 7. It has to be a number from 0 to 1.", described.Set(target, "burns", Json("7")));
        Assert.Equal("seconds cannot be 0. It has to be a whole number of at least 1.", described.Set(target, "seconds", Json("0")));
        Assert.Equal(new Burnable(0.7f, 3), target);
        Assert.Equal("There is no value \"heat\". There are: burns, seconds.", Assert.Throws<ValueException>(() => described.Set(target, "heat", Json("1"))).Message);
    }

    [Theory]
    [InlineData("max_heat", "1e999")]
    [InlineData("max_heat", "\"NaN\"")]
    [InlineData("max_heat", "true")]
    [InlineData("max_heat", "null")]
    [InlineData("speed", "1e300")]
    [InlineData("count", "2.5")]
    [InlineData("count", "99999999999")]
    [InlineData("count", "1e30")]
    [InlineData("is_on", "1")]
    [InlineData("is_on", "\"true\"")]
    [InlineData("note", "3")]
    [InlineData("note", "null")]
    [InlineData("note", "\"\\ud800\"")]
    [InlineData("mode", "\"fast\"")]
    [InlineData("mode", "1")]
    [InlineData("tint", "\"red\"")]
    [InlineData("tint", "[1, 2, 3]")]
    [InlineData("image", "\"wood.exe\"")]
    public void WhatIsNotAllowedIsRefused(string name, string json)
    {
        Assert.StartsWith($"{name} cannot be ", DescribedValues.Of(typeof(Everything)).Check(name, Json(json)));
    }

    [Fact]
    public void ALimitIsComparedWithWhatIsWritten()
    {
        var described = DescribedValues.Of(typeof(Tenth));
        Assert.Null(described.Check("share", Json("0.1")));
        Assert.NotNull(described.Check("share", Json("0.1000001")));
    }

    [Fact]
    public void LongTextsAreRefusedWithAShortMessage()
    {
        var problem = DescribedValues.Of(typeof(Everything)).Check("note", Json($"\"{new string('x', 100_000)}\""));
        Assert.InRange(problem!.Length, 1, 200);
    }

    [Theory]
    [InlineData("burns", "0,7", "0.7")]
    [InlineData("burns", " 1 ", "1")]
    [InlineData("seconds", "12 s", "12")]
    [InlineData("seconds", "12s", "12")]
    public void ATypedNumberMayHaveACommaAndItsUnit(string name, string text, string json)
    {
        Assert.Equal(json, DescribedValues.Of(typeof(Burnable)).Parse(name, text));
    }

    [Theory]
    [InlineData("note", "two words", "\"two words\"")]
    [InlineData("is_on", "True", "true")]
    [InlineData("mode", "Very_Slow", "\"very_slow\"")]
    [InlineData("tint", "#7FA650", "\"#7fa650\"")]
    [InlineData("tint", "", "null")]
    public void TypedTextNeedsNoQuotes(string name, string text, string json)
    {
        Assert.Equal(json, DescribedValues.Of(typeof(Everything)).Parse(name, text));
    }

    [Fact]
    public void ATypedTextThatDoesNotFitIsExplained()
    {
        Assert.Equal("burns cannot be \"hot\". It has to be a number from 0 to 1.",
            Assert.Throws<ValueException>(() => DescribedValues.Of(typeof(Burnable)).Parse("burns", "hot")).Message);
        Assert.Equal("mode cannot be \"\". It has to be one of \"quick\", \"very_slow\".",
            Assert.Throws<ValueException>(() => DescribedValues.Of(typeof(Everything)).Parse("mode", "")).Message);
    }

    [Fact]
    public void ChoicesCanComeFromTheOwnerOfTheValue()
    {
        Assert.Null(DescribedValues.Of(typeof(Picks)).Check("target", Json("\"anything\"")));
        Assert.Equal("layer", DescribedValues.Of(typeof(Picks)).Values[0].ChoicesFrom);

        var described = DescribedValues.Of(typeof(Picks), source => source == "layer" ? ["height", "water"] : null);
        Assert.Equal(["height", "water"], described.Values[0].Choices);
        Assert.Null(described.Check("target", Json("\"water\"")));
        Assert.Equal("target cannot be \"sand\". It has to be one of \"height\", \"water\".", described.Check("target", Json("\"sand\"")));
    }

    [Fact]
    public void ATextIsAsLongAsItsDescriptionSays()
    {
        var described = DescribedValues.Of(typeof(Texts));
        var text = Json($"\"{new string('x', 1500)}\"");
        Assert.Contains("up to 1000 characters", described.Check("name", text));
        Assert.Null(described.Check("drawing", text));
    }

    [Theory]
    [InlineData(typeof(WrongLimits), "limits that leave nothing")]
    [InlineData(typeof(WrongDefault), "default that is not allowed")]
    [InlineData(typeof(WrongType), "which a value cannot be")]
    [InlineData(typeof(LimitOfText), "has no meaning")]
    [InlineData(typeof(OnlyRead), "cannot be read and set")]
    [InlineData(typeof(Throws), "out of matches")]
    public void AMistakeInTheCodeIsExplained(Type type, string message)
    {
        Assert.Contains(message, Assert.Throws<ValueException>(() => DescribedValues.Of(type)).Message);
    }

    public record struct Burnable(
        [Value("How well it burns.", Min = 0, Max = 1, Step = 0.01)] float Burns = 0,
        [Value("How long it burns.", Min = 1, Unit = "s")] int Seconds = 3);

    public enum Mode
    {
        Quick,
        VerySlow
    }

    public sealed record Everything
    {
        [Value("Heat.", Title = "The heat")]
        public double MaxHeat { get; init; } = 0.5;

        [Value("Count.")]
        public int Count { get; init; } = 7;

        [Value("On.")]
        public bool IsOn { get; set; } = true;

        [Value("Note.")]
        public string Note { get; init; } = "none";

        [Value("Mode.")]
        public Mode Mode { get; init; } = Mode.VerySlow;

        [Value("Tint.")]
        public MaterialColor? Tint { get; init; }

        [Value("Image.", Files = [".png", ".jpg"])]
        public string Image { get; init; }

        [Value("Speed.")]
        public float? Speed { get; init; }

        public int NotAValue { get; init; }
    }

    public record struct Tenth([Value("Share.", Max = 0.1)] float Share = 0.1f);

    public record Texts([Value("A name.")] string Name = "", [Value("A long one.", Longest = 2000)] string Drawing = "");

    public record Picks([Value("Which layer.", ChoicesFrom = "layer")] string Target = "");

    public record struct WrongLimits([Value("X.", Min = 2, Max = 1)] float X);

    public record struct WrongDefault([Value("X.", Min = 1)] float X = 0);

    public record struct WrongType([Value("X.")] DateTime X);

    public record struct LimitOfText([Value("X.", Max = 1)] string X);

    public sealed class OnlyRead
    {
        [Value("X.")]
        public int X => 1;
    }

    public sealed class Throws
    {
        public Throws()
        {
            throw new InvalidOperationException("out of matches");
        }

        [Value("X.")]
        public int X { get; set; }
    }
}
