//
// KeepTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Scripts.Tests;

/// <summary>What scripts have done while the level plays becomes a part of it. The test for all of it: afterwards it looks as it did.</summary>
public sealed class KeepTests : IDisposable
{
    // Lifts its object by a setting on every beat.
    private const string Lift = """
        {"fluint_script":1,"beat":0.1}
        {"variable":"Beats","type":"whole"}
        {"name":"beat","box":"beat","then":"count"}
        {"name":"count","box":"increase:Beats","then":"up"}
        {"name":"itself","box":"own-block"}
        {"name":"higher","box":"go","from":{"from":"itself"},"set":{"up":0.5}}
        {"name":"up","box":"move-block","from":{"block":"itself","to":"higher"}}
        """;

    // Makes two houses and a lamp that stand askew, once.
    private const string Build = """
        {"fluint_script":1,"beat":1}
        {"variable":"Built","type":"whole","of":"level"}
        {"name":"start","box":"start","then":"one"}
        {"name":"askew","box":"look-at","set":{"from":[10,0,3],"to":[13,0,7]}}
        {"name":"one","box":"place-prefab","from":{"at":"askew"},"set":{"prefab":"prefabs/house.prefab"},"then":"two"}
        {"name":"two","box":"place-prefab","set":{"prefab":"prefabs/house.prefab","at":[20,0,3]},"then":"lamp"}
        {"name":"tilted","box":"look-at","set":{"from":[30,1,3],"to":[33,4,7]}}
        {"name":"lamp","box":"make-block","from":{"at":"tilted"},"set":{"long":3,"thick":0.7,"deep":0.4,"material":"brass","class":"light"},"then":"count"}
        {"name":"count","box":"increase:Built","set":{"by":3}}
        """;

    private readonly ScriptHost _host = new();
    private readonly ITestOutputHelper _output;

    public KeepTests(ITestOutputHelper output)
    {
        _output = output;
        _host.Write("scripts/lift.script", Lift);
        _host.Write("scripts/build.script", Build);
        Box("wall", 0, "\"material\":\"brick\"");
        Box("roof", 0, "\"material\":\"tiles\"", 1);
        _host.Do("""{"op":"make_prefab","objects":["wall","roof"],"prefab":"house","name":"first"}""");
        _host.Do("""{"op":"delete","objects":["first"]}""");
    }

    private LevelDocument Level => _host.Level;

    private ILevelRunner Clock => _host.Packet.GetSingleton<ILevelRunner>();

    private ILevelScripts Scripts => _host.Packet.GetSingleton<ILevelScripts>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private void Box(string name, float x, string more = "", float y = 0)
    {
        _host.Do(FormattableString.Invariant($$"""{"op":"create_box","name":"{{name}}","min":[{{x}},{{y}},0],"max":[{{x + 1}},{{y + 1}},1]{{(more.Length > 0 ? "," : "")}}{{more}}}"""));
    }

    private void Add(string script, string objects)
    {
        _host.Do($$"""{"op":"add_script","script":"{{script}}","objects":["{{objects}}"]}""");
    }

    private Entity Find(string name)
    {
        return Assert.Single(Level.FindByName(name));
    }

    [Theory]
    [InlineData("row")]
    [InlineData("around")]
    public void AScriptOnARepeatMovesAllOfIt_AndKeptItIsStillARepeat(string on)
    {
        Box("post", 40);
        Box("beam", 40, y: 3);
        _host.Do("""{"op":"repeat","objects":["post"],"count":5,"step":[2,0,0],"name":"row"}""");
        _host.Do("""{"op":"group","objects":["row","beam"],"name":"around"}""");
        Add("scripts/lift.script", on);
        Clock.RunTo(Level, 0.35);
        var (row, post) = (Find("row"), Find("post"));
        var up = Level.Motion.PartOf(post)!.Motion.Moved(Double3.Zero).Y;
        Assert.True(up > 0.9, $"{up}");
        Assert.Equal(up, Level.Motion.PartOf(row)!.Motion.Moved(Double3.Zero).Y, 5);

        var result = Keep();
        Assert.True(result.Ok, result.Error?.Message);
        Assert.True(Level.Registry.Has<Repeat>(row));
        Assert.Equal((float)up, Level.BoundsOf(post)!.Value.Min.Y, 0.001f);
        var others = Level.Repeats.Of(row)!.Bounds!.Value;
        Assert.Equal((float)up, others.Min.Y, 0.001f);
        Assert.Equal((42f, 49f), (MathF.Round(others.Min.X, 2), MathF.Round(others.Max.X, 2)));
    }

