//
// ThingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;
using Fluint.Layer.UI;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Copies are drawn and hit from shapes that they share. The answers have to be those that every single corner gives.</summary>
public sealed class ThingTests : IDisposable
{
    private readonly MapDriver _map = new();
    private readonly MapScene _scene;

    public ThingTests()
    {
        _scene = new MapScene(_map.Host.Packet.GetSingleton<ISolidTriangulator>());
    }

    private LevelDocument Level => _map.Document;

    public void Dispose()
    {
        _map.Dispose();
    }

    // A prefab of boxes that lie in any direction. The first copy of it is where they were.
    private Entity Prefab(int seed, int count, LevelDocument? level = null)
    {
        level ??= Level;
        var random = new Random(seed);
        var session = level == Level ? _map.Session : level.OpenSession("You", LevelUserKind.Person);
        var name = $"form-{seed}";
        var result = _map.Host.Editor.Edit(session, name, context =>
        {
            var names = Enumerable.Range(0, count).Select(i => $"p{i}").ToArray();
            foreach (var (one, i) in names.Select((one, i) => (one, i)))
            {
                var half = new Vector3(0.1f + random.NextSingle(), 0.1f + random.NextSingle(), 0.1f + random.NextSingle()) / 2;
                context.Do("create_box", new { Name = one, Min = -half, Max = half, Material = i % 2 == 0 ? "wood" : "leaves" });
                context.Set(context.Find(one), new Pose(new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle()) * 6 - new Vector3(3, 0, 3),
                    Pose.RotationFromDegrees(new Vector3(random.Next(360), random.Next(360), random.Next(360)))));
            }

            context.Do("make_prefab", new { Objects = names, Prefab = name, Name = name });
        });
        Assert.True(result.Ok, result.Error?.Message);
        return level.FindByName(name).Single();
    }

    private Entity Copy(Entity first, Pose pose)
    {
        Assert.True(Level.Registry.TryGet<PrefabLink>(first, out var link));
        var name = $"thing {Level.Registry.EntityCount}";
        var result = _map.Host.Editor.ExecuteJson(_map.Session, $$"""{"op":"place_copy","prefab":"{{LevelFiles.PrefabNameOf(link.Path)}}","name":"{{name}}","position":[0,0,0]}""");
        Assert.True(result.Ok, result.Error?.Message);
        var entity = Level.FindByName(name).Single();
        Level.Registry.Set(entity, pose);
        return entity;
    }

    private void Copies()
    {
        var result = _map.Host.Editor.ExecuteJson(_map.Session, """
            [{"op": "create_box", "name": "post", "min": [-1,0,-0.5], "max": [-0.5,2,0.5], "material": "oak"},
             {"op": "create_cylinder", "name": "steps", "min": [1,0,-1], "max": [2,1,1], "sides": 7},
             {"op": "create_entity", "name": "lamp", "class": "light", "position": [0,1,0]},
             {"op": "make_prefab", "objects": ["post", "steps", "lamp"], "prefab": "gate", "name": "gate"},
             {"op": "place_copy", "prefab": "gate", "name": "second", "position": [0,0,4], "rotation": [10,90,30], "size": [1,2,-1.5]}]
            """);
        Assert.True(result.Ok, result.Error?.Message);
    }

    // Works only when somebody says so.
    private sealed class ByHand : IBackground
    {
        public List<Work> Begun { get; } = [];

        public IBackgroundWork Start(string name, Func<bool> step, BackgroundKind kind = BackgroundKind.Usual)
        {
            Begun.Add(new Work(step));
            return Begun[^1];
        }

        public sealed class Work(Func<bool> step) : IBackgroundWork
        {
            public bool HasEnded { get; private set; }

            public bool Wait(TimeSpan patience)
            {
                while (!HasEnded)
                {
                    HasEnded = !step();
                }

                return true;
            }
        }
    }

    [Fact]
    public void LargePrefabsAreCutBesideThePicture_AndComeTogether_TheSameAsAtOnce()
    {
        foreach (var name in new[] { "tower", "ring" })
        {
            var blocks = string.Join(",", Enumerable.Range(0, 24).Select(i => $$"""{"op":"create_cylinder","name":"{{name}}{{i}}","min":[{{i * 2}},0,0],"max":[{{i * 2 + 1}},1,1],"sides":60}"""));
            var names = string.Join(",", Enumerable.Range(0, 24).Select(i => $"\"{name}{i}\""));
            var result = _map.Host.Editor.ExecuteJson(_map.Session, $$"""[{{blocks}}, {"op":"make_prefab","objects":[{{names}}],"prefab":"{{name}}","name":"{{name}}"}]""");
            Assert.True(result.Ok, result.Error?.Message);
        }

        var background = new ByHand();
        var scene = new MapScene(_map.Host.Packet.GetSingleton<ISolidTriangulator>(), background);
        SceneObject[] Copies(MapScene of)
        {
            return [.. of.Objects.Where(item => item.Kind == LevelObjectKind.Copy)];
        }

        Assert.True(scene.Update(Level));
        Assert.Equal(2, background.Begun.Count);
        Assert.True(scene.IsWaiting);
        Assert.All(Copies(scene), item => Assert.Equal(0, item.Shape!.Parts));
        background.Begun[0].Wait(TimeSpan.MaxValue);
        Assert.False(scene.Update(Level));

        background.Begun[1].Wait(TimeSpan.MaxValue);
        Assert.True(scene.Update(Level));
        Assert.False(scene.IsWaiting);
        Assert.False(scene.Update(Level));
        Assert.Equal(2, background.Begun.Count);
        _scene.Update(Level);
        foreach (var (late, now) in Copies(scene).Zip(Copies(_scene)))
        {
            Assert.True(now.Shape!.Triangles.Length > 0);
            Assert.Equal(now.Shape.Triangles, late.Shape!.Triangles);
            Assert.Equal(now.Shape.Edges, late.Shape.Edges);
            Assert.Equal(now.Bounds, late.Bounds);
        }
    }

    private static IEnumerable<MapView> Views()
    {
        yield return new MapView(LevelView.Perspective, new LevelCamera(new Vector3(9, 6, 11), new Vector3(0, 2, 0), 60), new Vector2(400, 300));
        yield return new MapView(LevelView.Perspective, new LevelCamera(new Vector3(0.5f, 2, 0.5f), new Vector3(3, 2, 4), 60), new Vector2(400, 300)); // In the middle of it.
        foreach (var kind in new[] { LevelView.Top, LevelView.Front, LevelView.Left })
        {
            yield return new MapView(kind, new LevelCamera(default, new Vector3(0, 2, 0), 0.05f), new Vector2(400, 300));
        }
    }

    [Fact]
    public void AClickAndARectangleFindTheSameAsWhenEveryCornerIsLookedAt()
    {
        Copies();
        var (some, many) = (Prefab(1, 60), Prefab(2, 100));
        Level.Registry.Set(some, new Pose(new Vector3(1, 0, -3), Pose.RotationFromDegrees(new Vector3(0, 40, 0))));
        Level.Registry.Set(many, new Pose(new Vector3(-4, 1, 2), Pose.RotationFromDegrees(new Vector3(20, 40, 70))));
        Copy(some, Pose.At(new Vector3(5, 0, 1)));
        _scene.Update(Level);
        var random = new Random(5);
        var (clicked, framed) = (0, 0);
        foreach (var view in Views())
        {
            for (var i = 0; i < 150; i++)
            {
                var at = new Vector2(random.Next(400), random.Next(300));
                var expected = _scene.Objects.Select(item => Slow(item, view, at)).Where(hit => hit.Found).OrderBy(hit => hit.OnLine ? 0 : 1).ToList();
                var found = ScenePicker.At(_scene, view, at);
                Assert.Equal(expected.Select(hit => (hit.Id, hit.OnLine)).Order(), found.Select(hit => (hit.Id, hit.OnLine)).Order());
                Assert.All(found, hit => Assert.True(Vector3.Distance(hit.Direction, expected.Single(other => other.Id == hit.Id).Direction) < 1e-3f));
                clicked += found.Count;

                var other = at + new Vector2(random.Next(150), random.Next(150));
                foreach (var whole in new[] { true, false })
                {
                    var inside = ScenePicker.Inside(_scene, view, at, other, whole);
                    Assert.Equal(_scene.Objects.Where(item => SlowInside(item, view, at, other, whole)).Select(item => item.Id), inside);
                    framed += inside.Count;
                }
            }
        }

        Assert.InRange(clicked, 100, 100_000);
        Assert.InRange(framed, 100, 100_000);
    }

    // As it was done before: with all corners in the world, one after the other.
    private static (StableId Id, bool Found, bool OnLine, Vector3 Direction) Slow(SceneObject item, MapView view, Vector2 at)
    {
        if (view.IsFlat)
        {
            var world = view.ToWorld(at);
            Vector2 Flat(Vector3 point)
            {
                return new Vector2(point[(int)view.Across], point[(int)view.Along]);
            }

            foreach (var (from, to) in item.Edges)
            {
                if (ScenePicker.Distance(Flat(world), Flat(item.Points[from]), Flat(item.Points[to])) <= ScenePicker.Reach * view.Camera.Zoom)
                {
                    return (item.Id, true, true, Vector3.Zero);
                }
            }

            foreach (var (_, a, b, c) in Triangles(item))
            {
                if (ScenePicker.Contains(Flat(a), Flat(b), Flat(c), Flat(world)))
                {
                    return (item.Id, true, false, Vector3.Zero);
                }
            }

            return default;
        }

        var ray = view.RayAt(at);
        var (nearest, direction) = (float.PositiveInfinity, Vector3.Zero);
        foreach (var (face, a, b, c) in Triangles(item))
        {
            if (Vector3.Dot(face.Normal, ray.Direction) < 0 && ScenePicker.Distance(ray, a, b, c) is var distance && distance < nearest)
            {
                (nearest, direction) = (distance, face.Normal);
            }
        }

        return float.IsFinite(nearest) ? (item.Id, true, false, direction) : default;
    }

    private static IEnumerable<(SceneFace, Vector3, Vector3, Vector3)> Triangles(SceneObject item)
    {
        foreach (var face in item.Faces)
        {
            for (var i = 0; i < face.Triangles.Length; i += 3)
            {
                yield return (face, item.Points[face.Corners[face.Triangles[i]]], item.Points[face.Corners[face.Triangles[i + 1]]], item.Points[face.Corners[face.Triangles[i + 2]]]);
            }
        }
    }

    private static bool SlowInside(SceneObject item, MapView view, Vector2 min, Vector2 max, bool whole)
    {
        var points = new Vector2[item.Points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            if (!view.TryToScreen(item.Points[i], out points[i]))
            {
                return false;
            }
        }

        return whole ? points.All(point => point.X >= min.X && point.Y >= min.Y && point.X <= max.X && point.Y <= max.Y)
            : item.Edges.Any(edge => ScenePicker.Crosses(points[edge.From], points[edge.To], min, max));
    }

    [Fact]
    public void AViewLeavesOutOnlyWhatItDoesNotSee()
    {
        var random = new Random(7);
        var (seen, left) = (0, 0);
        foreach (var view in Views())
        {
            var cut = new ViewCut(view, new Vector4(20, 60, 5, 40));
            for (var i = 0; i < 2000; i++)
            {
                var pose = new Pose(new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 60,
                    Pose.RotationFromDegrees(new Vector3(random.Next(360), random.Next(360), random.Next(360))));
                var half = new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle()) * 3;
                var own = cut.From(pose);
                var isSeen = own.Sees(-half, half);
                Assert.True(isSeen || cut.Sees(pose.Position, half.Length()) < 1);
                var isOnScreen = new LevelBounds(-half, half).Corners().Any(corner => view.TryToScreen(pose.ToWorld(corner).ToVector3(), out var at)
                                                                                      && at.X >= 0 && at.Y >= 0 && at.X <= view.Size.X && at.Y <= view.Size.Y);
                Assert.True(isSeen || !isOnScreen);
                Assert.True(!isOnScreen || cut.Sees(pose.Position, half.Length()) >= 0);
                (seen, left) = isSeen ? (seen + 1, left) : (seen, left + 1);
            }
        }

        Assert.True(seen > 500 && left > 2000, $"{seen} seen, {left} left out");
    }

    [Fact]
    public void EqualThingsShareAShape_AndMovingOneSendsOnlyItsPlace()
    {
        var first = Prefab(1, 100);
        var second = Copy(first, Pose.At(new Vector3(9, 0, 0)));
        var third = Prefab(2, 100);
        Assert.Same(Level.ContentOf(first), Level.ContentOf(second));
        using var renderer = Renderer();
        Show();
        var shapes = renderer.Geometry.Shapes;
        Assert.Equal((3, 2), (renderer.Geometry.Things.Count, shapes.Count));

        var copied = shapes.Boxes.Uploads;
        Level.Registry.Set(second, Pose.At(new Vector3(9, 0, 1)));
        Show(Level.IdOf(second));
        Assert.Equal(copied, shapes.Boxes.Uploads);
        Assert.Contains(renderer.Geometry.Things.All, thing => thing.Pose.Position == new Vector3(9, 0, 1));

        // Another form: the one that nobody has any more goes away.
        Assert.True(Level.Registry.TryGet<PrefabLink>(first, out var link));
        Level.Registry.Set(third, link);
        Show();
        Assert.Equal((3, 1), (renderer.Geometry.Things.Count, shapes.Count));

        Level.Registry.Set(second, new HiddenMarker());
        Show();
        Assert.Equal(2, renderer.Geometry.Things.Count);
        Level.Registry.Destroy(first);
        Level.Registry.Destroy(second);
        Level.Registry.Destroy(third);
        Show();
        Assert.Equal((0, 0, 0), (renderer.Geometry.Things.Count, shapes.Count, shapes.Boxes.Pages));

        void Show(params StableId[] selected)
        {
            _scene.Update(Level);
            renderer.Update(_scene, new Palette(new ThemeValues()), selected, [], StableId.None);
        }
    }

    [Fact]
    public void AClosedLevelLeavesTheMemory()
    {
        using var renderer = Renderer();
        var (shape, content) = ShowAnother();
        var next = new LevelDocument();
        _scene.Update(next);
        renderer.Update(_scene, new Palette(new ThemeValues()), [], [], StableId.None);
        Assert.Equal((0, 0), (renderer.Geometry.Shapes.Count, renderer.Geometry.Shapes.Boxes.Pages));
        for (var i = 0; i < 10 && (shape.IsAlive || content.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(shape.IsAlive || content.IsAlive);

        // In a method of its own, so that nothing here still holds it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        (WeakReference, WeakReference) ShowAnother()
        {
            var level = new LevelDocument();
            var entity = Prefab(1, 50, level);
            _scene.Update(level);
            renderer.Update(_scene, new Palette(new ThemeValues()), [level.IdOf(entity)], [], StableId.None);
            Assert.Equal(1, renderer.Geometry.Shapes.Count);
            return (new WeakReference(_scene.Objects[0].Shape), new WeakReference(level.ContentOf(entity)));
        }
    }

    [Fact]
    public void OnlyWhatIsReallyAPlainBoxIsDrawnAsOne()
    {
        var result = _map.Host.Editor.ExecuteJson(_map.Session, """
            [{"op": "create_box", "name": "plain", "min": [0,0,0], "max": [1,2,3], "material": "oak"},
             {"op": "create_box", "name": "painted", "min": [0,0,4], "max": [1,2,5], "material": "oak"},
             {"op": "set_material", "objects": ["painted"], "faces": "up", "material": "gold"},
             {"op": "create_wedge", "name": "wedge", "min": [0,0,6], "max": [1,2,7]},
             {"op": "create_box", "name": "moved", "min": [0,0,8], "max": [1,2,9], "material": "oak"},
             {"op": "set_uv", "objects": ["moved"], "faces": "east", "offset": [0.3,0]},
             {"op": "make_prefab", "objects": ["plain", "painted", "wedge", "moved"], "prefab": "set", "name": "set"}]
            """);
        Assert.True(result.Ok, result.Error?.Message);
        _scene.Update(Level);
        var shape = _scene.Objects.Single().Shape!;
        Assert.Equal((1, 3), (shape.Boxes.Length, shape.Meshes.Length));
        Assert.EndsWith("plain", shape.NameOf((int)shape.Boxes[0].Part));
        Assert.Equal(12 + 8 + 12, shape.Triangles.Length);
    }

    [Fact]
    public void ImagesLieOnABoxAsItsFacesSay()
    {
        // The corners of a prefab are around another origin than those of the level it was made from, and its images stay where they were.
        var result = _map.Host.Editor.ExecuteJson(_map.Session, """
            [{"op": "create_box", "name": "plain", "min": [3,1,2], "max": [4,3,5], "material": "oak"},
             {"op": "create_box", "name": "other", "min": [0.3,0,4], "max": [1,2,5], "material": "oak"},
             {"op": "rotate", "objects": ["other"], "axis": "y", "degrees": 30},
             {"op": "make_prefab", "objects": ["plain", "other"], "prefab": "set", "name": "set"}]
            """);
        Assert.True(result.Ok, result.Error?.Message);
        _scene.Update(Level);
        var shape = _scene.Objects.Single().Shape!;
        Assert.Equal(2, shape.Boxes.Length);
        var faces = shape.Details.Faces;
        foreach (var box in shape.Boxes)
        {
            foreach (var face in faces.Skip(6 * (int)box.Part).Take(6))
            {
                for (var i = 0; i < face.Corners.Length; i++)
                {
                    // As the shader does it.
                    var at = shape.Details.Points[face.Corners[i]] + box.Shift;
                    var side = LevelAxes.Nearest(face.Normal);
                    Vector3 up = side is LevelDirection.Up or LevelDirection.Down ? new(0, 0, -1) : new(0, 1, 0);
                    var (u, v) = face.Skin.At(i);
                    Assert.Equal(u, Vector3.Dot(at, Vector3.Cross(up, side.ToVector())), 3);
                    Assert.Equal(v, Vector3.Dot(at, up), 3);
                }
            }
        }
    }

    private MapRenderer Renderer()
    {
        return new MapRenderer(new ThemeTests.FakeGraphics().Factory, _map.Host.Packet.GetSingleton<IMaterialPalette>(), new Palette(new ThemeValues()));
    }
}
