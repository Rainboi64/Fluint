//
// GroundTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>Ground: its form, how it is shaped by hand, and what everything that works with levels does with it.</summary>
public sealed class GroundTests : IDisposable
{
    private readonly Level _level = new();

    private Entity Land => Assert.Single(Document.FindByName("land"));

    private LevelDocument Document => _level.Document;

    private ILevelQueries Queries => _level.Host.Queries;

    public void Dispose()
    {
        _level.Dispose();
    }

    private void Make()
    {
        _level.Do("""{"op":"create_ground","name":"land","position":[0,1,0],"size":[60,60],"material":"grass"}""");
        _level.Do("""{"op":"create_box","name":"stone","min":[0,1,0],"max":[1,2,1]}""");
    }

    private void Hill()
    {
        _level.Do("""{"op":"shape_ground","ground":"land","how":"raise","points":[[10,0,10]],"size":12,"strength":4}""");
    }

    private float HeightAt(float x, float z)
    {
        return Document.GroundOf(Land)!.Under(new Vector3(x, 0, z))!.Value.Position.Y;
    }

    // Any heights, in ground that is not square and not in the middle.
    private static HeightField Hills(int east = 23, int south = 17, float cell = 0.75f)
    {
        var flat = GroundHeights.Flat(east, south, cell);
        var tiles = Enumerable.Range(0, flat.Tiles.Count).Select(tile =>
        {
            var (firstEast, firstSouth, width, depth) = flat.RangeOf(tile);
            return (tile, Enumerable.Range(0, width * depth).Select(i => HeightOf(firstEast + i % width, firstSouth + i / width)).ToArray());
        });
        return new HeightField(flat.With(tiles), new Vector3(4, 2, 9));

        static float HeightOf(int x, int z)
        {
            return 2 * MathF.Sin(x * 0.7f) * MathF.Cos(z * 0.5f) + 0.1f * x;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Its form
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheNearestPlace_IsAsNearAsTheNearestOfAllTriangles()
    {
        var form = Hills();
        var chance = new Random(4);
        for (var round = 0; round < 300; round++)
        {
            var box = form.Bounds;
            var point = box.Min + new Vector3(chance.NextSingle(), chance.NextSingle(), chance.NextSingle()) * box.Size * 1.6f - box.Size * 0.3f;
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
    public void TwoFormsShareTheTilesThatAreAlike()
    {
        var before = GroundHeights.Flat(130, 70, 1);
        Assert.Equal(6, before.Tiles.Count);
        Assert.Equal((128, 64, 2, 6), before.RangeOf(5));
        var last = new float[12];
        last[^1] = 9;
        var after = before.With([(5, last)]);
        Assert.Equal((0, 9), (before[129, 69], after[129, 69]));
        Assert.Equal([true, true, true, true, true, false], before.Tiles.Zip(after.Tiles, ReferenceEquals));
        Assert.NotEqual(before, after);
        Assert.Equal(before, after.With([(5, new float[12])]));
        Assert.Equal((0, 9), (new HeightField(after, default).Bounds.Min.Y, new HeightField(after, default).Bounds.Max.Y));
    }

    [Fact]
    public void InAFile_ItComesBackToTheLastBit_AndADamagedOneIsRefused()
    {
        var heights = Hills(130, 70).Heights;
        var text = LevelJson.Serialize(new Ground("grass", heights));
        Assert.Equal(new Ground("grass", heights), LevelJson.Deserialize<Ground>(text));

        // Flat ground is short.
        Assert.True(LevelJson.Serialize(new Ground("", GroundHeights.Flat(1024, 1024, 1))).Length < 60_000);
        foreach (var damaged in new[]
                 {
                     """{"material":"","heights":{"east":4,"south":4,"cell":1,"tiles":[]}}""", """{"material":"","heights":{"east":4,"south":4,"cell":1,"tiles":["nonsense"]}}""",
                     """{"material":"","heights":{"east":-4,"south":4,"cell":1,"tiles":[null]}}""", """{"material":"","heights":{"east":2000000,"south":2000000,"cell":1,"tiles":[""]}}""", """{"material":"","heights":{}}"""
                 })
        {
            Assert.Throws<JsonException>(() => LevelJson.Deserialize<Ground>(damaged));
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // By hand
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void ItIsRaised_Lowered_Smoothed_AndFlattened()
    {
        Make();
        Assert.Equal(1, HeightAt(10, 10));
        Hill();
        var top = HeightAt(10, 10);
        Assert.InRange(top, 4.5f, 5); // The top is where four squares meet, and none of them is raised by all of it.
        Assert.Equal(1, HeightAt(17, 10));
        _level.Do("""{"op":"shape_ground","ground":"land","how":"smooth","points":[[10,0,10]],"size":12,"strength":1}""");
        Assert.InRange(HeightAt(10, 10), 3, top - 0.01f);
        _level.Do("""{"op":"shape_ground","ground":"land","how":"lower","points":[[-10,0,-20],[-10,0,20]],"size":6,"strength":2}""");
        Assert.All(new[] { -15f, 0, 15 }, z => Assert.InRange(HeightAt(-10, z), -1, -0.5f)); // A ditch.
        _level.Do("""{"op":"shape_ground","ground":"land","how":"flatten","points":[[-10,0,0]],"size":8,"strength":1,"height":3}""");
        Assert.InRange(HeightAt(-10, 0), 2.7f, 3);
    }

    [Fact]
    public void AStroke_IsOneStep_ThatKeepsOnlyTheTilesItTouched()
    {
        _level.Do("""{"op":"create_ground","name":"land","size":[256,256]}""");
        var before = Document.Registry.Get<Ground>(Land).Heights;
        var state = _level.State();
        var result = _level.Do("""{"op":"shape_ground","ground":"land","how":"raise","points":[[100,0,100]],"size":12,"strength":4}""");
        Assert.Equal("land", Assert.Single(result.Changed).Name);
        Assert.Empty(result.Created);
        var after = Document.Registry.Get<Ground>(Land).Heights;
        Assert.Equal(1, before.Tiles.Zip(after.Tiles).Count(pair => !ReferenceEquals(pair.First, pair.Second)));
        Assert.True(_level.Host.Editor.Undo(_level.Session).Ok);
        Assert.Equal(state, _level.State());
        Assert.True(_level.Host.Editor.Redo(_level.Session).Ok);
        Assert.Equal(after, Document.Registry.Get<Ground>(Land).Heights);
    }

    [Theory]
    [InlineData("""{"op":"rotate","objects":["land"],"axis":"y","degrees":90}""", "not_movable")]
    [InlineData("""{"op":"scale","objects":["land"],"factor":[2,2,2]}""", "not_movable")]
    [InlineData("""{"op":"make_prefab","objects":["land","stone"],"prefab":"a"}""", "not_groupable")]
    [InlineData("""{"op":"repeat","objects":["land"],"count":3,"step":[80,0,0]}""", "not_groupable")]
    [InlineData("""{"op":"shape_ground","ground":"stone","how":"raise","points":[[0,0,0]]}""", "no_ground")]
    [InlineData("""{"op":"shape_ground","ground":"land","how":"raise","points":[[300,0,0]]}""", "beside_ground")]
    [InlineData("""{"op":"shape_ground","ground":"land","how":"raise","points":[]}""", "missing_parameter")]
    [InlineData("""{"op":"shape_ground","ground":"land","how":"raise","points":[[0,0,0]],"size":0}""", "invalid_size")]
    [InlineData("""{"op":"shape_ground","ground":"land","how":"raise","points":[[0,0,0]],"strength":-1}""", "invalid_strength")]
    [InlineData("""{"op":"create_ground","size":[100000,100000]}""", "out_of_range")]
    [InlineData("""{"op":"create_ground","cell":0}""", "out_of_range")]
    public void WhatItCannotDo_IsSaid_AndChangesNothing(string request, string code)
    {
        Make();
        Assert.Equal(code, _level.Fail(request).Code);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Everything else in a level
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void ItIsMoved_AndStaysWhenOtherThingsAreTurned()
    {
        Make();
        Hill();
        var top = HeightAt(10, 10);
        _level.Do("""{"op":"translate","objects":["land","stone"],"by":[2,3,0]}""");
        Assert.Equal(top + 3, HeightAt(12, 10), 1e-4f);
        Assert.Equal(2, Document.BoundsOf(Assert.Single(Document.FindByName("stone")))!.Value.Min.X);
        var place = Document.PoseOf(Land);
        var result = _level.Do("""{"op":"rotate","objects":["land","stone"],"axis":"y","degrees":90}""");
        Assert.Contains("land stayed", Assert.Single(result.Warnings));
        Assert.Equal(place, Document.PoseOf(Land));
    }

    [Fact]
    public void ACopyIsShapedOnItsOwn()
    {
        Make();
        Hill();
        var copy = Assert.Single(_level.Do("""{"op":"duplicate","objects":["land"],"offset":[100,0,0]}""").Created).Id;
        Assert.True(Document.Registry.TryGetEntity(copy, out var second));
        Assert.Equal(HeightAt(10, 10), Document.GroundOf(second)!.Under(new Vector3(110, 0, 10))!.Value.Position.Y, 1e-4f);
        Hill();
        Assert.NotEqual(Document.Registry.Get<Ground>(Land).Heights, Document.Registry.Get<Ground>(second).Heights);
        _level.Do("""{"op":"delete","objects":["land"]}""");
        Assert.Empty(Document.FindByName("land"));
        Assert.True(_level.Host.Editor.Undo(_level.Session).Ok);
        Assert.InRange(HeightAt(10, 10), 7, 9);
    }

    [Fact]
    public void ItIsSavedWithTheLevel()
    {
        var folder = Directory.CreateTempSubdirectory("fluint-ground-").FullName;
        using var level = new Level(new TestHost(workspace: new LevelWorkspace(folder)));
        level.Do("""{"op":"create_ground","name":"land","size":[60,60],"material":"grass"}""");
        level.Do("""{"op":"shape_ground","ground":"land","how":"raise","points":[[10,0,10]],"size":12,"strength":4}""");
        level.Host.Documents.Save(level.Document, "a.level");
        var opened = level.Host.Documents.Open("a.level");
        Directory.Delete(folder, true);
        Assert.Equal(level.State(), Level.State(opened));
        Assert.Equal(LevelObjectKind.Ground, opened.KindOf(Assert.Single(opened.FindByName("land"))));
    }

    [Fact]
    public void ItCanHaveAMaterialAndAClass()
    {
        Make();
        _level.Do("""{"op":"set_material","objects":["land","stone"],"material":"snow"}""");
        Assert.Equal("snow", Document.Registry.Get<Ground>(Land).Material);
        Assert.Equal(["snow"], _level.Info("stone").Materials);
        _level.Do("""{"op":"set_entity","objects":["land"],"class":"field"}""");
        var info = _level.Info("land");
        Assert.Equal((LevelObjectKind.Ground, "field"), (info.Kind, info.Class));
        Assert.Equal(["snow"], info.Materials);
        _level.Do("""{"op":"set_entity","objects":["land"],"class":""}""");
        Assert.Null(_level.Info("land").Class);
    }

    [Fact]
    public void RaysAndBoxes_MeetItsForm_NotTheBoxAroundIt()
    {
        Make();
        Hill();
        var hit = Queries.Raycast(Document, new Vector3(10, 20, 10), new Vector3(0, -2, 0))[0];
        Assert.Equal(("land", LevelDirection.Up), (hit.Name, hit.Side));
        Assert.Equal(20 - HeightAt(10, 10), hit.Distance, 1e-3);
        Assert.Equal("stone", Queries.Raycast(Document, new Vector3(0.5f, 20, 0.5f), new Vector3(0, -1, 0))[0].Name);
        Assert.Empty(Queries.Raycast(Document, new Vector3(10, 20, 10), new Vector3(0, -1, 0), 10));

        Assert.True(IsIn(new Vector3(9, 4, 9), new Vector3(11, 5, 11)));
        Assert.False(IsIn(new Vector3(-20, 4, -20), new Vector3(-18, 5, -18))); // In the box around it, but over it.
        Assert.False(IsIn(new Vector3(-20, -5, -20), new Vector3(-18, 0.5f, -18)));
        Assert.True(IsIn(new Vector3(-40, 0, -40), new Vector3(-29, 1.5f, -29)));

        bool IsIn(Vector3 min, Vector3 max)
        {
            return Queries.InBox(Document, new LevelBounds(min, max)).Contains(Land);
        }
    }

    [Fact]
    public void WhatStandsOnAHill_DoesNotFloat()
    {
        Make();
        Hill();
        _level.Do("""{"op":"create_box","name":"hut","min":[9.5,4,9.5],"max":[10.5,6,10.5]}""");
        _level.Do("""{"op":"create_box","name":"kite","min":[-10,4,-10],"max":[-9,6,-9]}""");
        var findings = _level.Host.Packet.GetSingleton<ILevelChecker>().Check(Document, ["floating"]).Findings;
        Assert.Equal(["kite"], Assert.Single(findings).Objects);
    }

    [Fact]
    public void InAnExport_ItIsAMesh_AsHighAsInTheLevel()
    {
        Make();
        Hill();
        var node = Assert.Single(_level.Host.Export.BuildScene(Document).Nodes, node => node.Name == "land");
        Assert.Equal(61 * 61 * 2, node.Mesh!.Polygons.Count);
        Assert.All(node.Mesh.Polygons, polygon =>
        {
            Assert.Equal("grass", polygon.Material);
            Assert.True(polygon.Normal.Y > 0);
            var middle = (polygon.Corners[0].Position + polygon.Corners[1].Position + polygon.Corners[2].Position) / 3;
            Assert.Equal(HeightAt(middle.X, middle.Z), middle.Y, 1e-3f);
        });
        Assert.All(_level.Host.Export.GetFormats(), format => Assert.NotEmpty(_level.Host.Export.Export(Document, format.Name).Files));
    }

    [Fact]
    public void APictureShowsIt()
    {
        Make();
        _level.Do("""{"op":"set_material_color","material":"grass","color":"#00ff00"}""");
        var image = _level.Host.Renderer.Render(Document, new LevelViewOptions { View = LevelView.Top, Width = 64, Height = 64, Labels = LevelLabels.None });
        var at = (48 * image.Width + 16) * 4;
        Assert.True(image.Pixels[at + 1] > image.Pixels[at] + 50);
    }
}
