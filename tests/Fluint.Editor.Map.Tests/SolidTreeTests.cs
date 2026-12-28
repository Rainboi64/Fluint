//
// SolidTreeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Editor.Map.Tests;

/// <summary>What a ray finds in the numbers for the graphics card is what it finds when it asks every solid of the level.</summary>
public sealed class SolidTreeTests(ITestOutputHelper output) : IDisposable
{
    private readonly MapDriver _map = new();
    private readonly SolidTree _tree = new(new ThemeTests.FakeGraphics().Factory);
    private readonly Random _random = new(7);
    private readonly Dictionary<string, SolidLook> _painted = [];

    public void Dispose()
    {
        _tree.Dispose();
        _map.Dispose();
    }

    [Fact]
    public void EveryKindOfSolidIsMetWhereItIs()
    {
        Compare(0); // Nothing is in the level.
        Build();
        Compare(400);
    }

    [Fact]
    public void WhateverHappensToTheLevelTheTreeFollows()
    {
        Build();
        for (var i = 0; i < 30; i++)
        {
            _map.Box($"b{i}", new Vector3(i % 6 * 2 - 6, 5, i / 6 * 2 - 5), new Vector3(i % 6 * 2 - 5, 6, i / 6 * 2 - 4));
        }

        Compare(100);
        for (var i = 0; i < 60; i++)
        {
            var some = $"b{_random.Next(30)}";
            switch (_map.Document.FindByName(some).Count == 0 ? 5 : _random.Next(5))
            {
                case 0:
                    _map.Do($$"""{"op":"translate","objects":["{{some}}"],"by":[{{_random.Next(-9, 9)}},{{_random.Next(-3, 3)}},{{_random.Next(-9, 9)}}]}""");
                    break;
                case 1:
                    _map.Do($$"""{"op":"rotate","objects":["{{some}}"],"axis":"x","degrees":{{_random.Next(5, 85)}}}""");
                    break;
                case 2:
                    _map.Do($$"""{"op":"delete","objects":["{{some}}"]}""");
                    break;
                case 3:
                    _map.Do($$"""{"op":"set_material","objects":["{{some}}"],"material":"{{(_random.Next(2) == 0 ? "glass" : "lamp")}}"}""");
                    break;
                case 4:
                    _map.Host.Editor.Undo(_map.Session);
                    _map.Frame();
                    break;
                default:
                    _map.Box(some, new Vector3(_random.Next(-6, 6), 3, _random.Next(-6, 6)), new Vector3(7, 8, 7));
                    break;
            }

            Compare(40);
        }
    }

    [Fact]
    public void WhatIsHiddenLetsLightThrough()
    {
        _map.Box("a", Vector3.Zero, Vector3.One);
        _map.Box("b", new Vector3(3, 0, 0), new Vector3(4, 1, 1));
        Compare(50);
        var places = _tree.Things.Sum(thing => thing.Places);
        _map.Do("""{"op":"arrange","objects":["a"],"hidden":true}""");
        Compare(50);
        Assert.Equal(places / 2, _tree.Things.Sum(thing => thing.Places));
        _map.Do("""{"op":"arrange","objects":["a"],"hidden":false}""");
        Compare(50);
    }

    [Fact]
    public void ABlockThatMovesKeepsItsPlacesAndCopiesLittle()
    {
        MapDriver.Fill(_map.Host.Editor, _map.Session, 5000, i => ($"b{i}", new Vector3(i % 100 * 2 - 100, 0, i / 100 * 2 + 10)));
        _map.Box("moved", new(-1, 0, -1), new(1, 2, 1));
        Update();
        var thing = _tree.Things.Single(thing => thing.Item.Name == "moved");
        Assert.True(thing.IsNew);
        thing.IsNew = false;
        var (first, copied) = (thing.FirstPlace, _tree.Copied);
        for (var i = 0; i < 50; i++)
        {
            _map.Do("""{"op":"translate","objects":["moved"],"by":[0.5,0,0.25]}""");
            Assert.Equal(2, Update().Count); // Where it was and where it is.
        }

        Assert.Equal((first, false), (thing.FirstPlace, thing.IsNew));
        var rows = (_tree.Copied - copied) / 50.0;
        output.WriteLine($"{rows:0.0} of {_tree.Numbers.Length / SolidTree.Wide} rows for each step");
        Assert.InRange(rows, 1, 40);
        Compare(200);
    }