    [Fact]
    public void AScriptOnTheFirstMovesOnlyIt_AndKeepShowsWhatWasSeen()
    {
        Box("post", 40);
        _host.Do("""{"op":"repeat","objects":["post"],"count":3,"step":[2,0,0],"name":"row"}""");
        Add("scripts/lift.script", "post");
        Clock.RunTo(Level, 0.35);
        Assert.Null(Level.Motion.PartOf(Find("row")));
        var result = Keep();
        Assert.True(result.Ok, result.Error?.Message);
        Assert.False(Level.Registry.Has<Repeat>(Find("row")));
        Assert.Equal([0f, 0f, 1f], Level.MembersOf(Find("row")).Select(block => MathF.Min(1, MathF.Floor(Level.BoundsOf(block)!.Value.Min.Y * 1.05f))).Order());
    }

    private EditResult Keep(KeepChoice? choice = null)
    {
        return _host.Editor.ExecuteJson(_host.Session, KeepRequest.For(Level, Scripts, choice));
    }

    private void KeepAndStop(KeepChoice? choice = null)
    {
        var result = Keep(choice);
        Assert.True(result.Ok, result.Error?.Message);
        Clock.Stop(Level);
        Assert.Equal((MotionState.Stopped, null), (Level.Motion.State, Level.Motion.Message));
    }

    // ---------------------------------------------------------------------------------------------------------
    // What one sees
    // ---------------------------------------------------------------------------------------------------------

    /// <param name="Look">Materials and class.</param>
    /// <param name="Numbers">All corners in the world, and where they are in the texture.</param>
    private sealed record Seen(string Look, float[] Numbers);

    private List<Seen> Look()
    {
        var (seen, motion) = (new List<Seen>(), Level.Motion);
        foreach (var entity in Level.Objects().Where(entity => Level.KindOf(entity) is not (LevelObjectKind.Group or LevelObjectKind.Layer) && !Level.IsHidden(entity) && !motion.IsCovered(entity)))
        {
            seen.AddRange(Level.PiecesOf(entity).Select(piece => Of(piece, motion.PoseOf(entity, piece.Pose))));
        }

        seen.AddRange(motion.Things.SelectMany(thing => thing.Pieces.Select(piece => Of(piece, thing.Pose.ToWorld(piece.Pose)))));
        return seen;

        static Seen Of(LevelPiece piece, Pose place)
        {
            var numbers = new List<float> { place.Position.X, place.Position.Y, place.Position.Z };
            var look = new List<string> { piece.Role?.ToString() ?? "" };
            if (piece.Solid is { } solid)
            {
                // Where the origin of a block is cannot be seen.
                numbers.Clear();
                foreach (var face in solid.Faces)
                {
                    look.Add(face.Material);
                    var normal = solid.Normal(face);
                    foreach (var corner in solid.Corners(face))
                    {
                        var at = place.ToWorld(corner).ToVector3();
                        var (u, v) = face.Mapping.Project(corner, normal, piece.TexturePose);
                        numbers.AddRange([at.X, at.Y, at.Z, (float)u, (float)v]);
                    }
                }
            }

            return new Seen(string.Join('|', look), [.. numbers]);
        }
    }

