//
// GroundInLevelTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>What everything that works with levels does when there is a surface in one: operations, questions, checks and files.</summary>
public sealed class GroundInLevelTests : IDisposable
{
    private readonly ScriptHost _host = new();

    public GroundInLevelTests()
    {
        _host.Do("""{"op":"set_grid","grid":"ground","size":[60,1,60],"at":[-30,0,-30]}""");
        _host.Do("""{"op":"set_value","value":"Height","grid":"ground","default":1}""");
        _host.Do("""{"op":"create_surface","name":"land","value":"Height"}""");
        _host.Do("""{"op":"create_box","name":"stone","min":[0,1,0],"max":[1,2,1]}""");
    }

    private LevelDocument Level => _host.Level;

    private Entity Land => Assert.Single(Level.FindByName("land"));

    private ILevelQueries Queries => _host.Packet.GetSingleton<ILevelQueries>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private EditResult Try(string json)
    {
        return _host.Editor.ExecuteJson(_host.Session, json);
    }

    [Theory]
    [InlineData("""{"op":"translate","objects":["land"],"by":[2,1,0]}""", "not_movable")]
    [InlineData("""{"op":"rotate","objects":["land"],"axis":"y","degrees":90}""", "not_movable")]
    [InlineData("""{"op":"scale","objects":["land"],"factor":[2,2,2]}""", "not_movable")]
    [InlineData("""{"op":"snap_to_grid","objects":["land"]}""", "not_movable")]
    [InlineData("""{"op":"make_prefab","objects":["land","stone"],"prefab":"a"}""", "not_groupable")]
    [InlineData("""{"op":"set_loose","objects":["land"]}""", "cannot_fall")]
    [InlineData("""{"op":"remove_value","value":"Height"}""", "in_use")]
    public void WhatASurfaceCannotDo_IsSaid_AndChangesNothing(string request, string code)
    {
        var before = _host.State();
        var result = Try(request);
        Assert.False(result.Ok);
        Assert.Equal(code, result.Error!.Code);
        Assert.Equal(before, _host.State());
    }

    [Fact]
    public void AmongOtherThings_ItStays_AndThatIsSaid()
    {
        var result = Try("""{"op":"translate","objects":["land","stone"],"by":[2,0,0]}""");
        Assert.True(result.Ok);
        Assert.Contains("land stayed", Assert.Single(result.Warnings));
        Assert.Equal(2, Level.BoundsOf(Assert.Single(Level.FindByName("stone")))!.Value.Min.X);
    }

    [Fact]
    public void ItCanHaveAMaterialAndAClass()
    {
        _host.Do("""{"op":"set_material","objects":["land","stone"],"material":"grass"}""");
        Assert.Equal("grass", Level.Registry.Get<HeightSurface>(Land).Material);
        Assert.Equal(["grass"], Queries.Describe(Level, Assert.Single(Level.FindByName("stone"))).Materials);
        _host.Do("""{"op":"set_material","objects":["land"],"material":"snow"}""");
        _host.Do("""{"op":"set_entity","objects":["land"],"class":"field"}""");
        Assert.Equal(LevelObjectKind.Surface, Level.KindOf(Land));
        var info = Queries.Describe(Level, Land);
        Assert.Equal(("field", "Height"), (info.Class, info.Height));
        Assert.Equal(["snow"], info.Materials);
        _host.Do("""{"op":"set_entity","objects":["land"],"class":""}""");
        Assert.Null(Queries.Describe(Level, Land).Class);
    }

    [Fact]
    public void AStroke_IsAChangeOfTheSurface_NotOfItsTiles()
    {
        var result = Try("""{"op":"shape_surface","surface":"land","how":"raise","points":[[10,0,10]],"size":12,"strength":4}""");
        Assert.True(result.Ok);
        Assert.Equal("land", Assert.Single(result.Changed).Name);
        Assert.Empty(result.Created);
        result = Try("""{"op":"clear_shaping","surface":"land"}""");
        Assert.True(result.Ok, result.Error?.Message);
        Assert.Equal("land", Assert.Single(result.Changed).Name);
        Assert.Empty(result.Deleted);
    }

