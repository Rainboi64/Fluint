//
// SurfaceViewTests.cs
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
public sealed class SurfaceViewTests : IDisposable
{
    private readonly MapDriver _map;
    private readonly MapRenderer _renderer;
    private readonly List<string> _shaders = [];

    public SurfaceViewTests()
    {
        var lab = new TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        var host = lab.Packet;
        _map = new MapDriver(lab, [new SelectTool(), new ElementTool(), .. host.GetInstances().OfType<IMapTool>()]);
        var graphics = LookTests.Compiler.Around(new ThemeTests.FakeGraphics().Factory, text =>
        {
            if (text.Contains("script_surface("))
            {
                _shaders.Add(text);
            }
        });
        _renderer = new MapRenderer(graphics, host.GetSingleton<IMaterialPalette>(), new Palette(new ThemeValues()), host.GetSingleton<IMaterialImages>(), host.GetSingleton<IMaterials>(),
            scripts: host.GetSingleton<IMaterialScripts>());
        Do("""{"op":"set_grid","grid":"ground","size":[200,1,100],"at":[-100,0,-50]}"""); // 4 x 2 tiles.
        Do("""{"op":"set_value","value":"Height","grid":"ground","default":0}""");
        Do("""{"op":"set_value","value":"Wet","grid":"ground","default":0}""");
        Do("""{"op":"create_surface","name":"land","value":"Height"}""");
    }

    private HeightField Land => _map.Document.Values.SurfaceOf(_map.Document.FindByName("land").Single())!;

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
        var before = _renderer.Geometry.Surfaces.Tiles;
        for (var i = 0; i < frames; i++)
        {
            _map.Frame();
            _renderer.Update(_map.Map.Scene, new Palette(new ThemeValues()), [], [], StableId.None);
            _renderer.Draw(_map.Map.ViewOf(LevelView.Perspective.Id())!, new Vector2(1, 1), 1);
        }