    private static void AssertSame(List<Seen> expected, List<Seen> now)
    {
        var left = now.ToList();
        foreach (var one in expected)
        {
            var found = left.FindIndex(other => other.Look == one.Look && other.Numbers.Length == one.Numbers.Length && other.Numbers.Zip(one.Numbers).All(pair => MathF.Abs(pair.First - pair.Second) < 0.005f));
            Assert.True(found >= 0, $"{one.Look} at {string.Join(' ', one.Numbers.Take(5))} is gone. There is: {string.Join("; ", left.Select(other => $"{other.Look} at {string.Join(' ', other.Numbers.Take(5))}"))}");
            left.RemoveAt(found);
        }

        Assert.Empty(left);
    }

    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void WhatScriptsMadeIsInTheLevel_LooksTheSame_AndIsOneStep()
    {
        Box("site", 0);
        Add("build", "site");
        var (before, steps) = (_host.State(), _host.Session.History.Undo.Count);
        Clock.RunTo(Level, 0.5);
        var seen = Look();
        Assert.Equal(1 + 4 + 1, seen.Count);
        Assert.Equal(new KeepCount(3, 1), KeepRequest.Count(Level, Scripts));

        KeepAndStop();
        AssertSame(seen, Look());
        Assert.Equal(steps + 1, _host.Session.History.Undo.Count);
        var group = Find("build");
        Assert.Equal(["house-1", "house-2", "lamp-1"], Level.MembersOf(group).Select(Level.NameOf).Order());
        Assert.Equal(LevelObjectKind.Copy, Level.KindOf(Find("house-1")));
        Assert.Equal("prefabs/house.prefab", Level.Registry.Get<PrefabLink>(Find("house-2")).Path);
        Assert.Equal("light", Level.Registry.Get<EntityClass>(Find("lamp-1")).ClassName);
        Assert.Equal("3", Level.Values.ValueOf("Built"));

        var kept = _host.State();
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        Assert.Equal(before, _host.State());
        Assert.True(_host.Editor.Redo(_host.Session).Ok);
        Assert.Equal(kept, _host.State());
        AssertSame(seen, Look());
    }

    [Fact]
    public void WhatScriptsMovedPaintedAndRemovedStaysSo()
    {
        _host.Write("scripts/change.script", """
            {"fluint_script":1,"beat":1}
            {"name":"start","box":"start","then":"remove"}
            {"name":"gone","box":"find-block","set":{"name":"gone"}}
            {"name":"remove","box":"remove-block","from":{"block":"gone"},"then":"paint"}
            {"name":"painted","box":"find-block","set":{"name":"painted"}}
            {"name":"paint","box":"set-material","from":{"block":"painted"},"set":{"material":"gold"},"then":"class"}
            {"name":"class","box":"set-class","from":{"block":"painted"},"set":{"class":"light"},"then":"turn"}
            {"name":"turned","box":"find-block","set":{"name":"turned"}}
            {"name":"askew","box":"look-at","set":{"from":[10,3,3],"to":[13,5,7]}}
            {"name":"turn","box":"move-block","from":{"block":"turned","to":"askew"}}
            """);
        Box("site", 0);
        Box("gone", 2, "\"material\":\"wood\"");
        Box("painted", 4, "\"material\":\"wood\"");
        Box("turned", 6, "\"material\":\"wood\"");
        Box("same", 8);
        Add("change", "site");
        var before = _host.State();
        Clock.RunTo(Level, 0.1);
        var seen = Look();
        Assert.Equal(4, seen.Count);
        Assert.Equal(new KeepCount(3, 0), KeepRequest.Count(Level, Scripts));
        KeepAndStop();
        AssertSame(seen, Look());
        Assert.Empty(Level.FindByName("gone"));
        Assert.Equal("light", Level.Registry.Get<EntityClass>(Find("painted")).ClassName);
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        Assert.Equal(before, _host.State());
    }

