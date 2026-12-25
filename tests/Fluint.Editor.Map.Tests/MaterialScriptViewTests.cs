//
// MaterialScriptViewTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>What the renderer does with materials that a script calculates, with a graphics card that only counts shaders. That the pictures are right is checked by the tool Fluint.Editor.Map.Speed.</summary>
[Collection("ImGui")] // One of them opens the whole window, and ImGui has one current context for the whole process.
public sealed class MaterialScriptViewTests : IDisposable
{
    private readonly List<string> _failed = [];
    private readonly MapDriver _map = new();
    private readonly MapRenderer _renderer;
    private readonly IMaterialScripts _scripts;
    private readonly List<string> _shaders = [];

    public MaterialScriptViewTests()
    {
        var host = _map.Host.Packet;
        _scripts = host.GetSingleton<IMaterialScripts>();
        var graphics = LookTests.Compiler.Around(new ThemeTests.FakeGraphics().Factory, text =>
        {
            if (!text.Contains("script_surface("))
            {
                return;
            }

            _shaders.Add(text);
            if (text.Contains("0.125"))
            {
                throw new InvalidOperationException("too much");
            }
        });
        _renderer = new MapRenderer(graphics, host.GetSingleton<IMaterialPalette>(), new Palette(new ThemeValues()), host.GetSingleton<IMaterialImages>(), host.GetSingleton<IMaterials>(), scripts: _scripts)
        {
            ScriptFailed = (path, _) => _failed.Add(path)
        };
    }

    public void Dispose()
    {
        _renderer.Dispose();
        _map.Dispose();
    }

    private void Write(string path, string text)
    {
        _map.Host.Project.Write(path, Encoding.UTF8.GetBytes(text));
    }

    private void Script(string name, string rough = "0.5", string more = "")
    {
        Write($"materials/{name}.script", $$$"""
                                            {"fluint_script":1}
                                            {"variable":"Color","type":"color","default":"#ff0000","setting":true}
                                            {"name":"color","box":"get:Color"}
                                            {"name":"point","box":"point"}
                                            {"name":"surface","box":"surface","set":{"roughness":{{{rough}}}},"from":{"color":"color"{{{more}}}}}

                                            """);
    }

    private void Box(string name, int x, string material)
    {
        var result = _map.Host.Editor.ExecuteJson(_map.Session, $$"""{"op":"create_box","name":"{{name}}","min":[{{x}},0,0],"max":[{{x + 1}},1,1],"material":"{{material}}"}""");
        Assert.True(result.Ok, result.Error?.Message);
    }

    private void Draw(int frames = 1)
    {
        for (var i = 0; i < frames; i++)
        {
            _map.Frame();
            _renderer.Update(_map.Map.Scene, new Palette(new ThemeValues()), [], [], StableId.None);
            _renderer.Draw(_map.Map.ViewOf(LevelView.Perspective.Id())!, new Vector2(1, 1), 1);
        }
    }

    private void DrawUntil(Func<bool> isThere)
    {
        Draw();
        Patient.Until(isThere, () => Draw(), () => $"{_renderer.LookPipelines.ScriptCount} ready, {_shaders.Count} shaders, {string.Join(' ', _failed)} {_map.Map.Message.Text}");
        Draw(2);
    }

    [Fact]
    public void MaterialsWithTheSameScriptShareOneShader()
    {
        Script("rust");
        Write("materials/dark.material", """{"fluint_material": 1, "surface": {"script": "materials/rust.script"}, "settings": {"Color": "#200000"}}""");
        Box("a", 0, "rust");
        Box("b", 2, "dark");
        DrawUntil(() => _renderer.LookPipelines.ScriptCount == 1 && _renderer.Textures.Scripts.Count() == 2);
        Assert.Single(_shaders);

        // Another value of a setting is only another number.
        Write("materials/dark.material", """{"fluint_material": 1, "surface": {"script": "materials/rust.script"}, "settings": {"Color": "#300000"}}""");
        DrawUntil(() => _renderer.Textures.Scripts.Any(script => script.Wanted.Average.Color == new MaterialColor(0x30, 0, 0)));
        Assert.Single(_shaders);
    }

