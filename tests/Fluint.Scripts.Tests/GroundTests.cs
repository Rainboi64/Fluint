//
// GroundTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>A surface over a flat grid: its form, what stands on it, and the boxes that ask for it.</summary>
public sealed class GroundTests : IDisposable
{
    private readonly ScriptHost _host = new();

    private LevelDocument Level => _host.Level;

    private ILevelRunner Clock => _host.Packet.GetSingleton<ILevelRunner>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private static HeightField Hills(int east = 23, int south = 17, float cell = 0.75f)
    {
        var info = new CellGridInfo(east, 1, south, new Vector3(-5, 2, 3), cell, false, []);
        var cells = new float[info.CellCount];
        for (var i = 0; i < cells.Length; i++)
        {
            var (x, _, z) = info.CoordinatesOf(i);
            cells[i] = 2 * MathF.Sin(x * 0.7f) * MathF.Cos(z * 0.5f) + 0.1f * x;
        }

        return new HeightField(new LevelField("Height", info, cells));
    }

    private static IEnumerable<Vector3> Points(int count, LevelBounds around)
    {
        var chance = new Random(4);
        for (var i = 0; i < count; i++)
        {
            yield return around.Min + new Vector3(chance.NextSingle(), chance.NextSingle(), chance.NextSingle()) * around.Size * 1.6f - around.Size * 0.3f;
        }
    }

    [Fact]
    public void TheNearestPlace_IsAsNearAsTheNearestOfAllTriangles()
    {
        var form = Hills();
        foreach (var point in Points(300, form.Bounds))
        {
            var best = float.MaxValue;
            for (var south = 0; south < form.South; south++)
            {
                for (var east = 0; east < form.East; east++)
                {
                    // Many places on each square are close enough to the nearest one.
                    for (var i = 0; i <= 8; i++)
                    {
                        for (var j = 0; j <= 8; j++)
                        {
                            var x = float.Lerp(form.XOf(east), form.XOf(east + 1), i / 8f);
                            var z = float.Lerp(form.ZOf(south), form.ZOf(south + 1), j / 8f);
                            best = Math.Min(best, (form.Under(new Vector3(x, 0, z))!.Value.Position - point).Length());
                        }
                    }
                }
            }

            var found = form.Nearest(point);
            Assert.InRange((found.Position - point).Length(), best - 0.1f, best + 1e-3f);
            Assert.Equal(form.Under(found.Position)!.Value.Position.Y, found.Position.Y, 1e-3f);
        }
    }

    [Fact]
    public void Along_FindsWhatFacesThatWay_AheadAndBehind()
    {
        var form = Hills();
        var up = new Vector3(0, 1, 0);
        var middle = form.Bounds.Center;
        foreach (var height in new[] { -20f, 20f })
        {
            var found = form.Find(middle with { Y = height }, up)!.Value;
            Assert.Equal(form.Under(middle)!.Value, found);
            Assert.Null(form.Find(middle with { Y = height }, -up)); // Nothing of it looks down.
            Assert.Null(form.Find(form.Bounds.Max + new Vector3(1, height, 1), up));
        }

        var along = Vector3.Normalize(new Vector3(0.3f, 1, 0.2f));
        foreach (var far in new[] { -9f, 9f })
        {
            var start = form.Under(middle)!.Value.Position + along * far;
            var found = form.Find(start, along)!.Value;
            Assert.True(Vector3.Dot(found.Direction, along) > 0);
            Assert.True(Vector3.Cross(found.Position - start, along).Length() < 1e-3f);
            Assert.Equal(form.Under(found.Position)!.Value.Position.Y, found.Position.Y, 1e-2f);
        }
    }

