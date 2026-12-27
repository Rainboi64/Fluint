//
// RepairTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>What repairs problems, what is meant and stays quiet, and that a look near a change finds what a look at all finds.</summary>
public class RepairTests
{
    private const string Crate = """{"op": "create_box", "name": "crate", "min": [0,0,0], "max": [1,1,1], "material": "wood"}""";

    [Fact]
    public void WhatIsInsideOutIsTurned()
    {
        using var level = new Level();
        level.Do(Crate);
        Set(level, "crate", level.Solid("crate").Reversed(SolidOrientation.Outward));
        var finding = Assert.Single(Check(level));
        Assert.Equal(("inside_out", "\"crate\" is inside out."), (finding.Code, finding.Short!.ToString()));
        Repair(level, finding, "Turn it out");
        Assert.Empty(Check(level));
        Assert.Equal(1, level.Solid("crate").SignedVolume(), 5);
        Assert.Equal("nothing_to_do", level.Fail("""{"op": "turn_out", "objects": ["crate"]}""").Code);
        // One that is meant to be seen from inside is right as it is.
        level.Do("""{"op": "flip", "objects": ["crate"]}""");
        Assert.Empty(Check(level));
    }

    [Fact]
    public void SingleSidesThatLookInwardsAreTurned()
    {
        using var level = new Level();
        level.Do(Crate);
        var good = level.Solid("crate");
        var wrong = good.Faces.Take(2).Select(face => face.Id).ToHashSet();
        Set(level, "crate", good.WithFaces(face => wrong.Contains(face.Id) ? face with { Vertices = [.. face.Vertices.Reverse()] } : face));
        var finding = Assert.Single(Check(level));
        Repair(level, finding, "Turn it out");
        Assert.True(level.Check("crate").IsSound);
        Assert.Equal(1, level.Solid("crate").SignedVolume(), 5);
    }

    [Fact]
    public void AnOpenSideIsClosed_WithTheMaterialAround()
    {
        using var level = new Level();
        level.Do($$"""[{{Crate}}, {"op": "delete_faces", "object": "crate", "faces": ["up"]}]""");
        var finding = Assert.Single(Check(level));
        Assert.Equal("open", finding.Code);
        Repair(level, finding, "Close it");
        Assert.True(level.Check("crate").IsSound);
        Assert.Equal(1, level.Solid("crate").SignedVolume(), 5);
        Assert.All(level.Solid("crate").Faces, face => Assert.Equal("wood", face.Material));
    }

    [Fact]
    public void ARingAtTheEndOfAPipeIsClosedAsARing()
    {
        using var level = new Level();
        level.Do("""
                 [{"op": "create_box", "name": "pipe", "min": [0,0,0], "max": [3,1,1]},
                  {"op": "subtract", "objects": ["pipe"], "min": [-1,0.25,0.25], "max": [4,0.75,0.75]}]
                 """);
        var volume = level.Solid("pipe").SignedVolume();
        level.Do("""{"op": "delete_faces", "object": "pipe", "faces": ["east"]}""");
        Repair(level, Assert.Single(Check(level)), "Close it");
        Assert.True(level.Check("pipe").IsSound);
        Assert.Equal(volume, level.Solid("pipe").SignedVolume(), 5);
    }

    [Fact]
    public void TwoOpenSidesThatMeetAreNoPlainOpening()
    {
        using var level = new Level();
        level.Do($$"""[{{Crate}}, {"op": "delete_faces", "object": "crate", "faces": ["up", "east"]}]""");
        var finding = Assert.Single(Check(level));
        Assert.Empty(Repairs(level, finding));
        Assert.Contains("not flat", level.Fail("""{"op": "close_solid", "objects": ["crate"]}""").Message);
        // Two that do not meet are.
        level.Do($$"""[{"op": "delete", "objects": ["crate"]}, {{Crate}}, {"op": "delete_faces", "object": "crate", "faces": ["up", "down"]}]""");
        Repair(level, Assert.Single(Check(level)), "Close it");
        Assert.True(level.Check("crate").IsSound);
    }

    [Fact]
    public void AThinSheetHasNoNote()
    {
        using var level = new Level();
        level.Do($$"""[{{Crate}}, {"op": "delete_faces", "object": "crate", "faces": ["up", "east", "west", "north", "south"]}]""");
        Assert.Null(Assert.Single(Check(level)).Short);
        Assert.Empty(Repairs(level, Check(level)[0]));
    }