    [Fact]
    public void RaysAndBoxes_MeetItsForm_NotTheBoxAroundIt()
    {
        _host.Do("""{"op":"shape_surface","surface":"land","how":"raise","points":[[10,0,10]],"size":12,"strength":4}""");
        var top = Level.Values.SurfaceOf(Land)!.Under(new Vector3(10, 0, 10))!.Value.Position.Y;
        var hit = Queries.Raycast(Level, new Vector3(10, 20, 10), new Vector3(0, -2, 0))[0];
        Assert.Equal(("land", LevelDirection.Up), (hit.Name, hit.Side));
        Assert.Equal(20 - top, hit.Distance, 1e-3);
        Assert.Equal("stone", Queries.Raycast(Level, new Vector3(0.5f, 20, 0.5f), new Vector3(0, -1, 0))[0].Name);
        Assert.Empty(Queries.Raycast(Level, new Vector3(10, 20, 10), new Vector3(0, -1, 0), 10));

        Assert.True(IsIn(new Vector3(9, 4, 9), new Vector3(11, 5, 11)));
        Assert.False(IsIn(new Vector3(-20, 4, -20), new Vector3(-18, 5, -18))); // In the box around it, but over it.
        Assert.False(IsIn(new Vector3(-20, -5, -20), new Vector3(-18, 0.5f, -18)));
        Assert.True(IsIn(new Vector3(-40, 0, -40), new Vector3(-29, 1.5f, -29)));

        bool IsIn(Vector3 min, Vector3 max)
        {
            return Queries.InBox(Level, new LevelBounds(min, max)).Contains(Land);
        }
    }

    [Fact]
    public void WhatStandsOnAHill_DoesNotFloat()
    {
        _host.Do("""{"op":"shape_surface","surface":"land","how":"raise","points":[[10,0,10]],"size":12,"strength":4}""");
        _host.Do("""{"op":"create_box","name":"hut","min":[9.5,4,9.5],"max":[10.5,6,10.5]}""");
        _host.Do("""{"op":"create_box","name":"kite","min":[-10,4,-10],"max":[-9,6,-9]}""");
        var findings = _host.Packet.GetSingleton<ILevelChecker>().Check(Level, ["floating"]).Findings;
        Assert.Equal(["kite"], Assert.Single(findings).Objects);
    }

    [Fact]
    public void InAFile_ItIsAMesh_AsHighAsInTheLevel()
    {
        _host.Do("""{"op":"shape_surface","surface":"land","how":"raise","points":[[10,0,10]],"size":12,"strength":4}""");
        _host.Do("""{"op":"set_material","objects":["land"],"material":"grass"}""");
        var export = _host.Packet.GetSingleton<ILevelExport>();
        var node = Assert.Single(export.BuildScene(Level).Nodes, node => node.Name == "land");
        Assert.Equal(61 * 61 * 2, node.Mesh!.Polygons.Count);
        var form = Level.Values.SurfaceOf(Land)!;
        Assert.All(node.Mesh.Polygons, polygon =>
        {
            Assert.Equal("grass", polygon.Material);
            Assert.True(polygon.Normal.Y > 0);
            var middle = (polygon.Corners[0].Position + polygon.Corners[1].Position + polygon.Corners[2].Position) / 3;
            Assert.Equal(form.Under(middle)!.Value.Position.Y, middle.Y, 1e-3f);
        });
        Assert.All(export.GetFormats(), format => Assert.NotEmpty(export.Export(Level, format.Name).Files));
    }

    [Fact]
    public void AScriptCanBeOnIt()
    {
        _host.Write("scripts/sink.script", """
            {"fluint_script":1,"beat":0.1,"grid":{"name":"ground"}}
            {"variable":"Height","type":"number","per":"cell","of":"level"}
            {"name":"cells","box":"every-cell","then":"lower"}
            {"name":"lower","box":"increase:Height","set":{"by":-0.1}}
            """);
        _host.Do("""{"op":"add_script","script":"sink","objects":["land"]}""");
        var clock = _host.Packet.GetSingleton<ILevelRunner>();
        clock.RunTo(Level, 1);
        Assert.Null(Level.Motion.Message);
        Assert.InRange(Level.Values.SurfaceOf(Land)!.Under(Vector3.Zero)!.Value.Position.Y, -0.2f, 0.2f);
        clock.Stop(Level);
        Assert.Equal(1, Level.Values.SurfaceOf(Land)!.Under(Vector3.Zero)!.Value.Position.Y);
    }
}