    [Fact]
    public void NothingIsDrawnAgainWhenNothingChanges_UnlessItUsesTheTime()
    {
        Script("rust");
        Box("a", 0, "rust");
        DrawUntil(() => _renderer.LookPipelines.ScriptCount == 1);
        var work = _renderer.Work;
        Draw(5);
        Assert.Equal(work, _renderer.Work);

        Script("rust", more: ",\"metalness\":\"point.time\"");
        DrawUntil(() => _shaders.Count == 2 && _renderer.LookPipelines is { ScriptCount: 1, IsCompiling: false });
        work = _renderer.Work;
        Draw(5);
        Assert.Equal((work.Views + 5, work.Chunks), _renderer.Work);
    }

    [Fact]
    public void ALevelWithoutScriptsHasNoShaderOfOne()
    {
        Script("rust");
        Box("a", 0, "wood");
        Draw(3);
        Assert.Empty(_shaders);
        Assert.Equal(0, _renderer.LookPipelines.ScriptCount);
    }

    [Fact]
    public void WhatIsNoLongerDrawnIsForgotten()
    {
        Script("rust");
        Box("a", 0, "rust");
        DrawUntil(() => _renderer.LookPipelines.ScriptCount == 1);
        Assert.True(_map.Host.Editor.ExecuteJson(_map.Session, """{"op":"set_material","objects":["a"],"material":"wood"}""").Ok);
        DrawUntil(() => _renderer.LookPipelines.ScriptCount == 0);
    }

    [Fact]
    public void AScriptThatTheGraphicsCardRefusesLeavesWhatWasThere()
    {
        Script("rust");
        Box("a", 0, "rust");
        DrawUntil(() => _renderer.LookPipelines.ScriptCount == 1);
        var before = Assert.Single(_renderer.Textures.Scripts).Last;
        Script("rust", "0.125");
        DrawUntil(() => _failed.Count > 0);
        Assert.Equal(["materials/rust.script"], _failed);
        var drawn = Assert.Single(_renderer.Textures.Scripts);
        Assert.Same(before, drawn.Last);
        Assert.NotSame(before, drawn.Wanted);
        Assert.Equal(1, _renderer.LookPipelines.ScriptCount);
    }

    [Fact]
    public void AMistakeIsSaidAndThePictureStays()
    {
        Script("rust");
        Box("a", 0, "rust");
        DrawUntil(() => _renderer.LookPipelines.ScriptCount == 1);
        Script("rust", more: ",\"metalness\":\"nobody\"");
        DrawUntil(() => _map.Map.Message.Text.Contains("rust.script"));
        Assert.True(_map.Map.Message.IsProblem);
        Assert.Contains("surface", _map.Map.Message.Text);
        Assert.Single(_shaders);
        Assert.Equal(1, _renderer.LookPipelines.ScriptCount);
    }

    [Fact]
    public void TheWholeWindowDrawsItAndNamesTheBoxWithAMistake()
    {
        using var lab = new WindowLab();
        const string good = """
                            {"fluint_script":1}
                            {"name":"point","box":"point"}
                            {"name":"spots","box":"noise","set":{"size":0.2},"from":{"at":"point.at"}}
                            {"name":"surface","box":"surface","from":{"roughness":"spots"}}

                            """;
        lab.Project.Write("materials/spotted.script", Encoding.UTF8.GetBytes(good));
        Assert.Equal(CommandStatus.Success, lab.Ask("level-new", new { }).Status);
        Assert.Equal(CommandStatus.Success, lab.Ask("level-edit", new { operations = new { op = "create_box", min = new[] { 0, 0, 0 }, max = new[] { 1, 1, 1 }, material = "spotted" } }).Status);
        Assert.Equal(CommandStatus.Success, lab.Ask("map-look", new { look = "materials" }).Status);
        Patient.Until(() => lab.Window.Renderer.LookPipelines.ScriptCount == 1, () => lab.Frame(), () => lab.Map.Message.Text);

        // It stays on the screen when the next version has a mistake.
        lab.Project.Write("materials/spotted.script", Encoding.UTF8.GetBytes(good.Replace("\"noise\"", "\"nose\"")));
        Patient.Until(() => lab.Map.Message.Text.Contains("spots"), () => lab.Frame(), () => lab.Map.Message.Text);
        Assert.Equal(1, lab.Window.Renderer.LookPipelines.ScriptCount);
    }
}