        return _renderer.Geometry.Surfaces.Tiles - before;
    }

    [Fact]
    public void OnlyTilesThatHaveChangedAreSent()
    {
        Assert.Equal(8, Sent());
        Assert.Equal(0, Sent(5));
        Do("""{"op":"shape_surface","surface":"land","how":"raise","points":[[-70,0,-20]],"size":10,"strength":3}"""); // In the middle of the first one.
        Assert.Equal(1, Sent(3));
        Do("""{"op":"create_box","min":[0,5,0],"max":[1,6,1]}""");
        Assert.Equal(0, Sent(3));
        Assert.True(_map.Host.Editor.Undo(_map.Session).Ok);
        Assert.True(_map.Host.Editor.Undo(_map.Session).Ok);
        Assert.Equal(1, Sent(3));
        Do("""{"op":"shape_surface","surface":"land","how":"raise","points":[[-36.5,0,-20]],"size":4,"strength":3}"""); // Over the border of two.
        Assert.Equal(2, Sent(3));
    }

    [Fact]
    public void AMaterialThatReadsAValue_GetsItForEveryCell()
    {
        _map.Host.Project.Write("materials/mud.script", Encoding.UTF8.GetBytes("""
            {"fluint_script":1,"grid":{"name":"ground"}}
            {"variable":"Wet","type":"number","per":"cell","of":"level"}
            {"name":"wet","box":"get:Wet"}
            {"name":"surface","box":"surface","from":{"roughness":"wet"}}

            """));
        Do("""{"op":"set_material","objects":["land"],"material":"mud"}""");
        Patient.Until(() => _renderer.LookPipelines.ScriptCount == 1, () => Sent(), () => $"{_shaders.Count} shaders {_map.Map.Message.Text}");
        Sent(2);
        Assert.Single(_shaders);
        Assert.Equal(0, Sent(3));

        // The height is as before, but the look is not.
        _map.Document.Values.FieldOf("Wet")!.Cells.SetValue(1f, 0);
        _map.Document.Values.FieldOf("Wet")!.Changed(0);
        Assert.Equal(1, Sent());
    }

    [Fact]
    public void ItIsOneObject_AndCanBeClicked()
    {
        Do("""{"op":"shape_surface","surface":"land","how":"raise","points":[[0,0,0]],"size":10,"strength":3}""");
        _map.Frame();
        var item = Assert.Single(_map.Map.Scene.Objects);
        Assert.Equal((LevelObjectKind.Surface, "land"), (item.Kind, item.Name));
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

/// <summary>Who does what with a shared value, in the panel "Details".</summary>
[Collection("ImGui")]
public sealed class SharedValueDetailsTests : IDisposable
{
    private const string Details = "map.details";

    private readonly WindowLab _lab = new();

    public SharedValueDetailsTests()
    {
        Write("rain", """
            {"fluint_script":1,"beat":0.1,"grid":{"name":"ground","size":[20,1,20]}}
            {"variable":"Water","type":"number","per":"cell","of":"level"}
            {"name":"cells","box":"every-cell","then":"more"}
            {"name":"more","box":"increase:Water","set":{"by":1}}
            """);
        Write("thirst", """
            {"fluint_script":1,"beat":0.1,"grid":{"name":"ground","size":[20,1,20]}}
            {"variable":"Water","type":"number","per":"cell","of":"level"}
            {"variable":"Seen","type":"number"}
            {"name":"beat","box":"beat","then":"look"}
            {"name":"place","box":"cell-at","set":{"at":[1,0,1]}}
            {"name":"water","box":"get:Water","from":{"cell":"place"}}
            {"name":"look","box":"set:Seen","from":{"to":"water"}}
            """);
        for (var i = 0; i < 3; i++)
        {
            Do($$"""{"op":"create_box","name":"plant {{i}}","min":[{{i * 2}},0,0],"max":[{{i * 2 + 1}},1,1]}""");
        }

        Do("""{"op":"create_box","name":"cloud","min":[0,5,0],"max":[4,6,4]}""");
        Do("""{"op":"create_box","name":"stone","min":[9,0,9],"max":[10,1,10]}""");
        Do("""{"op":"add_script","script":"rain","objects":["cloud"]}""");
        Do("""{"op":"add_script","script":"thirst","objects":["plant 0","plant 1","plant 2"]}""");
        _lab.Frame(3);
    }

    public void Dispose()
    {
        _lab.Dispose();
    }

    private void Write(string name, string text)
    {
        _lab.Project.Write($"scripts/{name}.script", Encoding.UTF8.GetBytes(text));
    }

    private void Do(string json)
    {
        var result = _lab.Map.Editor.ExecuteJson(_lab.Map.Session, json);
        Assert.True(result.Ok, result.Error?.Message);
    }

    private string Shown()
    {
        _lab.Frame(3);
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));
        return string.Join('\n', _lab.Panels.Read(Details).Controls.Select(control => $"{control.Label} {control.Value}"));
    }

    private void Select(string name)
    {
        _lab.Map.Session.Selection = LevelSelection.Of(_lab.Map.Document.IdOf(_lab.Map.Document.FindByName(name).Single()));
    }

    [Fact]
    public void WithNothingSelected_AllValuesAreThere_WithEverybodyWhoHasToDoWithThem()
    {
        _lab.Map.Session.Selection = LevelSelection.Empty;
        var text = Shown();
        Assert.Contains("Water", text);
        Assert.Contains("rain", text);
        Assert.Contains("adds to it", text);
        Assert.Contains("on 3 objects", text);

        _lab.Panels.Press(Details, "value.Water.1.on");
        _lab.Frame(2);
        Assert.True(_lab.Map.Document.Registry.TryGetEntity(Assert.Single(_lab.Map.Session.Selection.Objects), out var selected));
        Assert.Equal("cloud", _lab.Map.Document.NameOf(selected));
    }

    [Fact]
    public void AnObjectShowsWhomItMeets_AndOneWithoutScriptsNothing()
    {
        Select("plant 1");
        var text = Shown();
        Assert.Contains("reads it", text);
        Assert.Contains("cloud", text);
        Select("stone");
        Assert.DoesNotContain("reads it", Shown());
    }
}
