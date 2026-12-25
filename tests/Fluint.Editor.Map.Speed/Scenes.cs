//
// Scenes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Immutable;
using System.Globalization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>Levels of any size. They are put together without files and limits, so that also sizes can be measured that Fluint does not allow yet.</summary>
internal static class Scenes
{
    /// <summary>Living things on a square, each with a trunk and turned boxes in a crown.</summary>
    /// <param name="document">Where they come.</param>
    /// <param name="pieces">How many in all.</param>
    /// <param name="each">How many in one.</param>
    /// <param name="forms">How many different ones there are.</param>
    public static void Forest(LevelDocument document, int pieces, int each, int forms)
    {
        var things = Math.Max(1, pieces / each);
        var grown = Enumerable.Range(0, Math.Min(forms, things)).Select(form => Form(form, Math.Min(each, pieces))).ToList();
        for (var i = 0; i < things; i++)
        {
            var entity = document.Registry.Create();
            document.Registry.Set(entity, new ObjectName(string.Create(CultureInfo.InvariantCulture, $"tree-{i}")));
            document.Registry.Set(entity, PlaceOf(i, things, 7));
            document.Registry.Set(entity, new Grown("scripts/speed.script", i % grown.Count, PropertyMap.Empty));
            document.Registry.Set(entity, GrownFrom.Point);
            document.Growths.Set(document.IdOf(entity), grown[i % grown.Count]);
        }
    }

    public static Growth Form(int seed, int count)
    {
        var random = new Random(seed);
        var pieces = ImmutableArray.CreateBuilder<Piece>(count);
        pieces.Add(new Piece(new PieceName("trunk"), Pose.Identity, new Vector3(0.4f, 3, 0.4f), "", "wood"));
        for (var i = 1; i < count; i++)
        {
            var branch = (i - 1) / 20;
            var isLeaf = (i - 1) % 20 >= 4;
            var direction = new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 5;
            var at = new Vector3(0, 4.5f, 0) + direction * new Vector3(1, 0.8f, 1);
            var turn = Pose.RotationFromDegrees(new Vector3(random.Next(360), random.Next(360), random.Next(360)));
            var size = isLeaf ? new Vector3(0.15f + random.NextSingle() * 0.2f, 0.02f, 0.2f + random.NextSingle() * 0.2f)
                : new Vector3(0.05f, 0.5f + random.NextSingle(), 0.05f);
            pieces.Add(new Piece(new PieceName(string.Create(CultureInfo.InvariantCulture, $"branch {branch}/{(isLeaf ? "leaf" : "twig")} {(i - 1) % 20}")), new Pose(at, turn), size, "",
                isLeaf ? "leaves" : "wood"));
        }

        return new Growth { Pieces = pieces.ToImmutable(), Recipe = seed.ToString(CultureInfo.InvariantCulture), Progress = 1 }.Prepare();
    }

    /// <summary>Copies of prefabs, each of which is a small house of boxes, a roof and a round pillar.</summary>
    public static void Copies(LevelDocument document, int copies, int prefabs)
    {
        var contents = new Dictionary<string, PrefabContent>();
        for (var i = 0; i < prefabs; i++)
        {
            var source = new LevelDocument();
            var random = new Random(i);
            var width = 3 + random.NextSingle() * 2;
            Add(source, Box(new Vector3(width, 0.2f, 3), "stone"), Pose.Identity);
            for (var wall = 0; wall < 4; wall++)
            {
                Add(source, Box(new Vector3(wall % 2 == 0 ? width : 3, 2.4f, 0.2f), "plaster"),
                    new Pose(wall % 2 == 0 ? new Vector3(0, 0.2f, wall - 1) * 1.4f : new Vector3((wall - 2) * width / 2, 0.2f, 0), Pose.About(LevelAxis.Y, wall * 90)));
            }

            Add(source, Prism([new(-width / 2, 0), new(width / 2, 0), new(0, 1 + random.NextSingle())], 3, "wood"), Pose.At(new Vector3(0, 2.8f, 0)));
            Add(source, Prism([.. Enumerable.Range(0, 12).Select(side => new Vector2(MathF.Cos(side * MathF.Tau / 12), MathF.Sin(side * MathF.Tau / 12)) * 0.2f)], 2, "marble"),
                new Pose(new Vector3(width / 2 + 0.5f, 1, 0), Pose.About(LevelAxis.X, 90)));
            var path = $"prefabs/house-{i}.prefab";
            contents.Add(path, new PrefabContent(path, i.ToString(CultureInfo.InvariantCulture), source, [], 7));
        }

        document.Prefabs.Replace(contents, new Dictionary<StableId, string>());
        for (var i = 0; i < copies; i++)
        {
            var entity = document.Registry.Create();
            document.Registry.Set(entity, new ObjectName(string.Create(CultureInfo.InvariantCulture, $"house-{i}")));
            document.Registry.Set(entity, PlaceOf(i, copies, 7));
            document.Registry.Set(entity, new PrefabLink($"prefabs/house-{i % prefabs}.prefab"));
        }
    }

    /// <summary>Blocks, as somebody has made them.</summary>
    public static void Blocks(LevelDocument document, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var place = PlaceOf(i, count, 2);
            Add(document, Box(new Vector3(1, 1 + i % 3, 1), i % 2 == 0 ? "stone" : "wood"), place);
        }
    }

    private static Pose PlaceOf(int i, int count, float distance)
    {
        var side = (int)Math.Ceiling(Math.Sqrt(count));
        return new Pose(new Vector3(i % side - side / 2f + 0.5f, 0, i / side - side / 2f + 0.5f) * distance, Pose.About(LevelAxis.Y, i * 37 % 360));
    }

    private static void Add(LevelDocument document, Solid solid, Pose pose)
    {
        var entity = document.Registry.Create();
        document.Registry.Set(entity, new ObjectName("block"));
        document.Registry.Set(entity, pose);
        document.Registry.Set(entity, new SolidShape(solid));
    }

    private static Solid Box(Vector3 size, string material)
    {
        return Growth.BoxOf(new Piece(new PieceName("box"), Pose.Identity, size, "", material));
    }

    // An outline in x and y, counter-clockwise, made this deep along z.
    private static Solid Prism(Vector2[] outline, float depth, string material)
    {
        var builder = new SolidBuilder { Material = material };
        var back = outline.Select(at => builder.AddVertex(new Vector3(at.X, at.Y, -depth / 2))).ToArray();
        var front = outline.Select(at => builder.AddVertex(new Vector3(at.X, at.Y, depth / 2))).ToArray();
        builder.AddFace(front);
        builder.AddFace([.. back.Reverse()]);
        for (var i = 0; i < outline.Length; i++)
        {
            var next = (i + 1) % outline.Length;
            builder.AddFace(back[i], back[next], front[next], front[i]);
        }

        return builder.Build();
    }
}