    [Fact]
    public void ACopyThatItsOwnScriptMovesStaysACopy_AndPlaysOnFromThere()
    {
        Box("leaf", 0, "\"material\":\"leaf\"");
        Add("lift", "leaf");
        _host.Do("""{"op":"make_prefab","objects":["leaf"],"prefab":"flower","name":"mine"}""");
        _host.Write("scripts/sow.script", """
            {"fluint_script":1,"beat":1}
            {"name":"start","box":"start","then":"sow"}
            {"name":"sow","box":"place-prefab","set":{"prefab":"prefabs/flower.prefab","at":[7,0,0]}}
            """);
        Box("sower", 20);
        Add("sow", "sower");
        Clock.RunTo(Level, 0.35);
        var seen = Look();
        KeepAndStop();
        AssertSame(seen, Look());
        Assert.Equal((LevelObjectKind.Copy, LevelObjectKind.Copy), (Level.KindOf(Find("mine")), Level.KindOf(Find("flower-1"))));
        Assert.Empty(Level.Motion.Things);

        // It goes on from there, with variables that count from the start. The sower sows once more.
        var height = Level.PoseOf(Find("flower-1")).Position.Y;
        Assert.True(height > 0.9f);
        Clock.RunTo(Level, 0.15);
        Assert.Equal("1", Assert.Single(Scripts.Inspect(Level).Actors, actor => actor.Name.StartsWith("flower-1", StringComparison.Ordinal)).Variables.Single(one => one.Name == "Beats").Value);
        Assert.Equal(new KeepCount(3, 0), KeepRequest.Count(Level, Scripts));

        // What is made in the second run comes into the same group.
        KeepAndStop();
        Assert.Equal(["flower-1", "flower-2"], Level.MembersOf(Find("sow")).Select(Level.NameOf).Order());
        Assert.Equal(height + 0.5f, Level.PoseOf(Find("flower-1")).Position.Y, 3);
    }

    [Fact]
    public void ACopyWithAPartOfItsOwnMindIsAtRestInside_AndThatIsSaid()
    {
        Box("frame", 0);
        Box("door", 2);
        Add("lift", "door");
        _host.Do("""{"op":"make_prefab","objects":["frame","door"],"prefab":"gate","name":"gate"}""");
        var at = Level.PoseOf(Find("gate"));
        Clock.RunTo(Level, 0.25);
        Box("other", 9);
        _host.Write("scripts/away.script", """
            {"fluint_script":1,"beat":1}
            {"name":"start","box":"start","then":"away"}
            {"name":"itself","box":"own-block"}
            {"name":"away","box":"move-block","from":{"block":"itself"},"set":{"to":[9,9,9]}}
            """);
        Add("away", "other");
        Clock.RunTo(Level, 0.45);
        var result = Keep();
        Assert.True(result.Ok, result.Error?.Message);
        Assert.Contains("In gate scripts have moved or changed single parts.", Assert.Single(result.Warnings).ToString());
        Clock.Stop(Level);
        Assert.Equal(at, Level.PoseOf(Find("gate")));
    }

    [Fact]
    public void OnlyWhatIsNamedIsKept()
    {
        Box("site", 0);
        Add("build", "site");
        Box("stone", 2);
        Add("lift", "stone");
        Clock.RunTo(Level, 0.25);
        Assert.Equal(new KeepCount(4, 1), KeepRequest.Count(Level, Scripts));
        Assert.Equal("unknown_object", Keep(new KeepChoice { Objects = ["tower"], Values = false }).Error!.Code);
        Assert.Equal("nothing_to_keep", Keep(new KeepChoice { Objects = ["site"], Values = false }).Error!.Code);

        // By prefab, by script, by a thing of the level, and only the values.
        Assert.True(Keep(new KeepChoice { Objects = ["house"], Values = false }).Ok);
        Assert.Equal(2, Level.MembersOf(Find("build")).Count());
        Assert.Null(Level.Values.All.GetValueOrDefault("Built").Value.Default);
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        Assert.True(Keep(new KeepChoice { Objects = ["build", "stone"], Values = false }).Ok);
        Assert.Equal(3, Level.MembersOf(Find("build")).Count());
        Assert.Equal(1.5f, Level.PoseOf(Find("stone")).Position.Y, 3);
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        KeepAndStop(new KeepChoice { Things = false });
        Assert.Empty(Level.FindByName("build"));
        Assert.Equal("3", Level.Values.ValueOf("Built"));
    }

