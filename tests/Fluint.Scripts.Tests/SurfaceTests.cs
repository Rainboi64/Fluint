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
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Scripts that say what something looks like: calculated in .NET, and as shaders.</summary>
public class SurfaceTests
{
    private const string Head = """{"fluint_script":1}""" + "\n";

    public static TheoryData<string> Samples => new(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "samples", "materials"), "*.script").Select(file => Path.GetFileName(file)));

    public static TheoryData<string> Cases => new(SurfaceCases.All.Select(one => one.Name));

    private static CheckedScript Check(ScriptHost host, string text)
    {
        var script = host.Packet.GetSingleton<IScriptChecker>().Check("materials/test.script", host.Read(text), path => host.Format.Read(path, host.Project.Read(path)), RunLimits.For(null, null), out var problems);
        Assert.True(script != null, string.Join('\n', problems));
        return script;
    }

    private static ScriptLook Look(ScriptHost host, string text, ScriptPoint point, PropertyMap? settings = null, Func<string, ImagePixels?>? imageOf = null)
    {
        var looks = new ScriptLook[1];
        host.Packet.GetSingleton<IScriptSurfaces>().Compile(Check(host, text), settings ?? PropertyMap.Empty, imageOf ?? (_ => null))([point], looks);
        return looks[0];
    }

    private static ScriptShader? Shader(ScriptHost host, string text, out string problems)
    {
        var shader = host.Packet.GetSingleton<IScriptShaders>().Compile(Check(host, text), out var found);
        problems = string.Join('\n', found.Select(problem => $"{problem.Box}: {problem.Message} {problem.Hint}"));
        return shader;
    }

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
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "materials", name));
        var shader = Shader(host, text, out var problems);
        Assert.Equal("", problems);
        Compiles(shader!);
        var color = Look(host, text, new ScriptPoint(new Vector3(1, 2, 3), new Vector2(0.4f, 0.7f), Vector3.UnitY)).Color;
        Assert.InRange(color.Red + color.Green + color.Blue, 0.001f, 3);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void EverythingASurfaceCanUseBecomesAShader(string name)
    {
        using var host = new ScriptHost();
        var text = SurfaceCases.All.First(one => one.Name == name).Text;
        var shader = Shader(host, text, out var problems);
        Assert.Equal("", problems);
        Compiles(shader!);
        Look(host, text, new ScriptPoint(new Vector3(1, 2, 3), new Vector2(0.4f, 0.7f), Vector3.UnitY));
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
        Assert.Equal(new ScriptLook(new ScriptColor(1, 1, 1), 0.25, 1, 0.5, 3, 0.125), Look(host, text, point));
        var changed = Look(host, text, point, PropertyMap.Empty.With("Much", "0.75").With("Tint", "\"#000000\""));
        Assert.Equal((0.75, new ScriptColor(0, 0, 0)), (changed.Roughness, changed.Color));

        var shader = Shader(host, text, out _)!;
        Assert.Equal(["Much", "Tint"], shader.Settings.Select(setting => setting.Name).Order(StringComparer.Ordinal));
        Assert.True(shader is { UsesTime: true, HasBumps: true, IsSeeThrough: true, Images.IsEmpty: true });
    }

    [Fact]
    public void AnotherSettingIsNoOtherShader()
    {
        using var host = new ScriptHost();
        var text = SurfaceCases.All.First(one => one.Name == "settings").Text;
        Assert.Equal(Shader(host, text, out _)!.Text, Shader(host, text.Replace("\"default\":0.4", "\"default\":0.9"), out _)!.Text);
    }

    [Fact]
    public void WithoutWhereItIs_ItIsTheSameEverywhere()
    {
        using var host = new ScriptHost();
        const string text = Head + """{"name":"surface","box":"surface","set":{"color":"#ff0000","roughness":0.5}}""";
        Assert.Equal(new ScriptLook(new ScriptColor(1, 0, 0), 0.5), Look(host, text, default));
        Assert.True(Shader(host, text, out _) is { UsesTime: false, HasBumps: false, IsSeeThrough: false });
    }

    [Fact]
    public void APointDoesNotSeeWhatAnotherOneLeft()
    {
        using var host = new ScriptHost();
        var script = Check(host, SurfaceCases.All.First(one => one.Name == "ways").Text);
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
        ScriptColor At(float right, float up) => Look(host, text, new ScriptPoint(default, new Vector2(right, up), Vector3.UnitZ), null, path => path == "textures/a.png" ? pixels : null).Color;
        Assert.Equal(new ScriptColor(1, 0, 0), At(0.5f, -0.5f));
        Assert.Equal(new ScriptColor(0, 1, 0), At(1.5f, -0.5f));
        Assert.Equal(new ScriptColor(0, 0, 1), At(0.5f, -1.5f));
        Assert.Equal(new ScriptColor(0, 0, 1), At(-1.5f, 0.5f));
        Assert.Equal(new ScriptColor(1, 1, 1), Look(host, text, default).Color); // It is not there.

        var shader = Shader(host, text, out _)!;
        Assert.Equal(["textures/a.png"], shader.Images.AsEnumerable());
        Compiles(shader);
    }

    [Theory]
    [InlineData("""{"name":"c","box":"chance"}""", """{"name":"r","box":"choose","from":{"is":"c"},"set":{"yes":1,"no":0}}""", "There is no chance in a surface")]
    [InlineData("""{"variable":"n","type":"number"}""", """{"name":"r","box":"get:n"}""" + "\n" + """{"name":"p","box":"point","then":"s"}""" + "\n" + """{"name":"s","box":"set:n","set":{"to":1},"then":"surface"}""", "cannot change something that all of them have")]
    [InlineData("""{"name":"p","box":"point"}""", """{"name":"r","box":"plus"}""" + "\n" + """{"name":"other","box":"surface"}""", "more than one box \"surface\"")]
    [InlineData("""{"name":"p","box":"point"}""", """{"name":"r","box":"plus"}""" + "\n" + """{"name":"other","box":"point"}""", "more than one box \"point\"")]
    [InlineData("""{"name":"go","box":"start"}""", """{"name":"r","box":"plus"}""", "either a material or something that happens")]
    public void WhatASurfaceCannotDoIsSaid(string first, string second, string expected)
    {
        using var host = new ScriptHost();
        Assert.Contains(expected, host.Problems($"{first}\n{second}\n" + """{"name":"surface","box":"surface","from":{"roughness":"r"}}"""));
    }

    [Fact]
    public void APictureIsOnlyForSurfaces_AndAPointNeedsAnEnd()
    {
        using var host = new ScriptHost();
        Assert.Contains("Only a surface can look into a picture", host.Problems("""
            {"variable":"c","type":"color"}
            {"name":"go","box":"start","then":"s"}
            {"name":"at","box":"place"}
            {"name":"i","box":"image","from":{"on":"at"},"set":{"file":"a.png"}}
            {"name":"s","box":"set:c","from":{"to":"i"}}
            """));
        Assert.Contains("Add a box \"surface\"", host.Problems("""{"name":"p","box":"point"}"""));
    }

    [Theory]
    [InlineData("""{"name":"x","box":"test-fail"}""", "x: The box \"test-fail\" is made in C#")]
    [InlineData("""
        {"function":"F","takes":[{"name":"n","type":"number"}],"gives":[{"name":"r","type":"number"}]}
        {"in":"F","name":"in","box":"function"}
        {"in":"F","name":"less","box":"minus","from":{"a":"in"},"set":{"b":1}}
        {"in":"F","name":"again","box":"call:F","from":{"n":"less"}}
        {"in":"F","name":"small","box":"less-than","from":{"a":"in"},"set":{"b":1}}
        {"in":"F","name":"which","box":"choose","from":{"is":"small","no":"again"},"set":{"yes":0}}
        {"in":"F","name":"out","box":"return","from":{"r":"which"}}
        {"name":"x","box":"call:F","set":{"n":3}}
        """, "calls itself. A graphics card cannot do that")]
    public void WhatAGraphicsCardCannotDoIsSaidWithTheBox(string lines, string expected)
    {
        using var host = new ScriptHost();
        Assert.Null(Shader(host, Head + lines + "\n" + """{"name":"surface","box":"surface","from":{"roughness":"x"}}""", out var problems));
        Assert.Contains(expected, problems);
    }

    [Theory]
    [InlineData("""{"name":"loop","box":"repeat-while","then":{"after":"surface"}}""", "loop: It is not known beforehand when \"repeat-while\" ends")]
    [InlineData("""{"name":"loop","box":"repeat","from":{"times":"many"},"then":{"after":"surface"}}""", "loop: It is not known beforehand how often it goes around")]
    [InlineData("""{"name":"loop","box":"repeat","set":{"times":5000},"then":{"after":"surface"}}""", "loop: It goes around up to 5000 times")]
    [InlineData("""{"name":"loop","box":"repeat","from":{"times":"least"},"then":{"after":"surface"}}""", "")]
    public void ALoopNeedsAnEndThatIsKnown(string loop, string expected)
    {
        using var host = new ScriptHost();
        Shader(host, Head + """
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
        Assert.Null(Shader(host, Head + """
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