    [Fact]
    public void ALargeLevelIsReadyQuickly()
    {
        MapDriver.Fill(_map.Host.Editor, _map.Session, 20_000, i => ($"b{i}", new Vector3(i % 200 * 2 - 200, 0, i / 200 * 2 - 100)));
        _map.Frame();
        var start = Stopwatch.GetTimestamp();
        Update();
        var all = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var times = new List<double>();
        for (var i = 0; i < 40; i++)
        {
            _map.Do("""{"op":"translate","objects":["b70"],"by":[0.5,0,0.25]}""");
            start = Stopwatch.GetTimestamp();
            Update();
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        times.Sort();
        output.WriteLine($"all {all:0.0} ms, one block {times[20]:0.00} ms (95%: {times[38]:0.00}), {_tree.Bytes / 1e6:0.0} MB, {_tree.Places} places");
        Measured.Under(20, times[20], "one block in the tree");
    }

    [Fact]
    public void AVeryLargeLevelHasPlacesFurtherApartAndIsStillWhole()
    {
        _map.Do("""{"op":"create_ground","name":"land","size":[400,400]}""");
        for (var i = 0; i < 20; i++)
        {
            _map.Box($"tower{i}", new Vector3(i % 5 * 40 - 100, 0, i / 5 * 40 - 80), new Vector3(i % 5 * 40 - 80, 60, i / 5 * 40 - 60));
        }

        Compare(100);
        Assert.InRange(_tree.Spacing, 0.75f, 8);
        Assert.InRange(_tree.Things.Sum(thing => thing.Places), 1000, SolidTree.MostPlaces);
        Assert.False(_tree.IsTooMuch);
        var far = _tree.Spacing;
        _map.Do($$"""{"op":"delete","objects":[{{string.Join(',', Enumerable.Range(0, 20).Select(i => $"\"tower{i}\""))}},"land"]}""");
        _map.Box("alone", Vector3.Zero, Vector3.One);
        for (var i = 0; i < 12; i++)
        {
            _map.Do("""{"op":"translate","objects":["alone"],"by":[1,0,0]}""");
            Compare(20);
        }

        Assert.Equal(0.5f, _tree.Spacing);
        Assert.True(far > 0.5f);
    }

    // Whoever finds the light says that it is known, so that what comes later can take it with it.
    [Fact]
    public void LightGoesWithAThingThatGetsOtherPlaces()
    {
        _map.Box("wall", Vector3.Zero, new Vector3(6, 3, 0.2f));
        Update();
        var wall = Assert.Single(_tree.Things);
        Assert.True(wall.IsNew);
        Assert.Null(wall.Old); // It was not there before.
        var (form, first) = (Lit(wall), wall.FirstPlace);

        _map.Do("""{"op":"scale","objects":["wall"],"factor":[1.5,1,1],"pivot":[0,0,0]}""");
        Update();
        Assert.Same(form, wall.Old!.Value.Form);
        Assert.Equal(first, wall.Old!.Value.First);
        Near(form, wall.Form, 3.1f); // A third of it is where nothing was.

        // Not looked at in between, so the light is still that of the first.
        _map.Do("""{"op":"scale","objects":["wall"],"factor":[1.5,1,1],"pivot":[0,0,0]}""");
        Update();
        Assert.Same(form, wall.Old!.Value.Form);

        // All places move further apart.
        form = Lit(wall);
        _map.Box("far", new Vector3(100, 0, 100), new Vector3(400, 1, 400));
        Update();
        Assert.True(_tree.Spacing > 0.5f);
        wall = _tree.Things.Single(thing => thing.Around.Max.X < 50);
        Assert.Same(form, wall.Old!.Value.Form);
        Assert.Null(_tree.Things.Single(thing => thing.Around.Max.X > 50).Old);
        Near(form, wall.Form, 0.5f);

        static SolidForm Lit(SolidThing thing)
        {
            (thing.IsNew, thing.Old) = (false, null);
            return thing.Form;
        }

        static void Near(SolidForm old, SolidForm now, float most)
        {
            var places = OldPlaces.Of(old, now);
            Assert.Equal(now.Places, places.Length);
            for (var i = 0; i < places.Length; i++)
            {
                Assert.InRange(places[i], 0, old.Places - 1);
                var (a, b) = (old.Numbers[(int)old.Numbers[0].Z + places[i]], now.Numbers[(int)now.Numbers[0].Z + i]);
                Assert.Equal(a.W, b.W);
                Assert.InRange(new Vector3(a.X - b.X, a.Y - b.Y, a.Z - b.Z).Length(), 0, most);
            }
        }
    }

    [Fact]
    public void WhatIsGivenBackIsGivenAwayAgain()
    {
        var rooms = new Rooms();
        var taken = new List<(int From, int Length)>();
        for (var i = 0; i < 4000; i++)
        {
            if (taken.Count > 0 && _random.Next(100) < 48)
            {
                var at = _random.Next(taken.Count);
                rooms.Give(taken[at].From, taken[at].Length);
                taken.RemoveAt(at);
            }
            else
            {
                var length = _random.Next(1, 30);
                taken.Add((rooms.Take(length), length));
            }

            Assert.Equal(taken.Sum(room => room.Length), rooms.Used);
        }

        taken.Sort();
        for (var i = 1; i < taken.Count; i++)
        {
            Assert.True(taken[i - 1].From + taken[i - 1].Length <= taken[i].From);
        }

        foreach (var (from, length) in taken)
        {
            rooms.Give(from, length);
        }

        Assert.Equal((0, 0), (rooms.End, rooms.Used));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(300)]
    [InlineData(5000)]
    public void ATreeIsNeverDeeperThanAShaderCanRemember(int count)
    {
        var tree = new BoxTree(14);
        // Ever further apart, which makes the best cuts very uneven.
        tree.Build([.. Enumerable.Range(0, count).Select(i => Around(MathF.Pow(1.02f, Math.Min(i, 2000)) + i % 7))]);
        Assert.InRange(tree.Depth, 0, 14);
        Check();
        for (var i = 0; i < 200; i++)
        {
            tree.Add(Around(200 + i));
            tree.Remove(i % count);
            tree.Add(Around(-i));
        }

        Check();

        void Check()
        {
            // Every box is in all that is above it.
            var waiting = new Stack<int>([tree.Root]);
            while (waiting.TryPop(out var node))
            {
                if (node >= 0)
                {
                    var (left, right) = tree.Below(node);
                    Assert.Equal(tree.BoxOf(node), tree.BoxOf(left).With(tree.BoxOf(right)));
                    waiting.Push(left);
                    waiting.Push(right);
                }
            }
        }

        static TreeBox Around(float x)
        {
            return new TreeBox(new Vector3(x, 0, 0), new Vector3(x + 1, 1, 1));
        }
    }

    // Images of materials come one after the other, and each says another colour.
    [Fact]
    public void AnotherColorChangesOnlyWhatHasTheMaterial()
    {
        Build();
        Update();
        var forms = _tree.Things.ToDictionary(thing => thing.Item, thing => (thing.Form, thing.FirstPlace));
        var (version, copied) = (_tree.Version, _tree.Copied);
        Assert.Empty(Repaint());
        Assert.Equal((version, copied), (_tree.Version, _tree.Copied));

        _painted["planks"] = new SolidLook(new Vector3(0.1f, 0.9f, 0.2f), false, false);
        var shed = _tree.Things.Single(thing => thing.Item.Name == "shed");
        Assert.Equal(shed.Around, Assert.Single(Repaint()));
        Assert.Equal(version + 1, _tree.Version);
        Assert.All(_tree.Things, thing => Assert.Equal(forms[thing.Item], (thing.Form, thing.FirstPlace)));
        Compare(300);

        // One that can be seen through is not in it, and comes back.
        _painted["planks"] = new SolidLook(Vector3.One, false, true);
        Repaint();
        Assert.DoesNotContain(_tree.Things, thing => thing.Item.Name == "shed");
        Compare(300);
        _painted["planks"] = new SolidLook(Vector3.One, true, false);
        Repaint();
        Assert.Contains(_tree.Things, thing => thing.Item.Name == "shed");
        Compare(300);

        // Everything at once, copies too.
        foreach (var material in _map.Map.Scene.Shown.SelectMany(item => item.Materials).Distinct().Where(material => material != "glass").ToList())
        {
            _painted[material] = new SolidLook(new Vector3(_random.NextSingle(), _random.NextSingle(), _random.NextSingle()), false, false);
        }

        Repaint();
        Compare(1000);

        IReadOnlyList<TreeBox> Repaint()
        {
            _map.Frame();
            return _tree.Update(_map.Map.Scene.Shown, LookOf, true);
        }
    }

    // What is large comes in parts, and until it is all there nothing changes.
    [Fact]
    public void WhatIsNewAndLargeIsMadeAFewAtATime()
    {
        _map.Box("first", Vector3.Zero, Vector3.One);
        Update();
        var version = _tree.Version;
        _map.Do("""{"op":"create_ground","name":"land","size":[400,400]}""");
        for (var i = 0; i < 20; i++)
        {
            _map.Box($"tower{i}", new Vector3(i % 5 * 40 - 100, 0, i / 5 * 40 - 80), new Vector3(i % 5 * 40 - 80, 60, i / 5 * 40 - 60));
        }

        _map.Frame();
        var parts = 1;
        while (!Prepare())
        {
            Assert.Equal((version, 1), (_tree.Version, _tree.Things.Count));
            Assert.True(parts++ < 500);
            if (parts == 5)
            {
                _painted["planks"] = new SolidLook(Vector3.UnitX, false, false); // An image has come meanwhile.
            }
        }

        Assert.True(parts > 20, $"{parts} parts");
        Assert.True(Prepare());
        _tree.Update(_map.Map.Scene.Shown, LookOf, true);
        Assert.Equal((version + 1, 22), (_tree.Version, _tree.Things.Count));
        var (spacing, places) = (_tree.Spacing, _tree.Places);
        Assert.True(spacing > 0.5f);
        Compare(200);

        // The same as when it is made at once.
        using var other = new SolidTree(new ThemeTests.FakeGraphics().Factory);
        other.Update(_map.Map.Scene.Shown, LookOf, false);
        Assert.Equal((spacing, places), (other.Spacing, other.Places));

        // What is there already does not wait when it moves.
        _map.Do("""{"op":"translate","objects":["land"],"by":[0,-1,0]}""");
        _map.Frame();
        Assert.True(Prepare());

        bool Prepare()
        {
            return _tree.Prepare(_map.Map.Scene.Shown, LookOf, true, TimeSpan.Zero);
        }
    }

    // Faces of a box with two materials that look the same are one box, until one of them looks different.
    [Fact]
    public void ABoxWithTwoMaterialsIsNoLongerOneWhenTheyDiffer()
    {
        _painted["brick"] = _painted["planks"] = new SolidLook(Vector3.One, false, false);
        _map.Box("box", Vector3.Zero, new Vector3(2, 2, 2));
        _map.Do("""{"op":"set_material","objects":["box"],"material":"brick"}""");
        _map.Do("""{"op":"set_material","objects":["box"],"material":"planks","faces":"up"}""");
        Compare(200);
        _painted["planks"] = new SolidLook(new Vector3(1, 0, 0), false, false);
        _tree.Update(_map.Map.Scene.Shown, LookOf, true);
        Compare(400);
    }

    private void Build()
    {
        _map.Do("""{"op":"create_ground","name":"land","size":[30,20]}""");
        _map.Do("""{"op":"shape_ground","ground":"land","how":"raise","points":[[-7,0,-2]],"size":6,"strength":2}""");
        _map.Do("""{"op":"create_room","name":"house","min":[-3,0,-2.5],"max":[3,3,2.5],"material":"brick"}""");
        _map.Do("""{"op":"create_window","wall":"house.south","at":[1,1,2.5]}""");
        _map.Do("""{"op":"create_door","wall":"house.south","at":[-1.5,1,2.5]}""");
        _map.Do("""{"op":"create_wedge","name":"shed","min":[-3,3.5,-3],"max":[3,4.5,3],"material":"planks"}""");
        _map.Do("""{"op":"create_cylinder","name":"post","min":[5,0,0.1],"max":[6,3,1.1],"sides":24}""");
        _map.Box("x", new Vector3(-9, 0, 5), new Vector3(-8, 1, 6));
        _map.Do("""{"op":"repeat","objects":["x"],"count":4,"step":[2,0,0.5],"name":"row"}""");
        _map.Do("""{"op":"create_cylinder","name":"y","min":[-9,0,-6],"max":[-8,2,-5],"sides":8}""");
        _map.Do("""{"op":"rotate","objects":["y"],"axis":"z","degrees":20}""");
        _map.Do("""{"op":"repeat","objects":["y"],"count":3,"step":[3,0,0],"name":"columns"}""");
        _map.Box("pane", new Vector3(7, 0, -3), new Vector3(7.25f, 3, 3));
        _map.Do("""{"op":"set_material","objects":["pane"],"material":"glass"}""");
        Patient.Until(() => !_map.Map.Scene.IsWaiting, () => _map.Frame());
    }

    private SolidLook LookOf(string material)
    {
        if (_painted.TryGetValue(material, out var painted))
        {
            return painted;
        }

        // Its colour is a number for its name, so whoever finds the wrong solid is noticed.
        var number = material.Aggregate(17, (sum, letter) => (sum * 31 + letter) & 0xffffff);
        return new SolidLook(new Vector3(number >> 16, (number >> 8) & 255, number & 255) / 255f, material == "lamp", material == "glass");
    }

    private IReadOnlyList<TreeBox> Update()
    {
        _map.Frame();
        return _tree.Update(_map.Map.Scene.Shown, LookOf, false);
    }

    private void Compare(int rays)
    {
        Update();
        var all = _map.Map.Scene.Shown.Where(item => item is { HasGeometry: true, IsHidden: false, IsMark: false }).SelectMany(TrianglesOf).ToList();
        var met = 0;
        var around = all.Aggregate(TreeBox.None, (box, one) => box.With(new TreeBox(Vector3.Min(one.A, Vector3.Min(one.B, one.C)), Vector3.Max(one.A, Vector3.Max(one.B, one.C)))));
        for (var i = 0; i < rays; i++)
        {
            // From somewhere in the level or near it to somewhere in it.
            var from = Somewhere(2);
            var way = Vector3.Normalize(Somewhere(0) - from);
            var (near, look) = (float.MaxValue, 0f);
            foreach (var (a, b, c, packed) in all)
            {
                if (Meets(from, way, a, b, c) is { } far && far < near)
                {
                    (near, look) = (far, packed);
                }
            }

            var found = Follow(from, way);
            if (near == float.MaxValue)
            {
                Assert.True(found.Far == float.MaxValue, $"Nothing is there from {from} along {way}, but the tree has something after {found.Far}.");
                continue;
            }

            met++;
            Assert.True(MathF.Abs(found.Far - near) < 2e-3f, $"{near} m from {from} along {way}, the tree says {found.Far}.");
            if (all.Count(one => Meets(from, way, one.A, one.B, one.C) is { } far && far < near + 5e-3f && one.Look != look) == 0)
            {
                Assert.Equal(look, found.Look);
            }

        }

        Assert.True(met >= rays / 4, $"Only {met} of {rays} rays have met something.");

        Vector3 Somewhere(float more)
        {
            var (low, high) = (around.Min - new Vector3(more), around.Max + new Vector3(more));
            return low + (high - low) * new Vector3(_random.NextSingle(), _random.NextSingle(), _random.NextSingle());
        }
    }

    private IEnumerable<(Vector3 A, Vector3 B, Vector3 C, float Look)> TrianglesOf(SceneObject item)
    {
        if (item.Ground is { } ground)
        {
            var look = LookOf(item.GroundMaterial).Packed;
            for (var i = 0; i < ground.East; i++)
            {
                for (var j = 0; j < ground.South; j++)
                {
                    var (a, b, c, d) = (ground.CornerAt(i, j), ground.CornerAt(i + 1, j), ground.CornerAt(i, j + 1), ground.CornerAt(i + 1, j + 1));
                    yield return (a, c, d, look);
                    yield return (a, d, b, look);
                }
            }
        }

        foreach (var face in item.Faces.Where(face => !LookOf(face.Material).IsSeeThrough))
        {
            for (var i = 0; i < face.Triangles.Length; i += 3)
            {
                yield return (Point(i), Point(i + 1), Point(i + 2), LookOf(face.Material).Packed);
            }

            Vector3 Point(int i)
            {
                return item.Points[face.Corners[face.Triangles[i]]];
            }
        }
    }

    private static float? Meets(Vector3 from, Vector3 way, Vector3 a, Vector3 b, Vector3 c, bool isDouble = false)
    {
        var (e, f) = (b - a, c - a);
        var h = Vector3.Cross(way, f);
        var det = Vector3.Dot(e, h);
        if (MathF.Abs(det) < 1e-12f)
        {
            return null;
        }

        var s = from - a;
        var u = Vector3.Dot(s, h) / det;
        var q = Vector3.Cross(s, e);
        var v = Vector3.Dot(way, q) / det;
        var far = Vector3.Dot(f, q) / det;
        return u >= 0 && v >= 0 && (isDouble ? MathF.Max(u, v) : u + v) <= 1 && far > 0 ? far : null;
    }

    // Reads the numbers as SolidShaders.Rays does, but without leaving anything out on the way that is further than what is known. It counts how much a shader would have to remember.
    private (float Far, float Look) Follow(Vector3 start, Vector3 direction)
    {
        var numbers = _tree.Numbers;
        if (numbers.Length == 0 || numbers[0].Y < 0.5f)
        {
            return (float.MaxValue, 0);
        }

        var (best, look) = (float.MaxValue, 0f);
        Step(numbers, (int)numbers[0].X, (int)numbers[0].Y, 0, start, direction, 0);
        return (best, look);

        void Step(ReadOnlySpan<Vector4> n, int at, int kind, int first, Vector3 from, Vector3 way, int depth)
        {
            Assert.InRange(depth, 0, SolidTree.Levels + SolidForm.Levels);
            at += first;
            switch (kind)
            {
                case SolidForm.Inner:
                    for (var i = at; i <= at + 2; i += 2)
                    {
                        if (IsInto(n[i], n[i + 1], from, way))
                        {
                            Step(n, (int)n[i].W, (int)n[i + 1].W, first, from, way, depth + 1);
                        }
                    }

                    break;
                case SolidForm.Copy:
                    var (x, y, z) = (n[at], n[at + 1], n[at + 2]);
                    Step(n, (int)n[at + 3].X, (int)n[at + 3].Y, (int)n[at + 3].Z,
                        new Vector3(Vector3.Dot(Of(x), from) + x.W, Vector3.Dot(Of(y), from) + y.W, Vector3.Dot(Of(z), from) + z.W),
                        new Vector3(Vector3.Dot(Of(x), way), Vector3.Dot(Of(y), way), Vector3.Dot(Of(z), way)), depth);
                    break;
                case SolidForm.Box:
                    var (near, far) = (float.MinValue, float.MaxValue);
                    for (var i = 1; i <= 3; i++)
                    {
                        var (o, d) = (Vector3.Dot(Of(n[at + i]), from - Of(n[at])), Vector3.Dot(Of(n[at + i]), way));
                        var (a, b) = ((-n[at + i].W - o) / d, (n[at + i].W - o) / d);
                        (near, far) = (MathF.Max(near, MathF.Min(a, b)), MathF.Min(far, MathF.Max(a, b)));
                    }

                    var met = near > 0 ? near : far;
                    if (near <= far && met > 0 && met < best)
                    {
                        (best, look) = (met, n[at].W);
                    }

                    break;
                case SolidForm.Triangle:
                    if (Meets(from, way, Of(n[at]), Of(n[at]) + Of(n[at + 1]), Of(n[at]) + Of(n[at + 2]), n[at + 2].W > 0.5f) is { } there && there < best)
                    {
                        (best, look) = (there, n[at].W);
                    }

                    break;
                default:
                    Assert.Fail($"{kind} is nothing that the shader knows.");
                    break;
            }
        }

        static bool IsInto(Vector4 low, Vector4 high, Vector3 from, Vector3 way)
        {
            var (near, far) = (0f, float.MaxValue);
            for (var i = 0; i < 3; i++)
            {
                var (a, b) = ((low[i] - 1e-4f - from[i]) / way[i], (high[i] + 1e-4f - from[i]) / way[i]);
                (near, far) = (MathF.Max(near, MathF.Min(a, b)), MathF.Min(far, MathF.Max(a, b)));
            }

            return near <= far;
        }

        static Vector3 Of(Vector4 four)
        {
            return new Vector3(four.X, four.Y, four.Z);
        }
    }
}
