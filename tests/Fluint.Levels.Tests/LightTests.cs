//
// LightTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Mathematics;
using SharpGLTF.Schema2;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>The sun and the lamps of a level.</summary>
public sealed class LightTests : IDisposable
{
    private readonly Level _level = new();

    private LevelLighting Light => _level.Host.Packet.GetSingleton<ILevelLights>().Of(_level.Document);

    public void Dispose()
    {
        _level.Dispose();
    }

    [Fact]
    public void ASkyAndMistAreInALevelOnlyWhenSomebodyPutsThemThere()
    {
        Assert.Equal((null, null), (Light.Sky, Light.Mist));
        _level.Do("""{"op": "create_entity", "name": "sky", "class": "sky", "position": [0,9,0], "properties": {"haze": 3}}""");
        _level.Do("""{"op": "create_entity", "name": "mist", "class": "mist", "position": [0,2,0], "properties": {"distance": 39.12, "color": "#ff0000"}}""");
        Assert.Equal((1f, 3f), (Light.Sky!.Strength, Light.Sky.Haze));
        Assert.False(Light.HasOwnSun); // It is lit by the usual one.
        var mist = Light.Mist!.Value;
        Assert.Equal((0.1, 2f, 6f, Vector3.UnitX), (Math.Round(mist.Thick, 4), mist.Bottom, mist.Height, mist.Color));
        _level.Do("""{"op": "delete", "objects": ["sky", "mist"]}""");
        Assert.Equal((null, null), (Light.Sky, Light.Mist));
    }

    [Fact]
    public void ALevelWithoutASunHasAWhiteOne()
    {
        _level.Do("""{"op": "create_box", "name": "box", "min": [0,0,0], "max": [1,1,1]}""");
        Assert.Equal((false, 0), (Light.HasOwnSun, Light.Lamps.Count));
        Assert.Equal(Vector3.One, Light.Sun.Color); // No colour of our own.
        Assert.InRange(Light.Sun.Towards.Length(), 0.999f, 1.001f);
        Assert.True(Light.Sun.Towards.Y > 0.5f);
    }

    [Fact]
    public void ASunShinesWhereItLooksAndIsAnObjectLikeAnyOther()
    {
        _level.Do("""{"op": "create_entity", "name": "sun", "class": "sun", "position": [0,5,0], "rotation": [-90,0,0], "properties": {"intensity": 2, "color": "#ff0000"}}""");
        Assert.True(Light.HasOwnSun);
        Assert.InRange(Vector3.Distance(Light.Sun.Towards, Vector3.UnitY), 0, 1e-5f);
        Assert.Equal(new Vector3(2, 0, 0), Light.Sun.Color);

        _level.Do("""{"op": "rotate", "objects": ["sun"], "axis": "x", "degrees": 90}""");
        Assert.InRange(Vector3.Distance(Light.Sun.Towards, Vector3.UnitZ), 0, 1e-5f);
        _level.Host.Editor.Undo(_level.Session);
        Assert.InRange(Vector3.Distance(Light.Sun.Towards, Vector3.UnitY), 0, 1e-5f);

        // The oldest counts, and one that is hidden does not.
        _level.Do("""{"op": "create_entity", "name": "second", "class": "sun", "position": [0,5,0]}""");
        Assert.Equal(new Vector3(2, 0, 0), Light.Sun.Color);
        _level.Do("""{"op": "delete", "objects": ["sun"]}""");
        Assert.Equal((true, Vector3.One), (Light.HasOwnSun, Light.Sun.Color));
    }

    [Fact]
    public void LampsAreReadAsTheyWereAlwaysWritten()
    {
        _level.Do("""{"op": "create_entity", "name": "a", "class": "light", "position": [1,2,3], "properties": {"intensity": 5, "color": [1, 0, 0]}}""");
        _level.Do("""{"op": "create_entity", "name": "b", "class": "light", "position": [4,5,6], "properties": {"intensity": "strong", "color": 7}}""");
        Assert.Equal([new LevelLamp(new Vector3(1, 2, 3), new Vector3(5, 0, 0)), new LevelLamp(new Vector3(4, 5, 6), Vector3.One)], Light.Lamps);
        Assert.False(Light.HasOwnSun);
    }

    [Fact]
    public void GltfHasTheLights()
    {
        _level.Do("""{"op": "create_entity", "name": "sun", "class": "sun", "position": [0,5,0], "rotation": [-90,0,0], "properties": {"intensity": 2}}""");
        _level.Do("""{"op": "create_entity", "name": "lamp", "class": "light", "position": [1,2,3], "properties": {"intensity": 5, "color": "#ff0000"}}""");
        var folder = Directory.CreateTempSubdirectory("fluint-lights-").FullName;
        var file = Path.Combine(folder, "level.glb");
        File.WriteAllBytes(file, _level.Host.Export.Export(_level.Document, "glb").Files[0].Content);
        var model = ModelRoot.Load(file);
        Directory.Delete(folder, true);

        var sun = model.LogicalNodes.Single(node => node.Name == "sun").PunctualLight;
        Assert.Equal((PunctualLightType.Directional, 2 * MathF.PI), (sun.LightType, sun.Intensity));
        var lamp = model.LogicalNodes.Single(node => node.Name == "lamp").PunctualLight;
        Assert.Equal((PunctualLightType.Point, new System.Numerics.Vector3(1, 0, 0)), (lamp.LightType, lamp.Color));
    }
}