    [Fact]
    public void ACopyOfOneBlockIsMadeOfWhatItsPrefabSays()
    {
        Box("ball", 0, "\"material\":\"rubber\"");
        _host.Do("""{"op":"make_prefab","objects":["ball"],"prefab":"ball","name":"mine"}""");
        _host.Write("scripts/throw.script", """
            {"fluint_script":1,"beat":1}
            {"name":"start","box":"start","then":"throw"}
            {"name":"throw","box":"place-prefab","set":{"prefab":"prefabs/ball.prefab","at":[7,0,0]}}
            """);
        Box("site", 20);
        Add("throw", "site");
        Clock.RunTo(Level, 0.1);
        Assert.All(Assert.Single(Level.Motion.Things).Pieces.Single().Solid!.Faces, face => Assert.Equal("rubber", face.Material));
    }

    [Fact]
    public void NothingChangedIsNothingToKeep()
    {
        _host.Write("scripts/idle.script", """
            {"fluint_script":1,"beat":1}
            {"variable":"Own","type":"whole"}
            {"name":"start","box":"start","then":"count"}
            {"name":"count","box":"increase:Own"}
            """);
        Box("stone", 2);
        Add("idle", "stone");
        Assert.Equal("not_running", Keep().Error!.Code);
        Clock.RunTo(Level, 0.1);
        Assert.Equal(default, KeepRequest.Count(Level, Scripts));
        Assert.Equal("nothing_to_keep", Keep().Error!.Code);
    }

    [Fact]
    public void WhatIsKeptIsInTheFile()
    {
        Box("site", 0);
        Add("build", "site");
        Clock.RunTo(Level, 0.5);
        var seen = Look();
        KeepAndStop();
        var (state, documents) = (_host.State(), _host.Packet.GetSingleton<ILevelDocuments>());
        documents.Save(Level, "levels/kept.level", true);
        var again = documents.Open("levels/kept.level");
        Assert.Equal(Level.Objects().Select(Level.NameOf).Order(), again.Objects().Select(again.NameOf).Order());
        Assert.Equal(state.Length, _host.State().Length);
        Assert.Equal(seen.Count, again.Objects().Where(entity => again.KindOf(entity) != LevelObjectKind.Group).Sum(entity => again.PiecesOf(entity).Count()));
    }

    [Fact]
    public void ThousandsOfThingsAreKeptQuickly()
    {
        const int count = 5000;
        _host.Write("scripts/many.script", """
            {"fluint_script":1,"beat":1}
            {"name":"start","box":"start","then":"each"}
            {"name":"places","box":"points-along","set":{"points":[[0,0,30],[LAST,0,30]],"every":2}}
            {"name":"each","box":"for-each","from":{"list":"places"},"then":{"each":"make"}}
            {"name":"make","box":"place-prefab","from":{"at":"each.item"},"set":{"prefab":"prefabs/house.prefab"}}
            """.Replace("LAST", $"{count * 2 - 2}"));
        Box("site", 0);
        Add("many", "site");
        Clock.RunTo(Level, 0.1);
        Assert.Null(Level.Motion.Message);
        var made = KeepRequest.Count(Level, Scripts).Things;
        Assert.InRange(made, count - 1, count + 1);
        var clock = Stopwatch.StartNew();
        var result = Keep();
        var kept = clock.Elapsed;
        Assert.True(result.Ok, result.Error?.Message);
        Clock.Stop(Level);
        var stopped = clock.Elapsed - kept;
        Assert.Equal(made, Level.MembersOf(Find("many")).Count());
        clock.Restart();
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        _output.WriteLine($"{made} copies: keep {kept.TotalMilliseconds:0} ms, stop {stopped.TotalMilliseconds:0} ms, undo {clock.Elapsed.TotalMilliseconds:0} ms");
        Assert.True(kept.TotalSeconds < 5, $"It took {kept}.");
    }
}
