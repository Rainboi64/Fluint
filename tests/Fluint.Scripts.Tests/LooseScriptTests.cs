//
// LooseScriptTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Fluint.Layer.Configuration;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>What scripts make, move and let go of, together with what is loose.</summary>
public sealed class LooseScriptTests : IDisposable
{
    private readonly ScriptHost _host = new();

    private LevelDocument Level => _host.Level;

    private LevelMotion Motion => Level.Motion;

    private ILevelRunner Clock => _host.Packet.GetSingleton<ILevelRunner>();

    private ILooseThings Loose => _host.Packet.GetSingleton<ILooseThings>();

    private ILevelScripts Scripts => _host.Packet.GetSingleton<ILevelScripts>();

    public LooseScriptTests()
    {
        Box("floor", -20, -1, -20, 20, 0, 20);
        Box("post", 15, 0, 15, 16, 1, 16); // Only there to have a script.
    }

    public void Dispose()
    {
        _host.Dispose();
    }

    private void Do(params string[] operations)
    {
        _host.Do($"[{string.Join(',', operations)}]");
    }

    private void Box(string name, float x, float y, float z, float toX, float toY, float toZ, string more = "")
    {
        _host.Do(FormattableString.Invariant($$$"""{"op":"create_box","name":"{{{name}}}","min":[{{{x}}},{{{y}}},{{{z}}}],"max":[{{{toX}}},{{{toY}}},{{{toZ}}}]{{{more}}}}"""));
    }

    private void Script(string name, string on, params string[] lines)
    {
        _host.Write($"scripts/{name}.script", string.Join('\n', lines.Prepend("""{"fluint_script":1,"beat":0.05}""")));
        _host.Do($$$"""{"op":"add_script","script":"{{{name}}}","objects":["{{{on}}}"]}""");
    }

    private float Height(string name)
    {
        return Place(name).Position.Y;
    }

    private Pose Place(string name)
    {
        if (Motion.Things.FirstOrDefault(thing => thing.Name == name) is { } thing)
        {
            return thing.Pose;
        }

        var entity = Assert.Single(Level.FindByName(name));
        return Motion.PoseOf(entity, Level.PoseOf(entity));
    }

    private string Value(string script, string variable)
    {
        return Assert.Single(Assert.Single(Scripts.Inspect(Level).Actors, actor => actor.Script == $"scripts/{script}.script").Variables, one => one.Name == variable).Value;
    }

    private static string Place(double x, double y, double z)
    {
        return string.Create(CultureInfo.InvariantCulture, $"[{x},{y},{z}]");
    }

    // Two bricks that are marked, and a base that is not.
    private void WriteBricks(string more = "", string bricks = "\"left\",\"right\"")
    {
        Do("""{"op":"create_box","name":"base","min":[-1,0,-0.5],"max":[1,0.5,0.5]}""", """{"op":"create_box","name":"left","min":[-0.9,0.5,-0.25],"max":[-0.1,1,0.25]}""",
            """{"op":"create_box","name":"right","min":[0.1,0.5,-0.25],"max":[0.9,1,0.25]}""", """{"op":"set_loose","objects":["left","right"]}""");
        if (more.Length > 0)
        {
            _host.Do(more);
        }

        Do($$$"""{"op":"make_prefab","prefab":"bricks","objects":["base",{{{bricks}}}],"name":"bricks"}""", """{"op":"delete","objects":["bricks"]}""");
    }

    [Fact]
    public void WhatAScriptPlaces_FeelsTheAir()
    {
        // The same thing twice: one is there from the start, a script places the other one.
        _host.Write("materials/light.material", """{ "fluint_material": 1, "matter": { "density": 20 } }""");
        Box("crate", -0.5f, 100, -0.5f, 0.5f, 101, 0.5f, ""","material":"light" """);
        Do("""{"op":"set_loose","objects":["crate"]}""", """{"op":"make_prefab","prefab":"crate","objects":["crate"],"name":"first"}""", """{"op":"set_air"}""");
        Script("drop", "post", """{"name":"start","box":"start","then":"new"}""", $$$"""{"name":"new","box":"place-prefab","set":{"prefab":"prefabs/crate.prefab","at":{{{Place(5, 100.5, 0)}}},"called":"second"}}""");
        Clock.RunTo(Level, 3);
        var made = Assert.Single(Motion.Things, thing => thing.Name.StartsWith("second", StringComparison.Ordinal));
        // Without air both would have fallen 44 m.
        Assert.InRange(100.5 - Height("first"), 25, 38);
        Assert.Equal(Height("first"), made.Pose.Position.Y, 1.0);
    }

