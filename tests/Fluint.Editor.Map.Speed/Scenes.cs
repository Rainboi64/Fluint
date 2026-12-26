//
// Scenes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>Levels of any size. They are put together without files and limits, so that also sizes can be measured that Fluint does not allow yet.</summary>
internal static class Scenes
{
    /// <summary>Trees on a square: copies of prefabs, each with a trunk and turned boxes in a crown.</summary>
    /// <param name="document">Where they come.</param>
    /// <param name="pieces">How many in all.</param>
    /// <param name="each">How many in one.</param>
    /// <param name="forms">How many different ones there are.</param>
    public static void Forest(LevelDocument document, int pieces, int each, int forms)
    {
        var things = Math.Max(1, pieces / each);
        Place(document, "tree", [.. Enumerable.Range(0, Math.Min(forms, things)).Select(form => Tree(form, Math.Min(each, pieces)))], things);
    }

    public static LevelDocument Tree(int seed, int count)
    {
        var source = new LevelDocument();
        var random = new Random(seed);
        Add(source, Box(new Vector3(0.4f, 3, 0.4f), "wood"), Pose.At(new Vector3(0, 1.5f, 0)));
        for (var i = 1; i < count; i++)
        {
            var isLeaf = (i - 1) % 20 >= 4;
            var direction = new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 5;
            var at = new Vector3(0, 4.5f, 0) + direction * new Vector3(1, 0.8f, 1);
            var turn = Pose.RotationFromDegrees(new Vector3(random.Next(360), random.Next(360), random.Next(360)));
            var size = isLeaf ? new Vector3(0.15f + random.NextSingle() * 0.2f, 0.02f, 0.2f + random.NextSingle() * 0.2f)
                : new Vector3(0.05f, 0.5f + random.NextSingle(), 0.05f);
            Add(source, Box(size, isLeaf ? "leaves" : "wood"), new Pose(at, turn));
        }

        return source;
    }

    /// <summary>Puts copies of these on a square.</summary>
    public static void Place(LevelDocument document, string name, IReadOnlyList<LevelDocument> forms, int count)
    {
        var contents = new Dictionary<string, PrefabContent>();
        for (var i = 0; i < forms.Count; i++)
        {
            var path = $"prefabs/{name}-{i}.prefab";
            contents.Add(path, new PrefabContent(path, i.ToString(CultureInfo.InvariantCulture), forms[i], [], forms[i].Objects().Count));
        }

        document.Prefabs.Replace(contents, new Dictionary<StableId, string>());
        for (var i = 0; i < count; i++)
        {
            var entity = document.Registry.Create();
            document.Registry.Set(entity, new ObjectName(string.Create(CultureInfo.InvariantCulture, $"{name}-{i}")));
            document.Registry.Set(entity, PlaceOf(i, count, 7));
            document.Registry.Set(entity, new PrefabLink($"prefabs/{name}-{i % forms.Count}.prefab"));
        }
    }

    /// <summary>Copies of prefabs, each of which is a small house of boxes, a roof and a round pillar.</summary>
    public static void Copies(LevelDocument document, int copies, int prefabs)
    {
        var houses = new List<LevelDocument>();
        for (var i = 0; i < prefabs; i++)
        {
            var source = new LevelDocument();
            var random = new Random(i);
            var width = 3 + random.NextSingle() * 2;
            Add(source, Box(new Vector3(width, 0.2f, 3), "stone"), Pose.At(new Vector3(0, 0.1f, 0)));
            for (var wall = 0; wall < 4; wall++)
            {
                Add(source, Box(new Vector3(wall % 2 == 0 ? width : 3, 2.4f, 0.2f), "plaster"),
                    new Pose(wall % 2 == 0 ? new Vector3(0, 1.4f, (wall - 1) * 1.4f) : new Vector3((wall - 2) * width / 2, 1.4f, 0), Pose.About(LevelAxis.Y, wall * 90)));
            }

            Add(source, Prism([new(-width / 2, 0), new(width / 2, 0), new(0, 1 + random.NextSingle())], 3, "wood"), Pose.At(new Vector3(0, 2.8f, 0)));
            Add(source, Prism([.. Enumerable.Range(0, 12).Select(side => new Vector2(MathF.Cos(side * MathF.Tau / 12), MathF.Sin(side * MathF.Tau / 12)) * 0.2f)], 2, "marble"),
                new Pose(new Vector3(width / 2 + 0.5f, 1, 0), Pose.About(LevelAxis.X, 90)));
            houses.Add(source);
        }

        Place(document, "house", houses, copies);
    }

    /// <summary>Blocks, as somebody has made them.</summary>
    public static void Blocks(LevelDocument document, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var place = PlaceOf(i, count, 2);
            var height = 1 + i % 3;
            Add(document, Box(new Vector3(1, height, 1), i % 2 == 0 ? "stone" : "wood"), place with { Position = place.Position + new Vector3(0, height / 2f, 0) });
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

    // Around its own middle.
    private static Solid Box(Vector3 size, string material)
    {
        return Prism([new(-size.X / 2, -size.Y / 2), new(size.X / 2, -size.Y / 2), new(size.X / 2, size.Y / 2), new(-size.X / 2, size.Y / 2)], size.Z, material);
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
