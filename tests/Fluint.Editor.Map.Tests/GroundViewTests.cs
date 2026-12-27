//
// GroundViewTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Tools;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Levels.Tests;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>A ground in the views: what is sent to the graphics card, what is under the mouse, and shaping it by hand.</summary>
[Collection("ImGui")]
public sealed class GroundViewTests : IDisposable
{
    private readonly MapDriver _map;
    private readonly MapRenderer _renderer;
    private readonly List<string> _shaders = [];

    public GroundViewTests()
    {
        var lab = new TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        var host = lab.Packet;
        _map = new MapDriver(lab, [new SelectTool(), new ElementTool(), new SculptTool()]);
        var graphics = LookTests.Compiler.Around(new ThemeTests.FakeGraphics().Factory, text =>
        {
            if (text.Contains("script_surface("))
            {
                _shaders.Add(text);
            }
        });
        _renderer = new MapRenderer(graphics, host.GetSingleton<IMaterialPalette>(), new Palette(new ThemeValues()), host.GetSingleton<IMaterialImages>(), host.GetSingleton<IMaterials>(),
            scripts: host.GetSingleton<IMaterialScripts>());
        Do("""{"op":"create_ground","name":"land","size":[200,100]}"""); // 4 x 2 tiles.
    }

    private HeightField Land => _map.Document.GroundOf(_map.Document.FindByName("land").Single())!;

    public void Dispose()
    {
        _renderer.Dispose();
        _map.Dispose();
    }

    private void Do(string json)
    {
        var result = _map.Host.Editor.ExecuteJson(_map.Session, json);
        Assert.True(result.Ok, result.Error?.Message);
    }

    private float HeightAt(float x, float z)
    {
        return Land.Under(new Vector3(x, 0, z))!.Value.Position.Y;
    }

    private int Sent(int frames = 1)
    {
        var before = _renderer.Geometry.Grounds.Tiles;
        for (var i = 0; i < frames; i++)
        {
            _map.Frame();
            _renderer.Update(_map.Map.Scene, new Palette(new ThemeValues()), [], [], StableId.None);
            _renderer.Draw(_map.Map.ViewOf(LevelView.Perspective.Id())!, new Vector2(1, 1), 1);
        }

        return _renderer.Geometry.Grounds.Tiles - before;
    }

    [Fact]
    public void OnlyTilesThatHaveChangedAreSent()
    {
        Assert.Equal(8, Sent());
        Assert.Equal(0, Sent(5));
        Do("""{"op":"shape_ground","ground":"land","how":"raise","points":[[-70,0,-20]],"size":10,"strength":3}"""); // In the middle of the first one.
        Assert.Equal(1, Sent(3));
        Do("""{"op":"create_box","min":[0,5,0],"max":[1,6,1]}""");
        Assert.Equal(0, Sent(3));
        Assert.True(_map.Host.Editor.Undo(_map.Session).Ok);
        Assert.True(_map.Host.Editor.Undo(_map.Session).Ok);
        Assert.Equal(1, Sent(3));
        Do("""{"op":"shape_ground","ground":"land","how":"raise","points":[[-36.5,0,-20]],"size":4,"strength":3}"""); // Over the border of two.
        Assert.Equal(2, Sent(3));
    }

    [Fact]
    public void AMaterialWithAScriptLiesOnIt()
    {
        _map.Host.Project.Write("materials/mud.script", Encoding.UTF8.GetBytes("""
            {"fluint_script":1}
            {"name":"here","box":"point"}
            {"name":"spots","box":"noise","from":{"at":"here.at"}}
            {"name":"surface","box":"surface","from":{"roughness":"spots"}}

            """));
        Sent(2);
        Assert.Empty(_shaders);
        Do("""{"op":"set_material","objects":["land"],"material":"mud"}""");
        Patient.Until(() => _renderer.LookPipelines.ScriptCount == 1, () => Sent(), () => $"{_shaders.Count} shaders {_map.Map.Message.Text}");
        Sent(2);
        Assert.Single(_shaders);
        Assert.Equal(0, Sent(3));
    }