    [Fact]
    public void OnlyATileThatHasChanged_IsMeasuredAgain()
    {
        var info = new CellGridInfo(130, 1, 70, Vector3.Zero, 1, false, []);
        var cells = new float[info.CellCount];
        var form = new HeightField(new LevelField("Height", info, cells));
        Assert.Equal(6, form.Field.Tiles.Count);
        Assert.Equal((0, 0), (form.Bounds.Min.Y, form.Bounds.Max.Y));
        cells[0] = -4;
        cells[^1] = 9;
        form.Field.Changed(form.Field.TileOf(cells.Length - 1));
        Assert.Equal((0, 9), (form.Bounds.Min.Y, form.Bounds.Max.Y)); // Nobody has said that the first one is another.
        form.Field.Changed(0);
        Assert.Equal((-4, 9), (form.Bounds.Min.Y, form.Bounds.Max.Y));
        Assert.Equal((-4, 0), form.RangeOf(0));
    }

    private void Ground()
    {
        _host.Do("""{"op":"set_grid","grid":"ground","size":[60,1,60],"at":[-30,0,-30]}""");
        _host.Do("""{"op":"set_value","value":"Height","grid":"ground","default":1}""");
        _host.Do("""{"op":"create_surface","name":"land","value":"Height"}""");
        _host.Do("""{"op":"shape_surface","surface":"land","how":"raise","points":[[10,0,10]],"size":12,"strength":4}""");
    }

    [Fact]
    public void LivingThings_FindIt_AndGrowOnItAsItIsAtRest()
    {
        Ground();
        var surfaces = _host.Packet.GetSingleton<ISurfaces>();
        var land = Level.IdOf(Assert.Single(Level.FindByName("land")));
        var top = Level.Values.SurfaceOf(Assert.Single(Level.FindByName("land")))!.Under(new Vector3(10, 0, 10))!.Value.Position.Y;
        Assert.InRange(top, 4.5f, 5); // The top is where four cells meet, and none of them is raised by all of it.
        var before = surfaces.Of(Level, [land], Pose.Identity);
        Assert.Equal(top, before.Surface.Find(new Vector3(10, 20, 10), new Vector3(0, 1, 0))!.Value.Position.Y, 1e-3f);
        Assert.Equal(before.Fingerprint, surfaces.Of(Level, [land], Pose.Identity).Fingerprint);

        // Relative to something else, and turned.
        var frame = new Pose(new Vector3(10, top, 10), Pose.About(LevelAxis.Z, 90));
        var found = surfaces.Of(Level, [land], frame).Surface.Find(Vector3.Zero)!.Value;
        Assert.True(found.Position.Length() < 0.1f, $"{found.Position}");
        Assert.True(((Vector3)frame.DirectionToWorld(found.Direction).ToVector3()).Y > 0.95f);

        // It answers as it was, whatever happens to the level then.
        _host.Do("""{"op":"shape_surface","surface":"land","how":"raise","points":[[10,0,10]],"size":12,"strength":4}""");
        Assert.Equal(top, before.Surface.Find(new Vector3(10, 20, 10), new Vector3(0, 1, 0))!.Value.Position.Y, 1e-3f);
        var after = surfaces.Of(Level, [land], Pose.Identity);
        Assert.NotEqual(before.Fingerprint, after.Fingerprint);
        Assert.Equal(top + top - 1, after.Surface.Find(new Vector3(10, 20, 10), new Vector3(0, 1, 0))!.Value.Position.Y, 1e-2f);
    }

