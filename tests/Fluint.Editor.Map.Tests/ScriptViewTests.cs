//
// ScriptViewTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Machines;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Levels.Tests;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>What the views show of a level in which scripts play, and a script as a brush.</summary>
public sealed class ScriptViewTests : IDisposable
{
    private readonly MapDriver _map;
    private readonly ILevelRunner _runner;

    public ScriptViewTests()
    {
        var host = new TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "samples"), "*.script"))
        {
            host.Project.Write($"scripts/{Path.GetFileName(file)}", File.ReadAllBytes(file));
        }

        _runner = host.Packet.GetSingleton<ILevelRunner>();
        var brush = new BrushTool(host.Packet.GetSingleton<IStrokes>(), host.Packet.GetSingleton<IGrowthCalculator>(), host.Project, host.Packet.GetSingleton<IScriptRunner>(),
            host.Packet.GetSingleton<IRunPlayer>(), host.Packet.GetSingleton<ILevelScripts>());
        _map = new MapDriver(host, [new SelectTool(), brush]);
        _map.Session.Grid = _map.Session.Grid with { Snap = false };
    }

    private IRunPlayer Player => _map.Host.Packet.GetSingleton<IRunPlayer>();

    private LevelMotion Motion => _map.Document.Motion;

    public void Dispose()
    {
        _map.Dispose();
    }

    private void Load(string level)
    {
        var result = _map.Host.Editor.ExecuteJson(_map.Session, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", $"{level}.json")));
        Assert.True(result.Ok, result.Error?.Message);
        _map.Frame();
    }

    private StableId Id(string name)
    {
        return _map.Document.IdOf(Assert.Single(_map.Document.FindByName(name)));
    }

    [Fact]
    public void ACopyIsShownInItsPartsWhileItPlays_AndMovingThemSendsOnlyPlaces()
    {
        Load("doors");
        var scene = _map.Map.Scene;
        using var renderer = new MapRenderer(new ThemeTests.FakeGraphics().Factory, _map.Host.Packet.GetSingleton<IMaterialPalette>(), new Palette(new ThemeValues()));
        var palette = new Palette(new ThemeValues());
        void Show()
        {
            scene.Update(_map.Document);
            renderer.Update(scene, palette, [], [], StableId.None);
        }

        Show();
        var (atRest, solid) = (scene.Objects.Count, renderer.Geometry.SolidBounds);
        _runner.RunTo(_map.Document, 3);
        Show();
        Assert.Equal(12, scene.Things.Count); // Three doors of four parts.
        Assert.True(Motion.IsCovered(Assert.Single(_map.Document.FindByName("door-calm"))));
        var uploads = renderer.Geometry.Uploads;
        var moves = renderer.Geometry.Moves;
        for (var i = 1; i <= 60; i++)
        {
            _runner.RunTo(_map.Document, 3 + i / 60.0);
            Show();
        }

        Assert.Equal(uploads, renderer.Geometry.Uploads);
        Assert.True(renderer.Geometry.Moves > moves);
        _runner.Stop(_map.Document);
        Show();
        Assert.Empty(scene.Things);
        Assert.Equal((atRest, solid), (scene.Objects.Count, renderer.Geometry.SolidBounds));
    }

    [Fact]
    public void AClickOnAMovingPartSelectsItsCopy()
    {
        Load("doors");
        var door = Assert.Single(_map.Document.FindByName("door-calm"));
        for (var i = 1; i < 40 && !Motion.IsCovered(door); i++)
        {
            _runner.RunTo(_map.Document, i * 0.1);
        }

        _map.Frame();
        // Its leaf, from the front. It has just begun to open.
        _map.Click(LevelView.Front, new(0.4f, 1, 0));
        Assert.Equal(["door-calm"], _map.Selected());
        Assert.NotEqual(StableId.None, Id("door-calm"));
    }

    [Fact]
    public void ALampThatASwitchTurnsOn_Lights()
    {
        Load("lamps");
        var lights = _map.Host.Packet.GetSingleton<ILevelLights>();
        Assert.Empty(lights.Of(_map.Document).Lamps);
        _runner.RunTo(_map.Document, 1.9);
        Assert.Equal(2, lights.Of(_map.Document).Lamps.Count);
        _runner.Stop(_map.Document);
        Assert.Empty(lights.Of(_map.Document).Lamps);
    }

    private void HoldPlant()
    {
        Load("meadow");
        _map.Press(Key.P);
        _map.Map.State.Brush = new Brush("scripts/plant.script", StrokeKind.Point, 1) { Width = 2 };
        _map.MoveTo(LevelView.Top, new(-3, 0, 1));
        _map.Input.Press(MouseButton.Left);
        _map.Frame();
    }

    private int Flowers => _map.Document.Objects().Count(entity => _map.Document.KindOf(entity) == LevelObjectKind.Copy) - 1;

    [Fact]
    public void AScriptIsHeldAsABrush_AndAStrokeIsOneUndoStep()
    {
        HoldPlant();
        var steps = _map.Session.History.Undo.Count;
        var x = -3f;
        Patient.Until(() =>
        {
            x = x > 3 ? -3 : x + 0.1f;
            _map.MoveTo(LevelView.Top, new(x, 0, 1));
            return Player.GetAll(_map.Document).All(run => run.HasEnded || run.Made > 5);
        });
        Assert.False(Assert.Single(Player.GetAll(_map.Document)).HasEnded);
        _map.Input.Release(MouseButton.Left);
        _map.Frame();
        Patient.Until(() => _map.Session.History.Undo.Count > steps, () => _map.Frame());
        Assert.Equal(steps + 1, _map.Session.History.Undo.Count);
        Assert.True(Flowers > 5);
        Assert.True(_map.Host.Editor.Undo(_map.Session).Ok);
        Assert.Equal(0, Flowers);
    }

    [Fact]
    public void EscapeTakesBackWhatIsHeld()
    {
        HoldPlant();
        _map.Frame(5);
        _map.Press(Key.Escape);
        _map.Frame(5);
        Assert.Equal(0, Flowers);
        Assert.All(Player.GetAll(_map.Document), run => Assert.True(run.HasEnded));
    }

    [Fact]
    public void InALevelThatPlays_TheBrushIsOneOfItsScripts_AndStopTakesItBack()
    {
        Load("meadow");
        // A level only plays when something in it does something.
        Assert.True(_map.Host.Editor.ExecuteJson(_map.Session, """[{"op":"create_box","name":"ada","min":[4,0,4],"max":[5,1,5]},{"op":"add_script","script":"walk","objects":["ada"]}]""").Ok);
        _runner.RunTo(_map.Document, 0.1);
        _map.Press(Key.P);
        _map.Map.State.Brush = new Brush("scripts/plant.script", StrokeKind.Point, 1) { Width = 2 };
        var steps = _map.Session.History.Undo.Count;
        _map.MoveTo(LevelView.Top, new(-3, 0, 1));
        _map.Input.Press(MouseButton.Left);
        for (var i = 1; i < 40; i++)
        {
            _map.MoveTo(LevelView.Top, new(-3 + i * 0.1f, 0, 1));
            _runner.RunTo(_map.Document, 0.1 + i * 0.05);
        }

        _map.Input.Release(MouseButton.Left);
        _map.Frame();
        Assert.True(Motion.Things.Count > 3);
        Assert.Equal((0, steps), (Flowers, _map.Session.History.Undo.Count));
        _runner.Stop(_map.Document);
        Assert.Empty(Motion.Things);
    }
}
