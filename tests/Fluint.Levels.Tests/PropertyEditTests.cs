//
// PropertyEditTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Properties;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>The same properties that scripts get and set, as an edit of the level.</summary>
public class PropertyEditTests
{
    private static Level WithBox()
    {
        var level = new Level();
        level.Do("""{"op":"create_box","name":"box","min":[0,0,0],"max":[4,2,2]}""");
        return level;
    }

    private static LevelItem Item(Level level, string name)
    {
        return new LevelItem(level.Document, Assert.Single(level.Document.FindByName(name)));
    }

    [Fact]
    public void SizePlaceMaterialAndWhetherItIsSeen_InOneStep()
    {
        using var level = WithBox();
        var before = level.State();
        level.Do("""{"op":"set_properties","objects":["box"],"set":{"place":[10,5,0,0,90,0],"high":4,"material":"brick","visible":false}}""");
        var item = Item(level, "box");
        Assert.True((item.Size - new Vector3(4, 4, 2)).Length() < 1e-4f, item.Size.ToString());
        Assert.True((item.Place.Position - new Vector3(10, 5, 0)).Length() < 1e-4f, item.Place.ToString());
        Assert.Equal(("brick", true), (item.Material, item.IsHidden));
        level.Host.Editor.Undo(level.Session);
        Assert.Equal(before, level.State());
    }

    [Fact]
    public void APartComesAndGoes()
    {
        using var level = WithBox();
        level.Do("""{"op":"set_properties","objects":["box"],"set":{"loose":true}}""");
        Assert.True(Item(level, "box").TryGet<Loose>(out _));
        level.Do("""{"op":"set_properties","objects":["box"],"set":{"loose":false}}""");
        Assert.False(Item(level, "box").TryGet<Loose>(out _));
    }

    [Theory]
    [InlineData("nothing", "1", "unknown_property")]
    [InlineData("motor.speed", "1", "wrong_kind")]
    [InlineData("group", "\"a\"", "only_measured")]
    [InlineData("visible", "3", "invalid_value")]
    [InlineData("wide", "-1", "out_of_range")]
    public void WhatCannotBe_IsSaidInWords(string property, string value, string code)
    {
        using var level = WithBox();
        var problem = level.Fail($$$"""{"op":"set_properties","objects":["box"],"set":{"{{{property}}}":{{{value}}}}}""");
        Assert.Equal(code, problem.Code);
        Assert.Contains(property, problem.Message);
    }

    [Fact]
    public void ACopyOfAPrefab_GetsAnotherSizeAndStaysACopy()
    {
        using var level = new Level(new TestHost("base", new LevelWorkspace(System.IO.Directory.CreateTempSubdirectory("fluint-properties-").FullName)));
        level.Do("""{"op":"create_box","name":"box","min":[0,0,0],"max":[4,2,2]}""");
        level.Do("""{"op":"make_prefab","objects":["box"],"prefab":"thing","name":"copy"}""");
        level.Do("""{"op":"set_properties","objects":["copy"],"set":{"wide":8}}""");
        Assert.True(level.Document.Registry.TryGet<PrefabLink>(Assert.Single(level.Document.FindByName("copy")), out var link));
        Assert.Equal(2, link.Factor.X, 4);
        Assert.Equal(1, link.Factor.Y, 4);
    }
}