    [Fact]
    public void WhatIsLoose_LiesOnWhatAScriptHasMade()
    {
        Script("table", "post", """{"name":"start","box":"start","then":"table"}""", $$$"""{"name":"table","box":"make-block","set":{"at":{{{Place(0, 1, 0)}}},"long":0.5,"thick":3}}""");
        Box("crate", -0.5f, 3, -0.5f, 0.5f, 4, 0.5f);
        _host.Do("""{"op":"set_loose","objects":["crate"]}""");
        Clock.RunTo(Level, 3);
        Assert.Equal(2, Height("crate"), 0.02);
        Clock.Stop(Level);
        Assert.Equal(3.5f, Height("crate"), 0.001);
    }

    [Fact]
    public void RoundPiecesThatAScriptLetsFall_LieOnTheFloor()
    {
        Do("""{"op":"create_cylinder","name":"disc","min":[-0.8,0,-0.8],"max":[0.8,0.1,0.8],"sides":64}""",
            """{"op":"create_cylinder","name":"drum","min":[-0.4,0.1,-0.4],"max":[0.4,1.1,0.4],"sides":128}""", """{"op":"group","objects":["disc","drum"],"name":"all"}""",
            """{"op":"set_loose","objects":["all"],"apart":true}""", """{"op":"make_prefab","prefab":"round","objects":["all"],"name":"round"}""",
            """{"op":"delete","objects":["round"]}""");
        Script("fall", "post", """{"name":"start","box":"start","then":"fall"}""", $$$"""{"name":"fall","box":"place-prefab","set":{"prefab":"prefabs/round.prefab","at":{{{Place(0, 0.5, 0)}}}}}""");
        Clock.RunTo(Level, 8);
        var things = Motion.Things.Where(thing => thing.Pieces.Length > 0).ToList();
        Assert.Equal(2, things.Select(thing => thing.FallsWith).Distinct().Count());
        Assert.Equal(0, Loose.Inspect(Level).Awake);
        var lowest = things.SelectMany(thing => thing.Pieces.SelectMany(piece => piece.Solid!.Vertices.Select(vertex => thing.Pose.ToWorld(piece.Pose.ToWorld(vertex.Position)).Y))).Min();
        Assert.Equal(0, lowest, 0.01);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGroupThatFallsAsOnePiece_IsOnePieceInItsPrefabToo(bool isPushed)
    {
        // Only together they stand on the leg.
        Do("""{"op":"create_box","name":"leg","min":[-0.5,0,-0.5],"max":[0.5,1,0.5]}""", """{"op":"create_box","name":"top","min":[-0.5,1,-0.5],"max":[1.2,1.2,0.5]}""",
            """{"op":"group","objects":["leg","top"],"name":"all"}""", """{"op":"set_loose","objects":["all"]}""",
            """{"op":"make_prefab","prefab":"table","objects":["all"],"name":"table"}""", """{"op":"delete","objects":["table"]}""");
        Script("fall", "post", $$$"""{"name":"start","box":"start","then":"fall"}""",
            $$$"""{"name":"fall","box":"place-prefab","set":{"prefab":"prefabs/table.prefab","at":{{{Place(0, 0.5, 0)}}}}{{{(isPushed ? ""","then":"push" """ : "")}}}}""",
            """{"name":"push","box":"push","from":{"block":"fall","along":"up"},"set":{"strength":3}}""", """{"name":"up","box":"turn","set":{"from":[0,0,0],"tilt":-90}}""");
        Clock.RunTo(Level, 5);
        Assert.Null(Motion.Message);
        Assert.Equal("fall-1", Assert.Single(Motion.Things).Name);
        Assert.Equal((1, 0), (Loose.Inspect(Level).Things, Loose.Inspect(Level).Awake));

        // And it is kept as what it was: one loose copy, that lies as it lay when it plays again.
        var before = Place("fall-1");
        Assert.Equal(0, before.Position.Y, 0.01);
        _host.Do(KeepRequest.For(Level, Scripts));
        Clock.Stop(Level);
        _host.Do("""{"op":"remove_script","objects":["post"],"script":"fall"}""");
        var kept = Assert.Single(Level.Objects(), Level.Registry.Has<Loose>);
        Assert.True(Level.Registry.Has<PrefabLink>(kept));
        Clock.RunTo(Level, 1);
        Assert.Equal(1, Loose.Inspect(Level).Things);
        Assert.InRange((Place(Level.NameOf(kept)).Position - before.Position).Length(), 0, 0.003);
    }

    [Fact]
    public void WhatIsTakenAway_HoldsNothingAnyMore()
    {
        Script("away", "post", """{"name":"later","box":"beat","set":{"every":2},"then":"gone"}""", """{"name":"gone","box":"remove-block","from":{"block":"it"}}""",
            """{"name":"it","box":"find-block","set":{"name":"table"}}""");
        Box("table", -1, 0, -1, 1, 2, 1);
        Box("crate", -0.5f, 2, -0.5f, 0.5f, 3, 0.5f);
        _host.Do("""{"op":"set_loose","objects":["crate"]}""");
        Clock.RunTo(Level, 1.9);
        var before = Height("crate");
        Clock.RunTo(Level, 4);
        Assert.Equal(before - 2, Height("crate"), 0.02);
    }

    [Theory]
    [InlineData(0.01)]
    [InlineData(0.05)]
    [InlineData(0.1)]
    public void WhatAScriptHasMadeAndMoves_PushesWithItsRealSpeed(double beat)
    {
        // Two metres in a second, however often it moves.
        var step = (2 * beat).ToString(CultureInfo.InvariantCulture);
        Script("ram", "post", """{"variable":"Ram","type":"block"}""", """{"name":"start","box":"start","then":"make"}""",
            $$$"""{"name":"make","box":"make-block","set":{"at":{{{Place(-4, 0.1, 0)}}},"long":1,"thick":1},"then":"keep"}""", """{"name":"keep","box":"set:Ram","from":{"to":"make.block"}}""",
            $$$"""{"name":"beat","box":"beat","set":{"every":{{{beat.ToString(CultureInfo.InvariantCulture)}}}},"then":"push"}""", """{"name":"ram","box":"get:Ram"}""", """{"name":"at","box":"get:Ram"}""",
            $$$"""{"name":"there","box":"go","from":{"from":"at"},"set":{"right":{{{step}}}}}""", """{"name":"push","box":"move-block","from":{"block":"ram","to":"there"}}""");
        Box("crate", -1, 0, -0.5f, 0, 1, 0.5f);
        _host.Do("""{"op":"set_loose","objects":["crate"]}""");
        Script("feel", "crate", """{"variable":"Hard","type":"number"}""", """{"variable":"Hits","type":"whole"}""", """{"name":"hit","box":"touched","set":{"hard":0.5},"then":"count"}""",
            """{"name":"count","box":"increase:Hits","then":"keep"}""", """{"name":"keep","box":"set:Hard","from":{"to":"hit.hard"}}""");
        Clock.RunTo(Level, 3);
        Assert.Null(Motion.Message);
        Assert.Equal(3 - 2 * beat, Place("crate").Position.X, 0.06); // As far as the ram has come, which is one beat behind.
        Assert.InRange(double.Parse(Value("feel", "Hard"), CultureInfo.InvariantCulture), 1.7, 2.3);
        Assert.Equal("1", Value("feel", "Hits"));
    }

    [Fact]
    public void ACopy_IsLooseFromTheStart_WhereItsPrefabSaysSo()
    {
        WriteBricks();
        Script("place", "post", """{"name":"start","box":"start","then":"put"}""", $$$"""{"name":"put","box":"place-prefab","set":{"prefab":"prefabs/bricks.prefab","at":{{{Place(0, 4, 0)}}}}}""");
        Clock.RunTo(Level, 0.02);
        Assert.Equal(3, Motion.Things.Count);
        Assert.Equal(2, Motion.LooseThings);
        Clock.RunTo(Level, 2);

        // The base stays in the air, and the bricks lie on it: they were on it when they were made.
        Assert.Equal(4.25f, Height("put-1/base"), 0.001);
        Assert.Equal(4.75f, Height("put-1/left"), 0.005);
        var report = Loose.Inspect(Level);
        Assert.Equal((2, 0), (report.Things, report.Awake));
        Assert.Empty(report.Problems);
        Clock.Stop(Level);
        Assert.Empty(Motion.Things);
        Assert.Equal(0, Motion.LooseThings);
    }

    [Fact]
    public void AScriptLetsACopyFallApart_PushesIt_AndReadsHowFastItIs()
    {
        WriteBricks("""{"op":"set_loose","objects":["left","right"],"loose":false}""");
        Script("break", "post", """{"variable":"It","type":"block"}""", """{"variable":"Fast","type":"number"}""", """{"variable":"Loose","type":"truth"}""", """{"name":"start","box":"start","then":"put"}""",
            $$$"""{"name":"put","box":"place-prefab","set":{"prefab":"prefabs/bricks.prefab","at":{{{Place(0, 0, 0)}}}},"then":"keep"}""", """{"name":"keep","box":"set:It","from":{"to":"put"}}""", """{"name":"it","box":"get:It"}""",
            """{"name":"later","box":"beat","set":{"every":1},"then":"apart"}""", """{"name":"apart","box":"set-loose","from":{"block":"it"},"set":{"apart":true},"then":"push"}""",
            """{"name":"push","box":"push","from":{"block":"it","along":"up"},"set":{"strength":6}}""", """{"name":"up","box":"turn","set":{"from":[0,0,0],"tilt":-90}}""");
        Clock.RunTo(Level, 0.9);
        Assert.Single(Motion.Things);
        Assert.Equal(0, Motion.LooseThings);
        Clock.RunTo(Level, 1.25);
        Assert.Null(Motion.Message);
        Assert.Equal(3, Motion.LooseThings);
        Assert.All(Motion.Things, thing => Assert.InRange(thing.Speed.Y, 3, 4.5f));
        Assert.InRange(Height("put-1/left"), 1.7f, 2.2f);
    }

    [Fact]
    public void AScriptTakesHoldOfSomethingLoose_AndMovesIt_AndLetsGo()
    {
        Box("crate", -0.5f, 5, -0.5f, 0.5f, 6, 0.5f);
        _host.Do("""{"op":"set_loose","objects":["crate"]}""");
        Script("hold", "crate", """{"variable":"Beats","type":"whole"}""", """{"name":"beat","box":"beat","set":{"every":0.5},"then":"count"}""", """{"name":"count","box":"increase:Beats","then":"which"}""",
            """{"name":"beats","box":"get:Beats"}""", """{"name":"first","box":"equal","from":{"a":"beats"},"set":{"b":1}}""", """{"name":"which","box":"if","from":{"is":"first"},"then":{"yes":"hold","no":"second"}}""",
            """{"name":"hold","box":"set-loose","set":{"loose":false},"then":"move"}""", $$$"""{"name":"move","box":"move-block","set":{"to":{{{Place(3, 4, 0)}}}}}""",
            """{"name":"is second","box":"equal","from":{"a":"beats"},"set":{"b":3}}""", """{"name":"second","box":"if","from":{"is":"is second"},"then":{"yes":"let go"}}""", """{"name":"let go","box":"set-loose"}""");
        Clock.RunTo(Level, 0.4);
        Assert.InRange(Height("crate"), 4.5f, 5.4f);
        Clock.RunTo(Level, 1.4);
        Assert.Null(Motion.Message);
        Assert.Equal(new Vector3(3, 4, 0), Place("crate").Position);
        Assert.Equal(0, Loose.Inspect(Level).Things);
        Clock.RunTo(Level, 4);
        Assert.Equal(0.5f, Height("crate"), 0.01);
        Assert.Equal(1, Loose.Inspect(Level).Things);
        Assert.InRange(Place("crate").Position.X, 2.9f, 3.1f);
    }

    [Fact]
    public void MovingSomethingLoose_IsAMistakeWithAClearMessage()
    {
        Script("wrong", "post", """{"variable":"It","type":"block"}""", """{"name":"start","box":"start","then":"make"}""", $$$"""{"name":"make","box":"make-block","set":{"at":{{{Place(0, 3, 0)}}}},"then":"loose"}""",
            """{"name":"loose","box":"set-loose","from":{"block":"make.block"},"then":"keep"}""", """{"name":"keep","box":"set:It","from":{"to":"make.block"}}""", """{"name":"it","box":"get:It"}""",
            """{"name":"beat","box":"beat","then":"move"}""", """{"name":"move","box":"move-block","from":{"block":"it"},"set":{"to":[0,5,0]}}""");
        var exception = Assert.Throws<LevelEditException>(() => Clock.RunTo(Level, 1));
        Assert.Contains("It is loose", exception.Message, StringComparison.Ordinal);
        Assert.Contains("move", exception.Message, StringComparison.Ordinal);
    }

    // Two prefabs that hear touches: whoever is hit counts it.
    private void WriteFeeling(string prefab, bool isLoose)
    {
        _host.Write("scripts/feel.script", """
            {"fluint_script":1,"beat":0.05}
            {"variable":"Hits","type":"whole"}
            {"variable":"From","type":"text"}
            {"variable":"Hard","type":"number"}
            {"name":"hit","box":"touched","then":"count"}
            {"name":"count","box":"increase:Hits","then":"who"}
            {"name":"about","box":"about-block","from":{"block":"hit.from"}}
            {"name":"who","box":"set:From","from":{"to":"about.name"},"then":"hard"}
            {"name":"hard","box":"set:Hard","from":{"to":"hit.hard"}}
            """);
        Do("""{"op":"create_box","name":"body","min":[-0.5,0,-0.5],"max":[0.5,1,0.5]}""", """{"op":"add_script","script":"feel","objects":["body"]}""");
        if (isLoose)
        {
            _host.Do("""{"op":"set_loose","objects":["body"]}""");
        }

        Do($$$"""{"op":"make_prefab","prefab":"{{{prefab}}}","objects":["body"],"name":"{{{prefab}}}"}""", $$$"""{"op":"delete","objects":["{{{prefab}}}"]}""");
    }

    [Fact]
    public void AHit_IsToldToBoth_Once()
    {
        WriteFeeling("ball", true);
        WriteFeeling("block", false);
        Script("both", "post", """{"name":"start","box":"start","then":"stand"}""", $$$"""{"name":"stand","box":"place-prefab","set":{"prefab":"prefabs/block.prefab","at":{{{Place(0, 0.05, 0)}}}},"then":"fall"}""",
            $$$"""{"name":"fall","box":"place-prefab","set":{"prefab":"prefabs/ball.prefab","at":{{{Place(0, 3, 0)}}}}}""");
        Clock.RunTo(Level, 4);
        var actors = Scripts.Inspect(Level).Actors.Where(actor => actor.Script == "scripts/feel.script").ToList();
        Assert.Equal(["stand-1/body", "fall-1/body"], actors.Select(actor => actor.Name));
        var (block, ball) = (actors[0].Variables.ToDictionary(one => one.Name, one => one.Value), actors[1].Variables.ToDictionary(one => one.Name, one => one.Value));
        Assert.Equal("1", block["Hits"]);
        Assert.Equal("1", ball["Hits"]);
        Assert.Equal("\"fall-1\"", block["From"]);
        Assert.Equal("\"stand-1\"", ball["From"]);
        Assert.InRange(double.Parse(ball["Hard"], CultureInfo.InvariantCulture), 6, 6.6);
        Assert.Equal(ball["Hard"], block["Hard"]);
    }

    private void Fountain(int each, double every)
    {
        Script("fountain", "post", """{"variable":"Which","type":"whole"}""", $$$"""{"name":"beat","box":"beat","set":{"every":{{{every.ToString(CultureInfo.InvariantCulture)}}}},"then":"all"}""",
            $$$"""{"name":"all","box":"repeat","set":{"times":{{{each}}}},"then":{"each":"make"}}""", """{"name":"x","box":"times","from":{"a":"all"},"set":{"b":0.6}}""", """{"name":"at","box":"go","from":{"right":"x"},"set":{"from":[0,0,0],"up":3,"ahead":1}}""",
            """{"name":"make","box":"make-block","from":{"at":"at"},"set":{"long":0.4,"thick":0.4},"then":"loose"}""", """{"name":"loose","box":"set-loose","from":{"block":"make.block"},"then":"push"}""",
            """{"name":"push","box":"push","from":{"block":"make.block","along":"to"},"set":{"strength":4,"tumble":1}}""", """{"name":"to","box":"turn","from":{"around":"x"},"set":{"from":[0,0,0],"tilt":-60}}""");
    }

    [Fact]
    public void TheSameRunTwice_IsTheSame_OnAnyNumberOfCores()
    {
        Fountain(8, 0.25);
        var found = new List<string>();
        foreach (var (cores, stops) in new[] { (1, 1), (8, 1), (8, 40) })
        {
            ScriptHost.Cores = cores;
            // Whether pictures are drawn on the way makes no difference.
            for (var i = 1; i <= stops; i++)
            {
                Clock.RunTo(Level, 4.0 * i / stops);
            }

            found.Add(string.Join('\n', Motion.Things.Select(thing => string.Create(CultureInfo.InvariantCulture, $"{thing.Name} {thing.Pose.Position.X:R} {thing.Pose.Position.Y:R} {thing.Pose.Position.Z:R} {thing.Pose.Rotation.W:R} {thing.Speed.Y:R}"))));
            Clock.Stop(Level);
        }

        Assert.Equal(128, found[0].Split('\n').Length);
        Assert.Equal(found[0], found[1]);
        Assert.Equal(found[0], found[2]);
    }

    [Fact]
    public void ThereIsALimit_WithAClearMessage()
    {
        Fountain(20, 0.05);
        const int most = 200;
        _host.Packet.GetSingleton<IConfigurationManager>().Get<RunLimits>().LoosePieces = most;
        var exception = Assert.Throws<LevelEditException>(() => Clock.RunTo(Level, 60));
        Assert.Contains($"At most {most}", exception.Message, StringComparison.Ordinal);
        Assert.True(Motion.LooseThings <= most);
        Clock.Stop(Level);
    }

    [Fact]
    public void AnEditInTheMiddle_GoesOnWithWhatScriptsHaveMade()
    {
        Fountain(3, 0.5);
        Clock.RunTo(Level, 1.2);
        var before = Motion.Things.ToDictionary(thing => thing.Name, thing => (thing.Pose, thing.Speed));
        Box("wall", 8, 0, 8, 9, 3, 9);
        Clock.RunTo(Level, 1.2 + LevelMotion.TimeStep);
        Assert.Null(Motion.Message);
        Assert.All(Motion.Things.Where(thing => before.ContainsKey(thing.Name)), thing =>
        {
            var (pose, speed) = before[thing.Name];
            Assert.InRange((thing.Pose.Position - pose.Position).Length(), 0, speed.Length() * 0.01 + 0.002);
        });
    }

    // A copy that falls apart: a base, and two bricks of which each is a piece, or both together one.
    private void Break(bool isApart, bool isInLevel, double strength = 3)
    {
        WriteBricks(isApart ? "" : """[{"op":"group","objects":["left","right"],"name":"pair"},{"op":"set_loose","objects":["left","right"],"loose":false},{"op":"set_loose","objects":["pair"]}]""", isApart ? "\"left\",\"right\"" : "\"pair\"");
        if (isInLevel)
        {
            _host.Do("""{"op":"place_copy","prefab":"bricks","name":"mine","position":[0,0,0]}""");
        }

        Script("break", "post", """{"variable":"It","type":"block"}""", $$$"""{"name":"start","box":"start","then":"{{{(isInLevel ? "keep" : "put")}}}"}""",
            """{"name":"put","box":"place-prefab","set":{"prefab":"prefabs/bricks.prefab","at":[0,0,0]},"then":"keep"}""", """{"name":"mine","box":"find-block","set":{"name":"mine"}}""",
            $$$"""{"name":"keep","box":"set:It","from":{"to":"{{{(isInLevel ? "mine" : "put")}}}"},"then":"wait"}""", """{"name":"wait","box":"tell","set":{"message":"now","itself":true,"after":0.2}}""",
            """{"name":"it","box":"get:It"}""", $$$"""{"name":"now","box":"told","set":{"message":"now"},"then":"{{{(isInLevel ? "apart" : "push")}}}"}""",
            """{"name":"apart","box":"set-loose","from":{"block":"it"},"set":{"apart":true},"then":"push"}""",
            $$$"""{"name":"push","box":"push","from":{"block":"it","along":"up"},"set":{"strength":{{{strength.ToString(CultureInfo.InvariantCulture)}}},"tumble":0.4}}""", """{"name":"up","box":"turn","set":{"from":[0,0,0],"tilt":-60}}""");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopyThatFellApart_IsKeptAsItsPieces_InOneStep(bool isInLevel)
    {
        Break(true, isInLevel);
        Clock.RunTo(Level, 6);
        var places = Motion.Things.ToDictionary(thing => thing.Name, thing => thing.Pose);
        Assert.Equal(3, places.Count);
        var report = Scripts.ChangesIn(Level);
        Assert.Equal(isInLevel ? 4 : 3, report.Count);
        Assert.Equal(3, KeepRequest.Count(Level, Scripts).Things);
        var steps = _host.Session.History.Undo.Count;
        _host.Do(KeepRequest.For(Level, Scripts));
        Clock.Stop(Level);
        Assert.Equal(steps + 1, _host.Session.History.Undo.Count);
        var name = isInLevel ? "mine" : "put-1";
        foreach (var piece in new[] { "base", "left", "right" })
        {
            var kept = Assert.Single(Level.FindByName($"{piece}-1"));
            var (pose, before) = (Level.PoseOf(kept), places[$"{name}/{piece}"]);
            Assert.InRange((pose.Position - before.Position).Length(), 0, 1e-5);
            Assert.Equal(1, Math.Abs(Quaternion.Dot(pose.Rotation, before.Rotation)), 1e-5);
            Assert.Equal(isInLevel || piece != "base", Level.Registry.Has<Loose>(kept));
        }

        Assert.Empty(Level.FindByName("mine"));
        Assert.DoesNotContain(Level.Objects(), entity => Level.Registry.Has<PrefabLink>(entity));
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        Assert.Empty(Level.FindByName("left-1"));
        Assert.Equal(isInLevel ? 1 : 0, Level.FindByName("mine").Count);
    }

    [Fact]
    public void WhatFallsAsOnePiece_IsKeptAsALooseGroup()
    {
        Break(false, false);
        Clock.RunTo(Level, 6);
        _host.Do(KeepRequest.For(Level, Scripts));
        Clock.Stop(Level);
        var pair = Assert.Single(Level.FindByName("pair-1"));
        Assert.True(Level.Registry.Has<Loose>(pair));
        Assert.Equal(["left-1", "right-1"], Level.MembersOf(pair).Select(Level.NameOf).Order());
        Assert.All(Level.MembersOf(pair), member => Assert.False(Level.Registry.Has<Loose>(member)));

        // It lies as it lay, also when it plays again.
        _host.Do("""{"op":"remove_script","objects":["post"],"script":"break"}""");
        var before = Height("left-1");
        Clock.RunTo(Level, 1);
        Assert.Equal(before, Height("left-1"), 0.003);
    }

    [Fact]
    public void SomethingLooseThatAScriptHasPutElsewhere_IsKeptWhereItIs()
    {
        Box("crate", -0.5f, 5, -0.5f, 0.5f, 6, 0.5f);
        _host.Do("""{"op":"set_loose","objects":["crate"]}""");
        Script("hold", "crate", """{"name":"later","box":"beat","set":{"every":0.5},"then":"hold"}""", """{"name":"hold","box":"set-loose","set":{"loose":false},"then":"move"}""", """{"name":"move","box":"move-block","set":{"to":[3,4,0]}}""");
        Clock.RunTo(Level, 1.2);
        _host.Do(KeepRequest.For(Level, Scripts));
        Clock.Stop(Level);
        Assert.Equal(new Vector3(3, 4, 0), Place("crate").Position);
    }

    [Fact]
    public void AScriptThatMovesItsOwnLooseObject_IsFoundBeforeItPlays()
    {
        Box("crate", -0.5f, 5, -0.5f, 0.5f, 6, 0.5f);
        Script("mover", "crate", """{"name":"beat","box":"beat","then":"move"}""", """{"name":"move","box":"move-block","set":{"to":[3,4,0]}}""");
        Assert.Empty(Assert.Single(Scripts.Inspect(Level).Actors).Problems);
        _host.Do("""{"op":"set_loose","objects":["crate"]}""");
        var problem = Assert.Single(Assert.Single(Scripts.Inspect(Level).Actors).Problems);
        Assert.Contains("which is loose", problem.Message, StringComparison.Ordinal);
    }

    // The sample drums: nothing of it knows anything of houses.
    [Fact]
    public void DrumsRollDownTheRamps_AndRingTheBells()
    {
        foreach (var name in new[] { "bell", "drop", "walk" })
        {
            _host.Write($"scripts/{name}.script", ScriptHost.Sample(name));
        }

        _host.Do("""{"op":"delete","objects":["floor","post"]}""");
        _host.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "drums.json")));
        Clock.RunTo(Level, 40);
        Assert.Null(Motion.Message);
        Assert.Equal(20, Motion.LooseThings);
        var rings = Scripts.Inspect(Level).Actors.Where(actor => actor.Script == "scripts/bell.script").Select(actor => int.Parse(actor.Variables.Single(one => one.Name == "Rings").Value, CultureInfo.InvariantCulture)).ToList();
        Assert.True(rings.All(ring => ring is >= 5 and < 200), string.Join(", ", rings));
    }

    // The ground comes up over it, and only then it begins to fall.
    [Theory]
    [InlineData(0.8)]
    [InlineData(3)]
    public void WhatStoodOnTheGround_IsOnTopOfItWhenItBeginsToFall(double higher)
    {
        const string grid = """{"fluint_script":1,"beat":0.5,"grid":{"name":"ground","size":[16,1,16],"at":[-8,0,-8],"cell":1}}""";
        _host.Do("""{"op":"delete","objects":["floor"]}""");
        _host.Write("scripts/rise.script", $$$"""
            {{{grid}}}
            {"variable":"Height","type":"number","per":"cell","of":"level"}
            {"name":"cells","box":"every-cell","then":"rise"}
            {"name":"rise","box":"set:Height","set":{"to":{{{higher.ToString(CultureInfo.InvariantCulture)}}}}}
            """);
        _host.Do("""{"op":"set_grid","grid":"ground","size":[16,1,16],"at":[-8,0,-8]}""");
        _host.Do("""{"op":"set_value","value":"Height","grid":"ground","default":0}""");
        _host.Do("""{"op":"create_surface","name":"land","value":"Height"}""");
        Box("crate", -0.5f, 0, -0.5f, 0.5f, 1, 0.5f);
        _host.Do("""{"op":"add_script","script":"rise","objects":["post"]}""");
        Script("later", "crate", """{"name":"start","box":"start","then":"wait"}""", """{"name":"wait","box":"tell","set":{"message":"now","itself":true,"after":1}}""",
            """{"name":"now","box":"told","set":{"message":"now"},"then":"loose"}""", """{"name":"loose","box":"set-loose"}""");
        Clock.RunTo(Level, 3);
        Assert.Null(Motion.Message);
        Assert.Equal(1, Motion.LooseThings);
        Assert.InRange(Height("crate"), higher - 0.01, higher + 0.51);
    }
}