    [Fact]
    public void OfTwoEqualOnesTheNewerGoes()
    {
        using var level = new Level();
        level.Do($$"""[{{Crate}}, {"op": "duplicate", "objects": ["crate"]}, {"op": "duplicate", "objects": ["crate"]}]""");
        Assert.Equal(3, Check(level).Count);
        var finding = Check(level)[0];
        Repair(level, finding, "Remove one");
        Assert.Single(level.Document.FindByName("crate"));
        Repair(level, Assert.Single(Check(level)), "Remove one");
        Assert.Equal(["crate"], level.Document.Objects().Select(level.Document.NameOf));
    }

    [Fact]
    public void WhatARepeatShowsIsNotRemovedAsAWhole()
    {
        using var level = new Level();
        level.Do($$"""[{{Crate}}, {"op": "repeat", "objects": ["crate"], "kind": "row", "count": 3, "step": [2,0,0], "name": "row"}, {"op": "create_box", "name": "other", "min": [2,0,0], "max": [3,1,1]}]""");
        var finding = Assert.Single(Check(level));
        Assert.Equal("duplicate", finding.Code);
        Assert.Empty(Repairs(level, finding));
    }

    [Fact]
    public void ARepairThatBringsAnotherProblemIsNotOffered()
    {
        using var level = new Level();
        // Closed, it would be the same as the other one in the same place.
        level.Do($$"""[{{Crate}}, {"op": "duplicate", "objects": ["crate"]}, {"op": "delete_faces", "object": "crate", "faces": ["up"]}]""");
        var finding = Assert.Single(Check(level));
        Assert.Equal("open", finding.Code);
        Assert.Empty(Repairs(level, finding));
        level.Do("""{"op": "translate", "objects": ["crate-1"], "by": [3,0,0]}""");
        Assert.Single(Repairs(level, finding));
    }

    [Fact]
    public void ARepairThatOnlyBringsAnOverlapIsOffered()
    {
        using var level = new Level();
        // An open floor has no inside, so the plant that stands a little too low does not overlap with it. With a closed one it does.
        level.Do("""
                 [{"op": "create_box", "name": "floor", "min": [-4,-0.5,-4], "max": [4,0,4]}, {"op": "delete_faces", "object": "floor", "faces": ["up"]},
                  {"op": "create_box", "name": "plant", "min": [1,-0.25,1], "max": [1.5,1,1.5]}]
                 """);
        Repair(level, Assert.Single(Check(level)), "Close it");
        Assert.Equal("overlap", Assert.Single(Check(level)).Code);
    }

    [Fact]
    public void WhatIsMeantIsQuiet_UndoableAndCopiedAndSaved()
    {
        using var level = new Level();
        level.Do($$"""[{{Crate}}, {"op": "create_box", "name": "beam", "min": [0.5,0.2,0.2], "max": [3,0.4,0.4]}]""");
        Assert.Equal("overlap", Assert.Single(Check(level)).Code);
        level.Do("""{"op": "accept_problem", "problem": "overlap", "objects": ["beam", "crate"]}""");
        Assert.Empty(Check(level));
        Assert.Single(Checker(level).Check(level.Document).Accepted);

        // The two copies overlap in the same way.
        level.Do("""{"op": "duplicate", "objects": ["crate", "beam"], "offset": [0,0,5]}""");
        Assert.Empty(Check(level));
        // A copy of only one of them does not know the other any more.
        level.Do("""{"op": "duplicate", "objects": ["crate"], "offset": [0,0,10]}""");
        Assert.False(level.Document.Registry.Has<AcceptedProblems>(level.Document.Objects()[^1]));

        var other = LevelJson.Deserialize(LevelJson.Serialize(new AcceptedProblems([new AcceptedProblem("overlap", new StableId(3, 4)), new AcceptedProblem("open")])), typeof(AcceptedProblems));
        Assert.Equal(new AcceptedProblems([new AcceptedProblem("overlap", new StableId(3, 4)), new AcceptedProblem("open")]), other);

        level.Do("""{"op": "accept_problem", "problem": "overlap", "objects": ["crate", "beam"], "accepted": false}""");
        Assert.Single(Check(level));
        level.Host.Editor.Undo(level.Session);
        Assert.Empty(Check(level));
        Assert.Equal("too_many", level.Fail("""{"op": "accept_problem", "problem": "overlap", "objects": ["crate", "beam", "crate-1"]}""").Code);
    }