    [Fact]
    public void ItIsOneObject_AndCanBeClicked()
    {
        Do("""{"op":"shape_ground","ground":"land","how":"raise","points":[[0,0,0]],"size":10,"strength":3}""");
        _map.Frame();
        var item = Assert.Single(_map.Map.Scene.Objects);
        Assert.Equal((LevelObjectKind.Ground, "land"), (item.Kind, item.Name));
        _map.Click(LevelView.Perspective, new Vector3(0, HeightAt(0, 0), 0));
        Assert.Equal(["land"], _map.Selected());
    }

    [Fact]
    public void WithTheToolSculpt_ItRisesWhileTheButtonIsHeld_AndThatIsOneStep()
    {
        _map.Map.State.Tool = "sculpt";
        _map.Frame();
        Assert.Equal("sculpt", _map.Map.ActiveTool!.Id);
        var steps = _map.Session.History.Undo.Count;
        Hold(60);
        var high = HeightAt(0, 0);
        Assert.InRange(high, 2, 3.5f); // 3 metres per second.
        Assert.Equal(steps + 1, _map.Session.History.Undo.Count);
        Assert.Equal(0, HeightAt(30, 30));

        Hold(30, Key.LeftShift);
        Assert.InRange(HeightAt(0, 0), high - 2, high - 1);
        Assert.True(_map.Host.Editor.Undo(_map.Session).Ok);
        Assert.Equal(high, HeightAt(0, 0));
        Assert.True(_map.Host.Editor.Undo(_map.Session).Ok);
        Assert.Equal(0, HeightAt(0, 0));
    }

    [Fact]
    public void Esc_GivesTheStrokeUp()
    {
        _map.Map.State.Tool = "sculpt";
        _map.MoveTo(LevelView.Top, Vector3.Zero);
        var steps = _map.Session.History.Undo.Count;
        _map.Input.Press(MouseButton.Left);
        _map.Frame(20);
        Assert.True(HeightAt(0, 0) > 0.5f);
        _map.Press(Key.Escape);
        Assert.Equal(0, HeightAt(0, 0));
        _map.Input.Release(MouseButton.Left);
        _map.Frame(2);
        Assert.Equal((steps, 0), (_map.Session.History.Undo.Count, HeightAt(0, 0)));
        Assert.Null(_map.Session.History.Transaction);
    }

    [Fact]
    public void ScrollingMakesTheHandWider_AndTheViewStays()
    {
        _map.Map.State.Tool = "sculpt";
        _map.MoveTo(LevelView.Top, Vector3.Zero);
        var camera = _map.Session.Cameras[LevelView.Top.Id()];
        _map.Wheel(3);
        _map.Frame();
        Assert.Equal(camera, _map.Session.Cameras[LevelView.Top.Id()]);
        Assert.Contains("10.65 m", _map.Map.ActiveTool!.Hint(_map.Map));
    }

    [Fact]
    public void OnTheWheelAreItsWays_AndHowWideAndStrongItIs()
    {
        _map.Map.State.Tool = "sculpt";
        _map.MoveTo(LevelView.Top, Vector3.Zero);
        foreach (var letters in (Key[][])[[Key.S], [Key.W, Key.D6], [Key.T, Key.D1]])
        {
            _map.Map.Typed(letters).Run!();
            _map.Frame();
            Assert.True(_map.Map.Typed(letters).IsSet);
        }

        Assert.Contains("size 16 m", _map.Map.ActiveTool!.Hint(_map.Map));
        _map.Map.Typed(Key.Z).Run!();
        _map.Frame();
        Assert.Equal(SelectTool.ToolId, _map.Map.ActiveTool!.Id);
    }

    private void Hold(int frames, params Key[] keys)
    {
        _map.MoveTo(LevelView.Top, Vector3.Zero);
        foreach (var key in keys)
        {
            _map.Input.Press(key);
        }

        _map.Input.Press(MouseButton.Left);
        _map.Frame(frames);
        _map.Input.Release(MouseButton.Left);
        _map.Frame();
        foreach (var key in keys)
        {
            _map.Input.Release(key);
        }

        _map.Frame();
    }
}
