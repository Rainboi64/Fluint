//
// SurfaceTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Graphics.API.Common.Explicit;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Scripts that say what something looks like: calculated in .NET, and as shaders.</summary>
public class SurfaceTests
{
    private const string Head = """{"fluint_script":1}""" + "\n";

    public static TheoryData<string> Samples => new(ScriptHost.SampleNames);

    public static TheoryData<string> Cases => new(SurfaceCases.All.Select(one => one.Name));

    /// <summary>Compiles it as Vulkan and Metal do.</summary>
    private static void Compiles(ScriptShader shader)
    {
        var text = $$"""
            UNIFORM_BLOCK(3, Settings) { vec4 script_settings[{{ScriptShader.MostSettings}}]; };
            {{string.Join('\n', shader.Images.Select((_, i) => $"TEXTURE_2D({i}, script_image{i});"))}}
            {{shader.Text}}
            layout(location = 0) out vec4 o_color;
            void main()
            {
                vec3 color; float roughness, metalness, bumps, glow, transparency;
                script_surface(gl_FragCoord.xyz, gl_FragCoord.xyz, vec3(0.0, 1.0, 0.0), 0.0, color, roughness, metalness, bumps, glow, transparency);
                o_color = vec4(color + roughness + metalness + bumps + glow, transparency);
            }
            """;
        var compiled = ShaderCompiler.Compile("test", "surface", ShaderStage.Pixel, text, new Dictionary<string, string>());
        Assert.Contains("fragment", ShaderCompiler.ToMetal("test", "surface", ShaderStage.Pixel, compiled));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void ASampleIsASurfaceForBothCompilers(string name)
    {
        using var host = new ScriptHost();
        var text = ScriptHost.Sample(name);
        var shader = host.Shader(text, out var problems);
        Assert.Equal("", problems);
        Compiles(shader!);
        var color = host.Look(text, new ScriptPoint(new Vector3(1, 2, 3), new Vector2(0.4f, 0.7f), Vector3.UnitY)).Color;
        Assert.InRange(color.Red + color.Green + color.Blue, 0.001f, 3);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void EverythingASurfaceCanUseBecomesAShader(string name)
    {
        using var host = new ScriptHost();
        var text = SurfaceCases.All.First(one => one.Name == name).Text;
        var shader = host.Shader(text, out var problems);
        Assert.Equal("", problems);
        Compiles(shader!);
        host.Look(text, new ScriptPoint(new Vector3(1, 2, 3), new Vector2(0.4f, 0.7f), Vector3.UnitY));
    }

    [Fact]
    public void ItKnowsThePointAndItsSettings()
    {
        using var host = new ScriptHost();
        const string text = Head + """
            {"variable":"Much","type":"number","default":0.25,"setting":true,"min":0,"max":1}
            {"variable":"Tint","type":"color","default":"#ffffff","setting":true}
            {"name":"point","box":"point"}
            {"name":"at","box":"parts-of-place","from":{"place":"point.at"}}
            {"name":"on","box":"parts-of-place","from":{"place":"point.on"}}
            {"name":"facing","box":"parts-of-place","from":{"place":"point.facing"}}
            {"name":"much","box":"get:Much"}
            {"name":"tint","box":"get:Tint"}
            {"name":"surface","box":"surface","from":{"roughness":"much","metalness":"facing.up","bumps":"on.east","glow":"at.south","transparency":"point.time","color":"tint"}}
            """;
        var point = new ScriptPoint(new Vector3(1, 2, 3), new Vector2(0.5f, 0.75f), Vector3.UnitY, 0.125);
        Assert.Equal(new ScriptLook(new ScriptColor(1, 1, 1), 0.25, 1, 0.5, 3, 0.125), host.Look(text, point));
        var changed = host.Look(text, point, PropertyMap.Empty.With("Much", "0.75").With("Tint", "\"#000000\""));
        Assert.Equal((0.75, new ScriptColor(0, 0, 0)), (changed.Roughness, changed.Color));

        var shader = host.Shader(text, out _)!;
        Assert.Equal(["Much", "Tint"], shader.Settings.Select(setting => setting.Name).Order(StringComparer.Ordinal));
        Assert.True(shader is { UsesTime: true, HasBumps: true, IsSeeThrough: true, Images.IsEmpty: true });
    }

    [Fact]
    public void AnotherSettingIsNoOtherShader()
    {
        using var host = new ScriptHost();
        var text = SurfaceCases.All.First(one => one.Name == "settings").Text;
        Assert.Equal(host.Shader(text, out _)!.Text, host.Shader(text.Replace("\"default\":0.4", "\"default\":0.9"), out _)!.Text);
    }

    [Fact]
    public void WithoutWhereItIs_ItIsTheSameEverywhere()
    {
        using var host = new ScriptHost();
        const string text = Head + """{"name":"surface","box":"surface","set":{"color":"#ff0000","roughness":0.5}}""";
        Assert.Equal(new ScriptLook(new ScriptColor(1, 0, 0), 0.5), host.Look(text, default));
        Assert.True(host.Shader(text, out _) is { UsesTime: false, HasBumps: false, IsSeeThrough: false });
    }

    [Fact]
    public void APointDoesNotSeeWhatAnotherOneLeft()
    {
        using var host = new ScriptHost();
        var script = host.Check(SurfaceCases.All.First(one => one.Name == "ways").Text);
        var looks = new ScriptLook[3];
        var point = new ScriptPoint(default, new Vector2(1, 0), Vector3.UnitY);
        host.Packet.GetSingleton<IScriptSurfaces>().Compile(script, PropertyMap.Empty, _ => null)([point, point with { On = new Vector2(-1, 2.5f) }, point], looks);
        Assert.Equal(3.45, looks[0].Glow, 6);
        Assert.Equal((3, 0.75), (looks[1].Glow, looks[1].Metalness));
        Assert.Equal(looks[0], looks[2]);
    }

    [Fact]
    public void APictureRepeats_AndTheFirstRowIsTheTop()
    {
        using var host = new ScriptHost();
        const string text = Head + """
            {"name":"point","box":"point"}
            {"name":"picture","box":"image","from":{"on":"point.on"},"set":{"file":"textures/a.png","width":2,"height":2}}
            {"name":"surface","box":"surface","from":{"color":"picture"}}
            """;
        var pixels = new ImagePixels(2, 2, [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255]);
        ScriptColor At(float right, float up) => host.Look(text, new ScriptPoint(default, new Vector2(right, up), Vector3.UnitZ), null, path => path == "textures/a.png" ? pixels : null).Color;
        Assert.Equal(new ScriptColor(1, 0, 0), At(0.5f, -0.5f));
        Assert.Equal(new ScriptColor(0, 1, 0), At(1.5f, -0.5f));
        Assert.Equal(new ScriptColor(0, 0, 1), At(0.5f, -1.5f));
        Assert.Equal(new ScriptColor(0, 0, 1), At(-1.5f, 0.5f));
        Assert.Equal(new ScriptColor(1, 1, 1), host.Look(text, default).Color); // It is not there.

        var shader = host.Shader(text, out _)!;
        Assert.Equal(["textures/a.png"], shader.Images.AsEnumerable());
        Compiles(shader);
    }

    [Theory]
    [InlineData("""{"variable":"n","type":"number"}""", """{"name":"r","box":"get:n"}""" + "\n" + """{"name":"p","box":"point","then":"s"}""" + "\n" + """{"name":"s","box":"set:n","set":{"to":1},"then":"surface"}""", "cannot change something that all of them have")]
    [InlineData("""{"name":"p","box":"point"}""", """{"name":"r","box":"plus"}""" + "\n" + """{"name":"other","box":"surface"}""", "more than one box \"surface\"")]
    [InlineData("""{"name":"p","box":"point"}""", """{"name":"r","box":"plus"}""" + "\n" + """{"name":"other","box":"point"}""", "more than one box \"point\"")]
    public void WhatASurfaceCannotDoIsSaid(string first, string second, string expected)
    {
        using var host = new ScriptHost();
        Assert.Contains(expected, host.Problems($"{first}\n{second}\n" + """{"name":"surface","box":"surface","from":{"roughness":"r"}}"""));
    }

    [Fact]
    public void APointNeedsAnEnd()
    {
        using var host = new ScriptHost();
        Assert.Contains("Add a box \"surface\"", host.Problems("""{"name":"p","box":"point"}"""));
    }

    [Fact]
    public void AFunctionThatCallsItselfIsRefused()
    {
        using var host = new ScriptHost();
        Assert.Contains("again: The function \"F\" calls itself", host.Problems("""
            {"function":"F","takes":[{"name":"n","type":"number"}],"gives":[{"name":"r","type":"number"}]}
            {"in":"F","name":"in","box":"function"}
            {"in":"F","name":"less","box":"minus","from":{"a":"in"},"set":{"b":1}}
            {"in":"F","name":"again","box":"call:F","from":{"n":"less"}}
            {"in":"F","name":"out","box":"return","from":{"r":"again"}}
            {"name":"x","box":"call:F","set":{"n":3}}
            {"name":"surface","box":"surface","from":{"roughness":"x"}}
            """));
    }

    [Theory]
    [InlineData("""{"name":"loop","box":"repeat","from":{"times":"many"},"then":{"after":"surface"}}""", "loop: It is not known beforehand how often it goes around")]
    [InlineData("""{"name":"loop","box":"repeat","set":{"times":5000},"then":{"after":"surface"}}""", "loop: It goes around up to 5000 times")]
    [InlineData("""{"name":"loop","box":"repeat","from":{"times":"least"},"then":{"after":"surface"}}""", "")]
    public void ALoopNeedsAnEndThatIsKnown(string loop, string expected)
    {
        using var host = new ScriptHost();
        host.Shader(Head + """
            {"name":"p","box":"point","then":"loop"}
            {"name":"many","box":"times","from":{"a":"p.time"},"set":{"b":3}}
            {"name":"least","box":"smaller-of","from":{"a":"many"},"set":{"b":9}}
            {"name":"surface","box":"surface"}

            """ + loop, out var problems);
        Assert.Contains(expected, problems);
        Assert.Equal(expected.Length == 0, problems.Length == 0);
    }

    [Fact]
    public void TooMuchWorkForEveryPointIsRefused()
    {
        using var host = new ScriptHost();
        Assert.Null(host.Shader(Head + """
            {"variable":"sum","type":"number","per":"run"}
            {"name":"p","box":"point","then":"loop"}
            {"name":"loop","box":"repeat","set":{"times":900},"then":{"each":"inner","after":"surface"}}
            {"name":"inner","box":"repeat","set":{"times":900},"then":{"each":"add"}}
            {"name":"n","box":"noise","from":{"at":"p.at"}}
            {"name":"add","box":"increase:sum","from":{"by":"n"}}
            {"name":"surface","box":"surface"}
            """, out var problems));
        Assert.Contains("too much work for every point", problems);
    }
}
