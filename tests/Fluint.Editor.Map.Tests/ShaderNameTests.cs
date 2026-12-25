//
// ShaderNameTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Fluint.Editor.Map.Rendering;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>What the graphics cards of a page want and all others let pass.</summary>
public partial class ShaderNameTests
{
    [GeneratedRegex(@"UNIFORM_BLOCK\((?<slot>\d+), (?<block>\w+)\) \{(?<fields>[^}]*)\}")]
    private static partial Regex Blocks();

    [GeneratedRegex(@"^\s*(?:mat4|vec[234]|float|int)\s+(?<name>\w+)", RegexOptions.Multiline)]
    private static partial Regex Fields();

    [GeneratedRegex(@"TEXTURE(?:_\w+)?\([^,()]+, (?<name>\w+)\)")]
    private static partial Regex Textures();

    /// <summary>A vertex and a pixel shader that have different constant buffers cannot be put together in WebGL when a value in both has the same name.</summary>
    [Fact]
    public void ValuesInDifferentSlots_HaveDifferentNames()
    {
        var texts = new[] { typeof(MapShaders), typeof(LookShaders) }.SelectMany(type => type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(field => field.IsLiteral && field.FieldType == typeof(string)).Select(field => (string)field.GetRawConstantValue()!);
        var slots = texts.SelectMany(text => Blocks().Matches(text))
            .SelectMany(block => Fields().Matches(block.Groups["fields"].Value).Select(field => (Name: field.Groups["name"].Value, Slot: block.Groups["slot"].Value)))
            .GroupBy(value => value.Name).ToDictionary(group => group.Key, group => group.Select(value => value.Slot).Distinct().ToList());

        Assert.Contains("u_thing_eye", slots.Keys);
        Assert.Contains("u_eye", slots.Keys);
        Assert.Empty(slots.Where(pair => pair.Value.Count > 1).Select(pair => pair.Key));

        // The same is true for a value and a texture. Their names are put into the text when a look is made, so they are only in the source.
        var textures = Directory.GetFiles(Source(), "*.cs").SelectMany(file => Textures().Matches(File.ReadAllText(file))).Select(match => match.Groups["name"].Value).ToHashSet();
        Assert.Contains("u_image", textures);
        Assert.Empty(slots.Keys.Intersect(textures));
    }

    private static string Source([CallerFilePath] string file = "")
    {
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src", "Fluint.Editor.Map", "Rendering"));
    }
}
