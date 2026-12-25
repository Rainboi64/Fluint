//
// ArticleTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Immutable;
using Fluint.Layer;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Xunit;

namespace Fluint.Flows.Tests;

public class ArticleTests
{
    private const string Flow = """
        {"fluint_flow":1,"settings":{"floors":3}}
        {"name":"ground","box":"grown-from","to":{"out":["floors.in"]}}
        {"name":"floors","box":"floors","set":{"count":"$floors"},"to":{"out":["piece.in"]}}
        {"name":"piece","box":"piece"}
        """;

    [Fact]
    public void TheBoxOfTheArticleCutsABuildingIntoFloors()
    {
        using var host = new FlowHost(services => services.AddModule(typeof(Floors)));
        host.Write("flows/tower.flow", Flow);
        Assert.Empty(host.Runner.Check("flows/tower.flow"));
        host.Do("""{"op":"grow","flow":"tower","position":[0,0,0],"outline":[[0,0,0],[8,0,0],[8,0,6],[0,0,6]],"height":12,"name":"tower"}""");
        Assert.Equal(["floor 1", "floor 2", "floor 3"], Pieces().Select(piece => piece.Name.Path));
        Assert.All(Pieces(), piece => Assert.Equal(new Vector3(8, 4, 6), piece.Size));
        Assert.Equal([0f, 4f, 8f], Pieces().Select(piece => piece.Pose.Position.Y));

        host.Do("""{"op":"change_piece","object":"tower","pieces":["floor 2"],"material":"glass"}""");
        host.Do("""{"op":"set_growth","objects":["tower"],"settings":{"floors":4}}""");
        Assert.Equal(["floor 1", "floor 2", "floor 3", "floor 4"], Pieces().Select(piece => piece.Name.Path));
        var glass = Assert.Single(host.Level.Objects().SelectMany(entity => host.Level.PiecesOf(entity)), piece => piece.Solid?.Faces[0].Material == "glass");
        Assert.Equal(new Vector3(4, 3, 3), glass.Bounds()!.Value.Min with { X = 4, Z = 3 });

        Layer.Ecs.Entity Tower()
        {
            return Assert.Single(host.Level.FindByName("tower"));
        }

        ImmutableArray<Piece> Pieces()
        {
            host.Packet.GetSingleton<IPrefabs>().Update(host.Level, TimeSpan.MaxValue);
            return host.Level.Growths.Of(host.Level.IdOf(Tower())).Pieces;
        }
    }

    [Fact]
    public void TheArticleHasThisBox()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Fluint.sln")))
        {
            root = root.Parent!;
        }

        var sample = File.ReadAllText(Path.Combine(root.FullName, "tests/Fluint.Flows.Tests/Floors.cs"));
        Assert.Contains(sample[sample.IndexOf("[FlowNode", StringComparison.Ordinal)..].Trim(),
            File.ReadAllText(Path.Combine(root.FullName, "docs/articles/living-things.md")));
    }
}