    [Fact]
    public void ALookNearWhatHasChangedFindsWhatALookAtAllFinds()
    {
        using var level = new Level();
        var random = new Random(7);
        level.Do("""[{"op": "create_layer", "name": "roof"}]""");
        var follower = new LevelFollower(level.Document);
        var problems = new LevelProblems(follower.NewCopy());
        for (var step = 0; step < 120; step++)
        {
            foreach (var _ in Enumerable.Range(0, random.Next(1, 4)))
            {
                level.Host.Editor.ExecuteJson(level.Session, Something(level, random)); // Some are refused, such as moving an empty group.
            }

            while (!follower.Read(TimeSpan.FromMilliseconds(0.01)))
            {
            }

            Tell(level, follower, problems);
            Assert.Equal(Level.State(level.Document), Level.State(problems.Document));
            Assert.Equal(All(level), problems.Findings.Select(Name).Order());
        }

        Assert.NotEmpty(problems.Findings);

        static string[] All(Level level)
        {
            return [.. Check(level).Where(finding => finding.Short != null).Select(Name).Distinct().Order()];
        }

        static string Name(LevelFinding finding)
        {
            return $"{finding.Code} {string.Join(' ', finding.About)}";
        }
    }

    [Fact]
    public void AFollowerReadsInSlices_AlsoWhileTheLevelChanges()
    {
        using var level = new Level();
        level.Do($$"""[{{Crate}}, {"op": "duplicate", "objects": ["crate"], "offset": [2,0,0], "count": 500}]""");
        var follower = new LevelFollower(level.Document);
        var slices = 0;
        while (!follower.Read(TimeSpan.Zero))
        {
            if (++slices is 5 or 10)
            {
                level.Do($$"""[{"op": "delete", "objects": ["crate-{{slices}}", "crate-{{400 + slices}}"]}, {"op": "create_box", "name": "new-{{slices}}", "min": [0,5,0], "max": [1,6,1]}]""");
            }
        }

        Assert.True(slices > 10);
        var copy = follower.NewCopy();
        follower.Take().TellTo(copy);
        Assert.Equal(Level.State(level.Document), Level.State(copy));
        Assert.False(follower.HasNews);
        level.Do("""{"op": "translate", "objects": ["crate"], "by": [0,1,0]}""");
        Assert.True(follower.Read(TimeSpan.FromSeconds(1)));
        var news = follower.Take();
        Assert.Single(news.Changed);
        news.TellTo(copy);
        Assert.Equal(Level.State(level.Document), Level.State(copy));
    }

    public static TheoryData<string> Samples => [.. Directory.GetDirectories(Path.Combine(AppContext.BaseDirectory, "samples", "start")).Select(folder => $"start/{Path.GetFileName(folder)}"), "world"];

