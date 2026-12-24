using System.Globalization;
using System.Text.Json;
using Fluint.Layer.Commands;

namespace Fluint.Commands.Tests;

/// <summary>
///     The binder: console words and a JSON object become the same typed arguments, and a call that does not
///     fit is refused with a message that names the parameter.
/// </summary>
public class BinderTests
{
    private static readonly CommandDescriptor Descriptor = new Sample().Descriptor;

    private static Sample.Arguments Tokens(params string[] tokens)
    {
        return CommandBinder.FromTokens(Descriptor, tokens).To<Sample.Arguments>();
    }

    private static Sample.Arguments Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return CommandBinder.FromJson(Descriptor, document.RootElement).To<Sample.Arguments>();
    }

    private static string TokenError(CommandDescriptor descriptor, params string[] tokens)
    {
        return Assert.Throws<CommandBindingException>(() => CommandBinder.FromTokens(descriptor, tokens)).Message;
    }

    private static string JsonError(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return Assert.Throws<CommandBindingException>(() => CommandBinder.FromJson(Descriptor, root)).Message;
    }

    private static void AssertSame(Sample.Arguments expected, Sample.Arguments actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Count, actual.Count);
        Assert.Equal(expected.Scale, actual.Scale);
        Assert.Equal(expected.Visible, actual.Visible);
        Assert.Equal(expected.Shape, actual.Shape);
        Assert.Equal(expected.OutputFile, actual.OutputFile);
        Assert.Equal(expected.Ids, actual.Ids);
    }

    // ---- the same values, whichever way they arrive ----

    [Fact]
    public void PositionalWords_NamedWords_AndJson_GiveTheSameArguments()
    {
        var expected = new Sample.Arguments
        {
            Name = "crate", Count = 3, Scale = 0.25f, Visible = true, Shape = Shape.RoundedCube,
            OutputFile = "out/a b.obj", Ids = [7, 8, 9]
        };

        AssertSame(expected, Tokens("crate", "3", "0.25", "true", "rounded_cube", "out/a b.obj", "7", "8", "9"));

        AssertSame(expected, Tokens("--ids", "7", "--shape", "rounded-cube", "--output-file", "out/a b.obj",
            "--visible", "--scale=0.25", "--count", "3", "--name", "crate", "--ids", "8", "--ids", "9"));

        AssertSame(expected, Json(
            """
            {"name":"crate","count":3,"scale":0.25,"visible":true,"shape":"rounded_cube",
             "output_file":"out/a b.obj","ids":[7,8,9]}
            """));
    }

    [Fact]
    public void ParametersLeftOut_KeepTheDefaultsTheArgumentsClassDeclares()
    {
        foreach (var arguments in new[] { Tokens("crate", "3"), Json("""{"name":"crate","count":3}""") })
        {
            Assert.Equal(1.5f, arguments.Scale);
            Assert.False(arguments.Visible);
            Assert.Equal(Shape.Cube, arguments.Shape);
            Assert.Null(arguments.OutputFile);
            Assert.Empty(arguments.Ids);
        }
    }

    [Fact]
    public void NamedAndPositionalWords_CanBeMixed_AndPositionsSkipWhatWasNamed()
    {
        // 'count' is named, so the plain words fill 'name' and then 'scale'.
        var arguments = Tokens("--count", "2", "crate", "4");

        Assert.Equal("crate", arguments.Name);
        Assert.Equal(2, arguments.Count);
        Assert.Equal(4f, arguments.Scale);
    }

    [Fact]
    public void BooleanFlag_AloneIsTrue_AndAlsoTakesAValue()
    {
        Assert.True(Tokens("crate", "1", "--visible").Visible);
        Assert.False(Tokens("crate", "1", "--visible", "off").Visible);
        Assert.True(Tokens("crate", "1", "--visible=yes").Visible);

        // The word after the flag is not a boolean, so it is the next positional argument (scale).
        var arguments = Tokens("crate", "1", "--visible", "2.5");
        Assert.True(arguments.Visible);
        Assert.Equal(2.5f, arguments.Scale);
    }

    [Fact]
    public void NegativeNumbers_AreValues_NotNames()
    {
        var arguments = Tokens("crate", "1", "-0.5", "--ids", "-3");

        Assert.Equal(-0.5f, arguments.Scale);
        Assert.Equal([-3], arguments.Ids);
    }

    [Fact]
    public void Numbers_UseADot_WhateverTheComputersLanguageIs()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            // German writes one half as "0,5". A command line must mean the same thing everywhere.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            Assert.Equal(0.5f, Tokens("crate", "1", "0.5").Scale);
            Assert.Contains("'0,5' is not a number", TokenError(Descriptor, "crate", "1", "0,5"));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void EnumWords_IgnoreCase_AndAcceptTheCSharpSpelling()
    {
        Assert.Equal(Shape.Sphere, Tokens("crate", "1", "--shape", "SPHERE").Shape);
        Assert.Equal(Shape.RoundedCube, Tokens("crate", "1", "--shape", "RoundedCube").Shape);
        Assert.Equal(Shape.RoundedCube, Json("""{"name":"a","count":1,"shape":"rounded-cube"}""").Shape);
    }

    [Fact]
    public void EnumWords_CanHaveOtherNames_WhichAreNotOffered()
    {
        Assert.Equal(Shape.Sphere, Tokens("crate", "1", "--shape", "Ball").Shape);
        Assert.Equal(Shape.Sphere, Json("""{"name":"a","count":1,"shape":"3d-ball"}""").Shape);
        Assert.DoesNotContain("ball", TokenError(Descriptor, "crate", "1", "--shape", "cone"));
    }

    [Fact]
    public void Json_AcceptsNumbersAndBooleansWrittenAsStrings()
    {
        var arguments = Json("""{"name":"a","count":"3","scale":"0.5","visible":"on","ids":["1",2]}""");

        Assert.Equal(3, arguments.Count);
        Assert.Equal(0.5f, arguments.Scale);
        Assert.True(arguments.Visible);
        Assert.Equal([1, 2], arguments.Ids);
    }

    [Fact]
    public void Json_NullMeansLeftOut_AndAWholeNumberMayHaveAZeroFraction()
    {
        var arguments = Json("""{"name":"a","count":3.0,"scale":null}""");

        Assert.Equal(3, arguments.Count);
        Assert.Equal(1.5f, arguments.Scale);
    }

    // ---- the rest of the line ----

    [Fact]
    public void RestArray_TakesEveryWordAfterItsPosition_Untouched()
    {
        var descriptor = new Forward().Descriptor;

        var words = CommandBinder.FromTokens(descriptor, ["mesh-color", "--r", "1", "--", "-x"])
            .To<Forward.Arguments>();

        Assert.Equal("mesh-color", words.Command);
        Assert.Equal(["--r", "1", "--", "-x"], words.Words);
    }

    [Fact]
    public void RestString_JoinsTheWords_AndIsOneStringInJson()
    {
        var descriptor = new Sentence().Descriptor;

        Assert.Equal("select * from state --all",
            CommandBinder.FromTokens(descriptor, ["select", "*", "from", "state", "--all"]).To<Sentence.Arguments>().Text);

        using var document = JsonDocument.Parse("""{"text":"select * from state"}""");
        Assert.Equal("select * from state",
            CommandBinder.FromJson(descriptor, document.RootElement).To<Sentence.Arguments>().Text);

        Assert.Null(CommandBinder.FromTokens(descriptor, []).To<Sentence.Arguments>().Text);
    }

    [Fact]
    public void OptionsAfterRest_AreGivenByName_BeforeTheTextStarts()
    {
        var descriptor = new RestWithOptions().Descriptor;

        var arguments = CommandBinder.FromTokens(descriptor, ["--loud", "--title=News", "say", "--title", "x"])
            .To<RestWithOptions.Arguments>();
        Assert.Equal(("say --title x", "News", true), (arguments.Text, arguments.Title, arguments.Loud));

        // Any other word with dashes belongs to the text, as without options.
        Assert.Equal("--other one", CommandBinder.FromTokens(descriptor, ["--other", "one"]).To<RestWithOptions.Arguments>().Text);
    }

    [Fact]
    public void DoubleDash_EndsTheNames()
    {
        // Without '--' the word '--weird' would be read as a parameter name.
        Assert.Equal("--weird", Tokens("--", "--weird", "1").Name);
    }

    // ---- errors name the parameter and say what is wrong ----

    [Fact]
    public void MissingRequiredParameters_AreNamed()
    {
        Assert.Equal("missing required parameters 'name', 'count'", TokenError(Descriptor));
        Assert.Equal("missing required parameter 'count'", TokenError(Descriptor, "crate"));
        Assert.Equal("missing required parameter 'count'", JsonError("""{"name":"crate"}"""));
    }

    [Fact]
    public void WrongValues_SayWhichParameterAndWhy()
    {
        Assert.Equal("parameter 'count': 'three' is not a whole number", TokenError(Descriptor, "a", "three"));
        Assert.Equal("parameter 'count': '2.5' is not a whole number", TokenError(Descriptor, "a", "2.5"));
        Assert.Equal("parameter 'scale': 'big' is not a number", TokenError(Descriptor, "a", "1", "big"));
        Assert.Equal("parameter 'visible': 'maybe' is not true or false", TokenError(Descriptor, "a", "1", "--visible=maybe"));
        Assert.Equal("parameter 'shape': 'cone' is not one of: cube, sphere, rounded_cube",
            TokenError(Descriptor, "a", "1", "--shape", "cone"));
        Assert.Equal("parameter 'ids': 'x' is not a whole number", TokenError(Descriptor, "a", "1", "--ids", "x"));
    }

    [Fact]
    public void NumbersOutsideTheDeclaredRange_AreRefused()
    {
        Assert.Equal("parameter 'count': 11 is above the maximum of 10", TokenError(Descriptor, "a", "11"));
        Assert.Equal("parameter 'count': -1 is below the minimum of 0", JsonError("""{"name":"a","count":-1}"""));
    }

    [Fact]
    public void WholeNumbersTooLargeForTheProperty_AreRefused_NotWrappedAround()
    {
        Assert.Contains("parameter 'ids': 3000000000 does not fit",
            TokenError(Descriptor, "a", "1", "--ids", "3000000000"));
    }

    [Fact]
    public void UnknownNames_TooManyWords_AndRepeats_AreRefused()
    {
        Assert.Equal("unknown parameter 'colour': 'sample' takes: name, count, scale, visible, shape, output_file, ids",
            TokenError(Descriptor, "a", "1", "--colour", "red"));
        Assert.Equal("parameter 'count' was given twice", TokenError(Descriptor, "a", "--count", "1", "--count", "2"));
        Assert.Equal("parameter 'count': '--count' needs a value after it", TokenError(Descriptor, "a", "--count"));

        var ping = new Ping().Descriptor;
        Assert.Equal("unexpected argument 'now': 'ping' takes no parameters", TokenError(ping, "now"));

        var one = new CommandDescriptor
        {
            Name = "one",
            Parameters = [new CommandParameter { Name = "text", Kind = CommandParameterKind.String }]
        };
        Assert.Equal("unexpected argument 'extra': 'one' takes 1 parameter(s): text", TokenError(one, "hello", "extra"));
    }

    [Fact]
    public void Json_WrongTypes_AreRefused()
    {
        Assert.Equal("parameter 'name': expected a string, not the number 5", JsonError("""{"name":5,"count":1}"""));
        Assert.Equal("parameter 'count': expected a whole number, not the boolean true", JsonError("""{"name":"a","count":true}"""));
        Assert.Equal("parameter 'count': 2.5 is not a whole number", JsonError("""{"name":"a","count":2.5}"""));
        Assert.Equal("parameter 'ids' must be an array, not the number 4", JsonError("""{"name":"a","count":1,"ids":4}"""));
        Assert.Equal("parameter 'visible': expected true or false, not the number 1", JsonError("""{"name":"a","count":1,"visible":1}"""));
        Assert.Equal("unknown parameter 'size': 'sample' takes: name, count, scale, visible, shape, output_file, ids",
            JsonError("""{"name":"a","count":1,"size":2}"""));
        Assert.Equal("the arguments of 'sample' must be a JSON object, not an array", JsonError("[1,2]"));
    }

    [Fact]
    public void Json_NoArgumentsAtAll_IsFineForACommandThatNeedsNone()
    {
        var ping = new Ping().Descriptor;

        Assert.Empty(CommandBinder.FromJson(ping, default).Given);

        using var document = JsonDocument.Parse("null");
        Assert.Empty(CommandBinder.FromJson(ping, document.RootElement).Given);
    }

    // ---- a descriptor written by hand, without an arguments class ----

    [Fact]
    public void HandWrittenDescriptor_BindsToNaturalTypes_AndFillsDefaults()
    {
        var descriptor = new CommandDescriptor
        {
            Name = "resize",
            Parameters =
            [
                new CommandParameter { Name = "width", Kind = CommandParameterKind.Integer, Required = true },
                new CommandParameter { Name = "unit", Kind = CommandParameterKind.Enum, EnumValues = ["px", "cm"], Default = "px" },
                new CommandParameter { Name = "tags", Kind = CommandParameterKind.String, IsArray = true }
            ]
        };

        var arguments = CommandBinder.FromTokens(descriptor, ["640", "--tags", "a", "--tags", "b"]);

        Assert.Equal(640L, arguments.Get<long>("width"));
        Assert.Equal("px", arguments.Get<string>("unit"));
        Assert.Equal(["a", "b"], arguments.Get<string[]>("tags"));
        Assert.Equal("cm", CommandBinder.FromTokens(descriptor, ["1", "CM"]).Get<string>("unit"));
    }
}
