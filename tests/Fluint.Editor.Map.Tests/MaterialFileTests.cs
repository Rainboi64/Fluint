//
// MaterialFileTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>What the map editor does when the files of materials change.</summary>
public sealed class MaterialFileTests
{
    private static void Write(MapDriver map, string name, string rest)
    {
        map.Host.Project.Write(MaterialFiles.PathFor(name), Encoding.UTF8.GetBytes($"{{\"fluint_material\": 1{rest}}}"));
    }

    [Fact]
    public void AChangedFileColoursTheViewsAgainAndNothingElseDoes()
    {
        using var map = new MapDriver();
        map.Frame();
        var (materials, scene) = (map.Map.Scene.MaterialVersion, map.Map.Scene.Version);
        map.Frame(5);
        Assert.Equal(materials, map.Map.Scene.MaterialVersion);

        Write(map, "wood", ", \"surface\": {\"color\": \"#112233\"}");
        map.Frame(5);
        Assert.Equal(materials + 1, map.Map.Scene.MaterialVersion);
        Assert.Equal(scene, map.Map.Scene.Version); // The shapes are not made again for it.
        Assert.False(map.Document.IsModified);
    }

    [Fact]
    public void AProblemIsSaidWhenTheLevelUsesTheMaterialAndGoesAwayWithIt()
    {
        using var map = new MapDriver();
        Assert.True(map.Host.Editor.ExecuteJson(map.Session, """{"op": "create_box", "min": [0,0,0], "max": [1,1,1], "material": "wood"}""").Ok);
        Write(map, "stone", ", \"surface\": 5");
        map.Frame();
        Assert.Equal("", map.Map.Message.Text);

        Write(map, "wood", ", \"surface\": 5");
        map.Frame();
        Assert.Contains("materials/wood.material", map.Map.Message.Text);
        Assert.True(map.Map.Message.IsProblem);

        Write(map, "wood", "");
        map.Frame();
        Assert.Equal("", map.Map.Message.Text);
    }
}