    /// <summary>Whoever opens a sample for the first time should not read that something is wrong with it. What overlaps on purpose is accepted: open the file, look at it, and use level-accept.</summary>
    [Theory]
    [MemberData(nameof(Samples))]
    public void NoSampleHasAProblem(string sample)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "samples", sample);
        var host = new TestHost(workspace: new LevelWorkspace(folder));
        var count = 0;
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(file => Path.GetExtension(file) is ".level" or ".prefab"))
        {
            var document = host.Documents.Open(Path.GetRelativePath(folder, file).Replace('\\', '/'));
            host.Packet.GetSingleton<IPrefabs>().Update(document);
            Assert.NotEmpty(document.Objects());
            Assert.Empty(document.PrefabProblems());
            var problems = new LevelProblems(document);
            problems.Notice([.. document.Objects().Select(document.IdOf)]);
            while (host.Packet.GetSingleton<ILevelChecker>().Look(problems))
            {
            }

            Assert.Empty(problems.Findings.Select(finding => $"{Path.GetFileName(file)}: {finding.Message}"));
            count++;
        }

        Assert.True(count > 0);
        host.Dispose();
    }

    [Fact]
    public void ARayThatAsksOnlyWhatIsNearHitsWhatOneThatAsksAllHits()
    {
        using var level = new Level();
        var random = new Random(3);
        level.Do("""
                 [{"op": "create_layer", "name": "roof"}, {"op": "create_ground", "name": "hill", "position": [4,0,4], "size": [16,16]},
                  {"op": "create_box", "name": "post", "min": [9,0,9], "max": [9.2,3,9.2]}, {"op": "repeat", "objects": ["post"], "kind": "row", "count": 4, "step": [-2,0,0]}]
                 """);
        for (var i = 0; i < 60; i++)
        {
            level.Host.Editor.ExecuteJson(level.Session, Something(level, random));
        }

        level.Do("""{"op": "arrange", "objects": ["roof"], "hidden": false}"""); // Some are still hidden by themselves.
        var context = new LevelRuleContext(new LevelRuleParts(level.Document), new Dictionary<string, double?>());
        var hits = 0;
        for (var i = 0; i < 1000; i++)
        {
            var from = new Vector3(random.NextSingle() * 10 - 1, random.NextSingle() * 6, random.NextSingle() * 10 - 1);
            var way = i % 3 == 0 ? new Vector3(0, -1, 0) : Vector3.Normalize(new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f));
            var length = random.NextSingle() * 12;
            var margin = new Vector3(0.01f, 0.01f, 0.01f);
            var box = LevelBounds.FromCorners(from, from + way * length);
            var all = level.Host.Queries.Raycast(level.Document, from, way, length);
            Assert.Equal(all, level.Host.Queries.Raycast(level.Document, context.ObjectsIn(new LevelBounds(box.Min - margin, box.Max + margin)), from, way, length));
            hits += all.Count;
        }

        Assert.True(hits > 100, $"{hits}");
    }

    // Something that a person could do, in a small space so that much of it touches.
    private static string Something(Level level, Random random)
    {
        var document = level.Document;
        var objects = document.Objects().Where(entity => document.KindOf(entity) != LevelObjectKind.Layer).ToArray();
        var any = objects.Length == 0 ? "" : document.IdOf(objects[random.Next(objects.Length)]).ToString();
        var solids = objects.Where(entity => document.KindOf(entity) == LevelObjectKind.Solid).Select(entity => document.IdOf(entity).ToString()).ToArray();
        var at = $"{random.Next(6)},{random.Next(3)},{random.Next(6)}";
        return objects.Length < 6 ? $$"""{"op": "create_box", "min": [{{at}}], "size": [2,2,2]}""".Replace("\"size\": [2,2,2]", $"\"max\": [{string.Join(',', at.Split(',').Select(number => int.Parse(number) + 2))}]") : random.Next(9) switch
        {
            0 or 1 => $$"""{"op": "create_box", "min": [{{at}}], "max": [{{string.Join(',', at.Split(',').Select(number => int.Parse(number) + random.Next(1, 3)))}}]}""",
            2 or 3 => $$"""{"op": "translate", "objects": ["{{any}}"], "by": [{{random.Next(-1, 2)}},0,{{random.Next(-1, 2)}}]}""",
            4 when objects.Length > 12 => $$"""{"op": "delete", "objects": ["{{any}}"]}""",
            5 => $$"""{"op": "arrange", "objects": ["{{any}}"], "hidden": {{(random.Next(2) == 0 ? "true" : "false")}}}""",
            6 => $$"""{"op": "arrange", "objects": ["{{any}}"], "layer": "roof"}""",
            7 => $$"""{"op": "arrange", "objects": ["roof"], "hidden": {{(random.Next(2) == 0 ? "true" : "false")}}}""",
            8 when solids.Length > 2 => $$"""{"op": "group", "objects": ["{{solids[0]}}", "{{solids[^1]}}"]}""",
            _ => $$"""{"op": "duplicate", "objects": ["{{any}}"]}"""
        };
    }

    private static void Tell(Level level, LevelFollower follower, LevelProblems problems)
    {
        var news = follower.Take();
        news.TellTo(problems.Document);
        problems.Notice(news.Changed, news.HasPrefabs);
        while (Checker(level).Look(problems))
        {
        }
    }

    private static ILevelChecker Checker(Level level)
    {
        return level.Host.Packet.GetSingleton<ILevelChecker>();
    }

    private static IReadOnlyList<LevelFinding> Check(Level level)
    {
        return Checker(level).Check(level.Document, ["geometry", "duplicate", "overlap"]).Findings;
    }

    private static IReadOnlyList<LevelRepair> Repairs(Level level, LevelFinding finding)
    {
        return Checker(level).RepairsFor(level.Document, [finding])[0];
    }

    private static void Repair(Level level, LevelFinding finding, string title)
    {
        var before = level.State();
        var repair = Assert.Single(Repairs(level, finding));
        Assert.Equal(title, repair.Title.ToString());
        Assert.Equal(before, level.State());
        var steps = level.Session.History.Undo.Count;
        level.Do(repair.Operations);
        Assert.Equal(steps + 1, level.Session.History.Undo.Count);
    }

    // No operation breaks a solid like this. A file from outside can.
    private static void Set(Level level, string name, Solid solid)
    {
        level.Document.Registry.Set(level.Document.FindByName(name).Single(), new SolidShape(solid));
    }
}