    [Fact]
    public void Boxes_FindTheGround_AsItIsNow()
    {
        Ground();
        _host.Do("""{"op":"create_box","name":"stone","min":[-0.5,30,-0.5],"max":[0.5,31,0.5]}""");
        _host.Write("scripts/find.script", """
            {"fluint_script":1,"beat":0.1,"grid":{"name":"ground"}}
            {"variable":"Height","type":"number","per":"cell","of":"level"}
            {"variable":"Below","type":"number","of":"level"}
            {"variable":"Slope","type":"number","of":"level"}
            {"variable":"There","type":"truth","of":"level"}
            {"variable":"Highest","type":"place","of":"level"}
            {"variable":"Most","type":"number","of":"level"}
            {"name":"beat","box":"beat","then":"a"}
            {"name":"there","box":"place","set":{"east":10,"up":300,"south":12.5}}
            {"name":"ground","box":"ground-below","from":{"at":"there"}}
            {"name":"parts","box":"parts-of-place","from":{"place":"ground.place"}}
            {"name":"outside","box":"ground-below","set":{"at":[90,0,0]}}
            {"name":"cell","box":"cell-at","from":{"at":"there"}}
            {"name":"beside","box":"cell-beside-with","from":{"cell":"cell"},"set":{"of":"Height","most":true}}
            {"name":"a","box":"set:Below","from":{"to":"parts.up"},"then":"b"}
            {"name":"b","box":"set:There","from":{"to":"outside.exists"},"then":"c"}
            {"name":"c","box":"set:Highest","from":{"to":"beside.cell"},"then":"d"}
            {"name":"d","box":"set:Most","from":{"to":"beside.number"},"then":"e"}
            {"name":"e","box":"set:Slope","from":{"to":"ground.slope"},"then":"lower"}
            {"name":"lower","box":"increase:Height","from":{"cell":"cell"},"set":{"by":-1}}
            """);
        _host.Do("""{"op":"add_script","script":"find","objects":["stone"]}""");
        Clock.RunTo(Level, 0.15);
        var rest = new HeightField(Level.Values.AtRest("Height")!);
        var place = new Vector3(10, 0, 12.5f);
        Assert.Equal(rest.Under(place)!.Value.Position.Y, LevelValues.NumberOf(Level.Values.ValueOf("Below")), 3);
        Assert.InRange(LevelValues.NumberOf(Level.Values.ValueOf("Slope")), 20, 60);
        Assert.Equal("false", Level.Values.ValueOf("There"));

        // The top of the hill is to the north of it, and the first of two that are as high counts.
        var top = System.Text.Json.JsonDocument.Parse(Level.Values.ValueOf("Highest")!).RootElement;
        Assert.Equal((9.5, 11.5), (top[0].GetDouble(), top[2].GetDouble()));
        Assert.Equal(rest.Field.At(new Vector3(9.5f, 0, 11.5f)), LevelValues.NumberOf(Level.Values.ValueOf("Most")), 3);

        var before = LevelValues.NumberOf(Level.Values.ValueOf("Below"));
        Clock.RunTo(Level, 0.25);
        Assert.True(LevelValues.NumberOf(Level.Values.ValueOf("Below")) < before - 0.3);
    }

    [Fact]
    public void ABrushWithAPrefabThatNobodyKnowsYet_DoesNotStopTheLevel()
    {
        Ground();
        _host.Do("""[{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1]},{"op":"make_prefab","objects":["a"],"prefab":"a","name":"one"},{"op":"delete","objects":["one"]}]""");
        _host.Do("""[{"op":"create_box","name":"b","min":[0,0,0],"max":[1,1,1]},{"op":"make_prefab","objects":["b"],"prefab":"b","name":"one"},{"op":"delete","objects":["one"]}]""");
        _host.Do("""{"op":"create_box","name":"stone","min":[-0.5,30,-0.5],"max":[0.5,31,0.5]}""");
        _host.Write("scripts/start.script", """
            {"fluint_script":1}
            {"name":"start","box":"start","then":"place"}
            {"name":"place","box":"place-prefab","set":{"prefab":"prefabs/a.prefab","at":[5,1,5]}}
            """);
        _host.Write("scripts/held.script", """
            {"fluint_script":1}
            {"name":"held","box":"held","then":"place"}
            {"name":"place","box":"place-prefab","set":{"prefab":"prefabs/b.prefab"},"from":{"at":"held.place"}}
            """);
        _host.Do("""{"op":"add_script","script":"start","objects":["stone"]}""");
        Clock.RunTo(Level, 0.1);
        Assert.Single(Level.Motion.Things);
        _host.Packet.GetSingleton<ILevelScripts>().Hold(Level, "scripts/held.script", PropertyMap.Empty, new ScriptSignal(ScriptSignal.Held) { Place = Pose.At(new Vector3(-5, 1, -5)), Number = 1, Size = 1 });
        Clock.RunTo(Level, 0.2);
        Clock.Update(Level);
        Assert.Null(Level.Motion.Message);
        Assert.Equal(2, Level.Motion.Things.Count);
    }
}
