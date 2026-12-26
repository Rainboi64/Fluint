//
// ObjectTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Fluint.Layer.Configuration;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Tests;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Scripts on objects and in copies of prefabs, while the level plays.</summary>
public sealed class ObjectTests : IDisposable
{
    // Lifts its object by a setting on every beat.
    private const string Lift = """
        {"fluint_script":1,"beat":0.1}
        {"variable":"By","type":"number","setting":true,"default":1,"min":0,"max":100}
        {"variable":"Beats","type":"whole"}
        {"name":"beat","box":"beat","then":"count"}
        {"name":"count","box":"increase:Beats","then":"up"}
        {"name":"by","box":"get:By"}
        {"name":"itself","box":"own-block"}
        {"name":"higher","box":"go","from":{"from":"itself","up":"by"}}
        {"name":"up","box":"move-block","from":{"block":"itself","to":"higher"}}
        """;

    private readonly ScriptHost _host = new();

    private LevelDocument Level => _host.Level;

    private ILevelRunner Clock => _host.Packet.GetSingleton<ILevelRunner>();

    private ILevelScripts Scripts => _host.Packet.GetSingleton<ILevelScripts>();

    public ObjectTests()
    {
        _host.Write("scripts/lift.script", Lift);
    }

    public void Dispose()
    {
        _host.Dispose();
    }

    private void Box(string name, float x, string more = "", float y = 0)
    {
        _host.Do(FormattableString.Invariant($$"""{"op":"create_box","name":"{{name}}","min":[{{x}},{{y}},0],"max":[{{x + 1}},{{y + 1}},1]{{more}}}"""));
    }

    private void Add(string script, string objects, string settings = "{}")
    {
        _host.Do($$"""{"op":"add_script","script":"{{script}}","objects":["{{objects}}"],"settings":{{settings}}}""");
    }

    private Entity Find(string name)
    {
        return Assert.Single(Level.FindByName(name));
    }

    // How far it is from where the level says.
    private float Up(string name)
    {
        var pose = Level.PoseOf(Find(name));
        return Level.Motion.PoseOf(Find(name), pose).Position.Y - pose.Position.Y;
    }

    private StageThing Thing(string name)
    {
        return Assert.Single(Level.Motion.Things, thing => thing.Name == name);
    }

    private void Copy(string prefab, string name, float x, string more = "")
    {
        _host.Do(FormattableString.Invariant($$"""{"op":"place_copy","prefab":"{{prefab}}","name":"{{name}}","position":[{{x}},0,0]{{more}}}"""));
    }

    private ActorStatus Status(string name)
    {
        return Assert.Single(Scripts.Inspect(Level).Actors, actor => actor.Name == name);
    }

    private static string Value(ActorStatus actor, string variable)
    {
        return Assert.Single(actor.Variables, one => one.Name == variable).Value;
    }

    [Fact]
    public void AScriptMovesItsOwnObject_AndStopPutsItBack()
    {
        Box("one", 0);
        Box("two", 5);
        Add("lift", "one");
        Add("lift", "two", """{"By":3}""");
        var before = _host.State();

        Clock.RunTo(Level, 0.25);
        Assert.Equal(2, Up("one"), 4);
        Assert.Equal(6, Up("two"), 4);
        Assert.Equal("2", Value(Status("two"), "Beats"));
        Assert.Equal(before, _host.State()); // Nothing is ever in the level.

        Clock.Stop(Level);
        Assert.Equal(0, Up("two"));
        Assert.Empty(Level.Motion.Parts);

        // The same again, and to the same moment in two ways.
        Clock.RunTo(Level, 0.1);
        Clock.RunTo(Level, 0.55);
        Assert.Equal(5, Up("one"), 4);
    }

    [Fact]
    public void TheListOfScripts_IsChangedByOperations_AndUndone()
    {
        Box("one", 0);
        Add("lift", "one");
        Add("lift", "one", """{"By":2}""");
        Assert.True(Level.Registry.TryGet<ObjectScripts>(Find("one"), out var two));
        Assert.Equal(["scripts/lift.script", "scripts/lift.script"], two.Items.Select(script => script.Path));

        // Both run, and both see how it was before the beat. So the later one counts.
        Clock.RunTo(Level, 0.15);
        Assert.Equal(2, Up("one"), 4);
        Clock.Stop(Level);

        Assert.False(_host.Editor.ExecuteJson(_host.Session, """{"op":"set_script","script":"lift","objects":["one"],"set":{"By":4}}""").Ok);
        _host.Do("""{"op":"set_script","script":"lift","objects":["one"],"number":2,"set":{"By":4}}""");
        _host.Do("""{"op":"remove_script","script":"lift","objects":["one"],"number":1}""");
        Assert.Equal("4", Assert.Single(Scripts.SettingsOf(Level, Find("one"))).Value);
        _host.Do("""{"op":"set_script","script":"lift","objects":["one"],"unset":["By"]}""");
        Assert.Null(Assert.Single(Scripts.SettingsOf(Level, Find("one"))).Value);
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        Assert.True(_host.Editor.Undo(_host.Session).Ok);
        Level.Registry.TryGet<ObjectScripts>(Find("one"), out var again);
        Assert.Equal(two, again);

        Assert.Contains("no setting \"Bye\"", _host.Editor.ExecuteJson(_host.Session, """{"op":"add_script","script":"lift","objects":["one"],"settings":{"Bye":4}}""").Error!.Message);
        Assert.Contains("There is no script", _host.Editor.ExecuteJson(_host.Session, """{"op":"add_script","script":"left","objects":["one"]}""").Error!.Message);
        Assert.Equal("invalid_setting", _host.Editor.ExecuteJson(_host.Session, """{"op":"add_script","script":"lift","objects":["one"],"settings":{"By":-4}}""").Error!.Code);
    }

    [Fact]
    public void ScriptsAreSavedAndCopiedWithTheirObject()
    {
        Box("one", 0);
        Add("lift", "one", """{"By":2}""");
        _host.Do("""{"op":"duplicate","objects":["one"],"offset":[3,0,0]}""");
        Assert.Equal(2, Scripts.Inspect(Level).Actors.Count);
        var documents = _host.Packet.GetSingleton<ILevelDocuments>();
        documents.Save(Level, "levels/again.level");
        var read = documents.Open("levels/again.level");
        Assert.Equal(2, read.Objects().Count(entity => read.Registry.TryGet<ObjectScripts>(entity, out var scripts) && scripts.Items[0].Settings["By"] == "2"));
    }

    [Fact]
    public void EveryCopyHasItsOwnState_AndCanHaveItsOwnSettings()
    {
        Box("foot", 0);
        Box("leaf", 0, y: 1);
        Add("lift", "leaf");
        _host.Do("""{"op":"make_prefab","objects":["foot","leaf"],"prefab":"thing","name":"a"}""");
        Copy("thing", "b", 5, ""","rotation":[0,90,0]""");
        Copy("thing", "c", 10, ""","size":[2,2,2]""");
        _host.Do("""{"op":"set_copy_settings","objects":["b"],"set":{"By":3}}""");
        _host.Do("""{"op":"set_copy_settings","objects":["c"],"set":{"leaf/By":0.5}}""");
        Assert.Equal("no_setting", _host.Editor.ExecuteJson(_host.Session, """{"op":"set_copy_settings","objects":["c"],"set":{"Bye":0.5}}""").Error!.Code);
        Assert.Equal(["a/leaf", "b/leaf", "c/leaf"], Scripts.Inspect(Level).Actors.Select(actor => actor.Name));

        Clock.RunTo(Level, 0.25);
        // The middle of the leaf, 1.5 m above the ground.
        Assert.Equal(3.5, Thing("a/leaf").Pose.Position.Y, 3);
        Assert.Equal(7.5, Thing("b/leaf").Pose.Position.Y, 3);
        Assert.Equal(4, Thing("c/leaf").Pose.Position.Y, 3);
        Assert.Equal(0.5, Thing("a/foot").Pose.Position.Y, 3);
        Assert.All(new[] { "a", "b", "c" }, name => Assert.True(Level.Motion.IsCovered(Find(name))));

        Clock.Stop(Level);
        Assert.Empty(Level.Motion.Things);
        Assert.False(Level.Motion.IsCovered(Find("a")));
    }

    [Fact]
    public void ADetachedCopy_KeepsItsSettings()
    {
        Box("foot", 0);
        Box("leaf", 0, y: 1);
        Add("lift", "leaf");
        _host.Do("""{"op":"make_prefab","objects":["foot","leaf"],"prefab":"thing","name":"a"}""");
        _host.Do("""{"op":"make_prefab","objects":["a"],"prefab":"outer","name":"b"}""");
        _host.Do("""{"op":"set_copy_settings","objects":["b"],"set":{"By":3}}""");
        var name = Assert.Single(Scripts.Inspect(Level).Actors).Name;
        Assert.Equal("3", Assert.Single(Scripts.Inspect(Level).Actors).Settings["By"]);
        while (Level.Objects().FirstOrDefault(entity => Level.KindOf(entity) == LevelObjectKind.Copy) is var copy && Level.Registry.IsAlive(copy) && Level.KindOf(copy) == LevelObjectKind.Copy)
        {
            _host.Do($$"""{"op":"detach_copy","objects":["{{Level.NameOf(copy)}}"]}""");
            Assert.Equal("3", Assert.Single(Scripts.Inspect(Level).Actors).Settings["By"]);
        }

        Assert.NotEqual(name, Assert.Single(Scripts.Inspect(Level).Actors).Name);
        Assert.DoesNotContain(Level.Objects(), Level.Registry.Has<CopySettings>);
    }

    [Fact]
    public void AScriptInACopy_ReachesNothingInAnotherCopy()
    {
        // It looks for a part of the other copy by its name, and around itself, and finds only the copy as a whole.
        _host.Write("scripts/reach.script", """
            {"fluint_script":1,"beat":0.1}
            {"variable":"Around","type":"text"}
            {"name":"beat","box":"beat","then":"up"}
            {"name":"other","box":"find-block","set":{"name":"b/leaf"}}
            {"name":"own","box":"find-block","set":{"name":"leaf"}}
            {"name":"itself","box":"own-block"}
            {"name":"high","box":"go","from":{"from":"itself"},"set":{"up":5}}
            {"name":"higher","box":"go","from":{"from":"itself"},"set":{"up":1}}
            {"name":"up","box":"move-block","from":{"block":"other","to":"high"},"then":"away"}
            {"name":"away","box":"remove-block","from":{"block":"other"},"then":"own up"}
            {"name":"own up","box":"move-block","from":{"block":"own","to":"higher"},"then":"look"}
            {"name":"look","box":"set:Around","from":{"to":"about.name"}}
            {"name":"about","box":"about-block","from":{"block":"near"}}
            {"name":"near","box":"nearest-block","from":{"at":"itself"},"set":{"within":100,"others":true}}
            """);
        Box("leaf", 0);
        Add("reach", "leaf");
        _host.Do("""{"op":"make_prefab","objects":["leaf"],"prefab":"thing","name":"a"}""");
        Copy("thing", "b", 5);
        Clock.RunTo(Level, 0.25);
        Assert.All(Level.Motion.Things, thing => Assert.Equal(2.5, thing.Pose.Position.Y, 3));
        Assert.Equal(["\"b\"", "\"a\""], Scripts.Inspect(Level).Actors.Select(actor => Value(actor, "Around")));
    }

    [Fact]
    public void AScriptOnAGroup_MovesAllOfIt()
    {
        Box("one", 0, ""","group":"both" """);
        Box("two", 2, ""","group":"both" """);
        Add("lift", "both");
        Clock.RunTo(Level, 0.25);
        Assert.Equal(2, Up("one"), 4);
        Assert.Equal(2, Up("two"), 4);
    }

    [Fact]
    public void ThingsAreMadeWhilePlaying_AndScriptsInThemBegin()
    {
        Box("leaf", 0);
        Add("lift", "leaf");
        _host.Do("""{"op":"make_prefab","objects":["leaf"],"prefab":"thing","name":"a"}""");
        _host.Do("""{"op":"delete","objects":["a"]}""");
        _host.Write("scripts/make.script", """
            {"fluint_script":1,"beat":1}
            {"variable":"It","type":"block"}
            {"name":"start","box":"start","then":"make"}
            {"name":"make","box":"place-prefab","set":{"prefab":"prefabs/thing.prefab","at":[0,10,0]},"then":"keep"}
            {"name":"keep","box":"set:It","from":{"to":"make"},"then":"move"}
            {"name":"move","box":"move-block","from":{"block":"make"},"set":{"to":[3,10,0]}}
            """);
        Box("maker", 20);
        Add("make", "maker");
        Clock.RunTo(Level, 0.25);
        Assert.Equal(2, Scripts.Inspect(Level).Actors.Count);
        var leaf = Assert.Single(Level.Motion.Things);
        Assert.Equal(3, leaf.Pose.Position.X, 3);
        Assert.InRange(leaf.Pose.Position.Y, 12.4f, 12.6f);
        Clock.Stop(Level);
        Assert.Single(Scripts.Inspect(Level).Actors);
        Assert.Empty(Level.Motion.Things);
    }

    [Fact]
    public void TheyTellEachOther_AndThemselvesLater()
    {
        _host.Write("scripts/say.script", """
            {"fluint_script":1,"beat":1}
            {"name":"start","box":"start","then":"later"}
            {"name":"later","box":"tell","set":{"message":"now","itself":true,"after":0.5}}
            {"name":"now","box":"told","set":{"message":"now"},"then":"all"}
            {"name":"all","box":"tell","set":{"message":"hello","number":7}}
            """);
        _host.Write("scripts/hear.script", """
            {"fluint_script":1,"beat":1}
            {"variable":"Heard","type":"number"}
            {"name":"hello","box":"told","set":{"message":"hello"},"then":"keep"}
            {"name":"keep","box":"increase:Heard","from":{"by":"hello.number"}}
            """);
        Box("one", 0);
        Box("two", 3);
        Box("three", 6);
        Add("say", "one");
        Add("hear", "two");
        Add("hear", "three");
        Clock.RunTo(Level, 0.4);
        Assert.Equal("0", Value(Status("two"), "Heard"));
        Clock.RunTo(Level, 0.6);
        Assert.Equal("7", Value(Status("two"), "Heard"));
        Assert.Equal("7", Value(Status("three"), "Heard"));

        // From outside, to one of them only.
        Scripts.Tell(Level, new ScriptSignal(ScriptSignal.Told) { Text = "hello", Number = 1 });
        Clock.RunTo(Level, 0.7);
        Assert.Equal("8", Value(Status("two"), "Heard"));
    }

    [Fact]
    public void AnErrorStopsTheTime_AndSaysWhere()
    {
        _host.Write("scripts/bad.script", """
            {"fluint_script":1,"beat":0.1}
            {"name":"beat","box":"beat","then":"hang"}
            {"name":"hang","box":"remove-block","from":{"block":"broken"}}
            {"name":"broken","box":"test-broken-block"}
            """);
        Box("one", 0);
        Assert.Contains("does not run yet", string.Join(' ', _host.Editor.ExecuteJson(_host.Session, """{"op":"add_script","script":"bad","objects":["one"]}""").Warnings));
        var error = Assert.Throws<LevelEditException>(() => Clock.Play(Level));
        Assert.Contains("scripts/bad.script on one", error.Message);
        Assert.Equal(MotionState.Stopped, Level.Motion.State);
    }

    [Fact]
    public void AChangedFileCountsAtOnce_AndKeepsWhatItKnows()
    {
        Box("one", 0);
        Add("lift", "one");
        Clock.RunTo(Level, 0.25);
        _host.Write("scripts/lift.script", Lift.Replace("\"default\":1", "\"default\":10"));
        Clock.RunTo(Level, 0.35);
        Assert.Equal("3", Value(Status("one"), "Beats"));
        Assert.Equal(12, Up("one"), 3);

        // One that is broken does not count until it is whole again.
        _host.Write("scripts/lift.script", "nonsense");
        Clock.RunTo(Level, 0.45);
        Assert.Equal(22, Up("one"), 3);
        Assert.NotEmpty(Status("one").Problems);
    }

    [Fact]
    public void TouchingSomethingLoose_IsAnEvent()
    {
        _host.Write("scripts/feel.script", """
            {"fluint_script":1,"beat":1}
            {"variable":"Hard","type":"number"}
            {"variable":"Times","type":"whole"}
            {"variable":"Who","type":"text"}
            {"name":"touched","box":"touched","set":{"hard":1},"then":"count"}
            {"name":"count","box":"increase:Times","then":"hard"}
            {"name":"hard","box":"set:Hard","from":{"to":"touched.hard"},"then":"who"}
            {"name":"who","box":"set:Who","from":{"to":"about.name"}}
            {"name":"about","box":"about-block","from":{"block":"touched.from"}}
            """);
        Box("floor", 0);
        Box("ball", 0, y: 3);
        Add("feel", "floor");
        _host.Do("""{"op":"set_loose","objects":["ball"]}""");
        Clock.RunTo(Level, 0.4);
        Assert.Equal("0", Value(Status("floor"), "Times"));
        // It falls two metres, and is then as fast as √(2 · 9.81 · 2) = 6.3 m/s.
        // Afterwards it trembles a little, which is softer than the event wants it.
        Clock.RunTo(Level, 0.8);
        Assert.Equal("1", Value(Status("floor"), "Times"));
        Assert.Equal("\"ball\"", Value(Status("floor"), "Who"));
        Assert.InRange(double.Parse(Value(Status("floor"), "Hard"), CultureInfo.InvariantCulture), 5.5, 7);
    }

    [Fact]
    public void AScriptPushesWhatIsLoose()
    {
        _host.Write("scripts/push.script", """
            {"fluint_script":1,"beat":0.01}
            {"name":"beat","box":"beat","then":"push"}
            {"name":"itself","box":"own-block"}
            {"name":"there","box":"go","from":{"from":"itself"},"set":{"right":0.02}}
            {"name":"push","box":"move-block","from":{"block":"itself","to":"there"}}
            """);
        _host.Do("""{"op":"create_box","name":"ground","min":[-10,-1,-10],"max":[30,0,10]}""");
        Box("pusher", 0);
        Box("crate", 1.5f);
        Add("push", "pusher");
        _host.Do("""{"op":"set_loose","objects":["crate"]}""");
        Clock.RunTo(Level, 1);
        var crate = Find("crate");
        Assert.InRange(Level.Motion.PoseOf(crate, Level.PoseOf(crate)).Position.X, 3.3f, 5f);
    }

    [Fact]
    public void ItHearsAKeyWhenSomebodyHasTakenItsObjectOver()
    {
        _host.Write("scripts/lamp.script", """
            {"fluint_script":1,"beat":0.02}
            {"variable":"Pressed","type":"number"}
            {"name":"pressed","box":"when","from":{"is":"held"},"then":"count"}
            {"name":"held","box":"is-key-held","set":{"key":"E"}}
            {"name":"count","box":"set:Pressed","from":{"to":"more.result"}}
            {"name":"more","box":"plus","from":{"a":"so far"},"set":{"b":1}}
            {"name":"so far","box":"get:Pressed"}
            """);
        Box("lamp", 0);
        Box("other", 5);
        Add("lamp", "lamp");
        Add("lamp", "other");
        var keys = _host.Packet.GetSingleton<ILevelKeys>();
        keys.Take(Level, new MotionId(Level.IdOf(Find("lamp"))));
        foreach (var from in (double[])[0.5, 1, 1.5])
        {
            keys.Press(Level, [Fluint.Layer.Input.Key.E], from, 0.2);
        }

        Clock.RunTo(Level, 2);
        Assert.Equal("3", Value(Status("lamp"), "Pressed"));
        Assert.Equal("0", Value(Status("other"), "Pressed"));
    }

    [Fact]
    public void ItReadsAJoint_AndSetsTheSpeedOfItsMotor()
    {
        _host.Write("scripts/govern.script", """
            {"fluint_script":1,"beat":0.01}
            {"variable":"Seen","type":"number"}
            {"name":"far","box":"when","from":{"is":"past"},"then":"seen"}
            {"name":"past","box":"more-than","from":{"a":"turn.value"},"set":{"b":90}}
            {"name":"turn","box":"joint","set":{"name":"turn"}}
            {"name":"seen","box":"set:Seen","from":{"to":"turn.value"},"then":"stop"}
            {"name":"stop","box":"set-motor-speed","set":{"joint":"turn","speed":0}}
            """);
        Box("wheel", 0);
        Box("box", 9);
        Add("govern", "box");
        _host.Do("""{"op":"create_joint","kind":"hinge","name":"turn","part":"wheel","at":[0.5,0.5,0],"axis":[0,0,1],"speed":30}""");
        Clock.RunTo(Level, 2);
        var turned = _host.Packet.GetSingleton<IMachines>().Read(Level, Level.IdOf(Find("turn")));
        Assert.Equal(0, turned.Motor);
        Assert.InRange(turned.Value!.Value, 90, 97);
        Assert.InRange(double.Parse(Value(Status("box"), "Seen"), CultureInfo.InvariantCulture), 90, 95);
        Clock.Stop(Level);
        Assert.Equal(30, _host.Packet.GetSingleton<IMachines>().Read(Level, Level.IdOf(Find("turn"))).Motor!.Value, 6);
    }

    [Fact]
    public void ItSendsAMotorToAPlace_AndBrakesAJoint()
    {
        _host.Write("scripts/steer.script", """
            {"fluint_script":1,"beat":0.01}
            {"name":"beat","box":"beat","then":"go"}
            {"name":"go","box":"set-motor-place","set":{"joint":"turn","place":-25},"then":"brake"}
            {"name":"brake","box":"set-joint-friction","set":{"joint":"free","friction":4}}
            """);
        Box("wheel", 0);
        Box("other", 5);
        Box("box", 9);
        Add("steer", "box");
        _host.Do("""{"op":"create_joint","kind":"hinge","name":"turn","part":"wheel","at":[0.5,0.5,0],"axis":[0,0,1],"speed":10}""");
        _host.Do("""{"op":"create_joint","kind":"hinge","name":"free","part":"other","at":[5.5,0.5,0],"axis":[0,0,1]}""");
        Clock.RunTo(Level, 2);
        var machines = _host.Packet.GetSingleton<IMachines>();
        var turned = machines.Read(Level, Level.IdOf(Find("turn")));
        Assert.Equal(-25, turned.Value!.Value, 1e-9);
        Assert.Equal(-25, turned.GoesTo!.Value, 1e-9);
        Assert.Equal(4, machines.Read(Level, Level.IdOf(Find("free"))).Friction);
        Clock.Stop(Level);
        Assert.Null(machines.Read(Level, Level.IdOf(Find("free"))).Friction);
    }

    [Fact]
    public void AScriptThatSetsAWeakMotorDoesNotMakeItStronger()
    {
        _host.Write("scripts/lift.script", """
            {"fluint_script":1,"beat":0.01}
            {"variable":"Seen","type":"number"}
            {"name":"begin","box":"start","then":"go"}
            {"name":"go","box":"set-motor-speed","set":{"joint":"lift","speed":0.5}}
            {"name":"beat","box":"beat","then":"seen"}
            {"name":"height","box":"joint","set":{"name":"lift"}}
            {"name":"seen","box":"set:Seen","from":{"to":"height.value"}}
            """);
        Box("plate", 0);
        Box("other", 9);
        Add("lift", "other");
        var weight = _host.Packet.GetSingleton<IMatter>().MassOf(Level.PiecesOf(Find("plate")).Single()).Kilograms * Mass.Gravity;
        _host.Do(FormattableString.Invariant($$"""{"op":"create_joint","kind":"slider","name":"lift","part":"plate","axis":[0,1,0],"speed":0,"strongest":{{weight * 0.9}}}"""));
        Clock.RunTo(Level, 1);
        var machines = _host.Packet.GetSingleton<IMachines>();
        var weak = machines.Read(Level, Level.IdOf(Find("lift")));
        // It cannot even hold the plate, but its brake does as soon as it should go up.
        Assert.Equal(0.5, weak.Motor!.Value, 6);
        Assert.Equal(0, weak.Speed!.Value, 1e-9);
        Assert.Equal(weak.Strongest!.Value, weak.MotorForce!.Value, 1e-3);
        Clock.Stop(Level);
        _host.Do(FormattableString.Invariant($$"""{"op":"set_motor","joint":"lift","strongest":{{weight * 2}}}"""));
        Clock.RunTo(Level, 1);
        var strong = machines.Read(Level, Level.IdOf(Find("lift")));
        Assert.Equal(0.5, strong.Speed!.Value, 1e-6);
        Assert.Equal(strong.Value!.Value, double.Parse(Value(Status("other"), "Seen"), CultureInfo.InvariantCulture), 0.01);
    }

    [Fact]
    public void AMotorThatIsChanged_DoesNotDependOnHowOftenSomebodyLooks()
    {
        _host.Write("scripts/faster.script", """
            {"fluint_script":1,"beat":1}
            {"name":"later","box":"start","then":"say"}
            {"name":"say","box":"tell","set":{"message":"now","itself":true,"after":0.5}}
            {"name":"now","box":"told","then":"go"}
            {"name":"go","box":"set-motor-speed","set":{"joint":"turn","speed":-20}}
            """);
        Box("wheel", 0);
        Add("faster", "wheel");
        _host.Do("""{"op":"create_joint","kind":"hinge","name":"turn","part":"wheel","at":[0.5,0.5,0],"axis":[0,0,1],"speed":30}""");
        Clock.RunTo(Level, 2);
        var atOnce = Turned();
        Clock.Stop(Level);
        for (var i = 1; i <= 240; i++)
        {
            Clock.RunTo(Level, i / 120.0);
        }

        Assert.Equal(atOnce, Turned());
        Assert.InRange(atOnce, -92, -88); // Half a second forwards with 180° in a second, and then 1.5 s back with 120°.
        return;

        double Turned()
        {
            return _host.Packet.GetSingleton<IMachines>().Read(Level, Level.IdOf(Find("turn"))).Value!.Value;
        }
    }

    [Fact]
    public void AScriptThatTakesTooLong_StopsTheTime_AndRunsAgainWhenItIsBetter()
    {
        _host.Write("scripts/hang.script", """
            {"fluint_script":1,"beat":0.1}
            {"name":"beat","box":"beat","then":"hang"}
            {"name":"hang","box":"test-hang"}
            """);
        _host.Packet.GetSingleton<IConfigurationManager>().Get<RunLimits>().SecondsPerTick = 1.5;
        Box("one", 0);
        Add("hang", "one");
        var error = Assert.Throws<LevelEditException>(() => Clock.RunTo(Level, 0.2));
        Assert.Contains("took longer", error.Message);
        _host.Write("scripts/hang.script", Lift);
        Clock.RunTo(Level, 0.4);
        Assert.InRange(Up("one"), 1, 5);
    }

    [Fact]
    public void AScriptIsHeldWhileItPlays_AndStopTakesItBack()
    {
        foreach (var name in new[] { "plant", "door" })
        {
            _host.Write($"scripts/{name}.script", ScriptHost.Sample(name));
        }

        _host.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "meadow.json")));
        _host.Do("""{"op":"delete","objects":["first-flower"]}""");
        Box("ada", 4, y: 3); // A level only plays when something in it does something.
        Add("lift", "ada");
        Assert.Equal(["scripts/plant.script"], Scripts.ThatHear(ScriptSignal.Held));
        var before = _host.State();
        Clock.RunTo(Level, 0.1);
        for (var i = 0; i < 60; i++)
        {
            Scripts.Hold(Level, "scripts/plant.script", PropertyMap.Empty, new ScriptSignal(ScriptSignal.Held) { Place = Pose.At(new Vector3(i * 0.05f, 0, 0)), Size = 1, Number = 1 });
            Clock.RunTo(Level, 0.1 + i * 0.02);
        }

        var planted = Level.Motion.Things.Select(thing => thing.Pose.Position).ToList();
        Assert.InRange(planted.Count, 5, 40);
        Assert.All(planted, one => Assert.All(planted.Where(other => other != one), other => Assert.True((one - other).Length() > 0.4f)));
        Assert.Equal(before, _host.State());
        Clock.Stop(Level);
        Assert.Empty(Level.Motion.Things);
    }

    // Counted in bytes: whoever follows something, or asks who wants to do something, has to note it somewhere.
    [Fact]
    public void ALevelWithoutScripts_PaysNothingForThem()
    {
        Assert.Equal(PlayAndStep(400), PlayAndStep(20));

        long PlayAndStep(int count)
        {
            using var host = new ScriptHost();
            var scripts = host.Packet.GetSingleton<ILevelScripts>();
            host.Do($"[{string.Join(',', Enumerable.Range(0, count).Select(i => $$"""{"op":"create_box","name":"b{{i}}","min":[{{i * 3}},5,0],"max":[{{i * 3 + 1}},6,1]}"""))}]");
            host.Do($$"""{"op":"set_loose","objects":[{{string.Join(',', Enumerable.Range(0, count).Select(i => $"\"b{i}\""))}}]}""");
            host.Packet.GetSingleton<ILevelRunner>().RunTo(host.Level, 0.1);
            Assert.Equal(count, host.Level.Motion.Parts.Count);
            Assert.Equal(0, Measured.Bytes(() =>
            {
                for (var step = 13; step < 113; step++)
                {
                    scripts.Step(host.Level, step);
                    scripts.Show(host.Level);
                }
            }));

            // Nor does Play look at everything for them. The second time, because .NET needs a little itself the first time.
            scripts.Begin(host.Level);
            return Measured.Bytes(() => scripts.Begin(host.Level));
        }
    }

    // Marks where the stone is when it hears something, and when that was.
    private const string Mark = """
        {"fluint_script":1,"beat":1}
        {"variable":"When","type":"number"}
        {"name":"EVENT","box":"EVENT","then":"when"}
        {"name":"when","box":"set:When","from":{"to":"time"},"then":"mark"}
        {"name":"time","box":"time"}
        {"name":"stone","box":"find-block","set":{"name":"stone"}}
        {"name":"mark","box":"make-block","from":{"at":"stone"}}
        """;

    [Fact]
    public void AScriptThatIsHeldInALevelWithoutScripts_SeesWhereEverythingIsNow()
    {
        _host.Write("scripts/mark.script", Mark.Replace("EVENT", "held"));
        Box("stone", 0, y: 20);
        _host.Do("""{"op":"set_loose","objects":["stone"]}""");
        Clock.RunTo(Level, 1);
        Assert.Empty(Level.Motion.Things);
        var fallen = Level.Motion.PartOf(Find("stone"))!.Motion.Shift.Y;
        Assert.InRange(fallen, -5.1, -4.8);
        Scripts.Hold(Level, "scripts/mark.script", PropertyMap.Empty, new ScriptSignal(ScriptSignal.Held) { Size = 1, Number = 1 });
        Clock.RunTo(Level, 1 + LevelMotion.TimeStep);
        Assert.Equal(20.5 + fallen, Assert.Single(Level.Motion.Things).Pose.Position.Y, 0.6);

        Clock.Stop(Level);
        Assert.Empty(Level.Motion.Things);
    }

    [Fact]
    public void TheFirstScriptOfALevel_CanComeWhileItPlays_AndIsTold()
    {
        _host.Write("scripts/mark.script", Mark.Replace("EVENT", "told"));
        Box("stone", 0, y: 20);
        Box("post", 5);
        _host.Do("""{"op":"set_loose","objects":["stone"]}""");
        Clock.RunTo(Level, 1);
        var told = new ScriptSignal(ScriptSignal.Told) { Text = "now" };
        Scripts.Tell(Level, told); // Nobody hears it, and it is not kept.
        Scripts.Tell(Level, told, Level.IdOf(Find("post")));
        Clock.RunTo(Level, 1.1);
        Add("mark", "post");
        Scripts.Tell(Level, told, Level.IdOf(Find("post")));
        var fallen = Level.Motion.PartOf(Find("stone"))!.Motion.Shift.Y;
        Clock.RunTo(Level, 1.5);
        Assert.Null(Level.Motion.Message);
        Assert.Equal(20.5 + fallen, Assert.Single(Level.Motion.Things).Pose.Position.Y, 0.6);
        // Its own time began when it came.
        Assert.InRange(double.Parse(Value(Status("post"), "When"), CultureInfo.InvariantCulture), 0, 0.02);
    }

    // Something that only waits does not have to know where everything is, but when it is called it does.
    [Fact]
    public void AScriptThatWaits_SeesWhereEverythingIsWhenItIsCalled()
    {
        _host.Write("scripts/mark.script", Mark.Replace("EVENT", "told"));
        Box("stone", 0, y: 20);
        Box("post", 5);
        Add("mark", "post");
        _host.Do("""{"op":"set_loose","objects":["stone"]}""");
        Clock.RunTo(Level, 1);
        var fallen = Level.Motion.PartOf(Find("stone"))!.Motion.Shift.Y;
        Scripts.Tell(Level, new ScriptSignal(ScriptSignal.Told) { Text = "now" });
        Clock.RunTo(Level, 1.5);
        Assert.Equal(20.5 + fallen, Assert.Single(Level.Motion.Things).Pose.Position.Y, 0.6);
        Assert.Equal(1, double.Parse(Value(Status("post"), "When"), CultureInfo.InvariantCulture), 0.02);
    }

    [Fact]
    public void AnObjectThatIsChangedWhileItPlays_BeginsAnew_AndTheOthersGoOn()
    {
        Box("one", 0);
        Box("two", 5);
        Add("lift", "one");
        Add("lift", "two");
        Clock.RunTo(Level, 0.35);
        _host.Do("""{"op":"set_script","script":"lift","objects":["one"],"set":{"By":2}}""");
        Box("three", 10);
        Add("lift", "three");
        Clock.RunTo(Level, 0.55);
        Assert.Null(Level.Motion.Message);
        Assert.Equal("5", Value(Status("two"), "Beats"));
        Assert.InRange(int.Parse(Value(Status("one"), "Beats"), CultureInfo.InvariantCulture), 1, 2);
        Assert.InRange(int.Parse(Value(Status("three"), "Beats"), CultureInfo.InvariantCulture), 1, 2);
        _host.Do("""{"op":"delete","objects":["two"]}""");
        Clock.RunTo(Level, 0.6);
        Assert.Equal(["one", "three"], Scripts.Inspect(Level).Actors.Select(actor => actor.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ManyScripts_GiveTheSameOnAnyNumberOfCores()
    {
        _host.Write("scripts/wander.script", """
            {"fluint_script":1,"beat":0.05}
            {"variable":"Seen","type":"whole"}
            {"name":"beat","box":"beat","then":"count"}
            {"name":"near","box":"blocks-at","from":{"at":"itself"},"set":{"within":2}}
            {"name":"how many","box":"count-items","from":{"list":"near"}}
            {"name":"count","box":"increase:Seen","from":{"by":"how many"},"then":"go"}
            {"name":"itself","box":"own-block"}
            {"name":"a","box":"random","set":{"from":-1,"to":1}}
            {"name":"b","box":"random","set":{"from":-1,"to":1}}
            {"name":"there","box":"go","from":{"from":"itself","ahead":"a","right":"b"}}
            {"name":"go","box":"move-block","from":{"block":"itself","to":"there"}}
            """);
        for (var i = 0; i < 100; i++)
        {
            Box($"b{i}", i * 1.5f);
        }

        foreach (var name in Enumerable.Range(0, 100).Select(i => $"b{i}"))
        {
            Add("wander", name);
        }

        var results = new HashSet<string>();
        for (var run = 0; run < 3; run++)
        {
            Clock.RunTo(Level, 1);
            results.Add(string.Join(' ', Enumerable.Range(0, 100).Select(i => Level.Motion.PoseOf(Find($"b{i}"), default).Position)) + string.Join(' ', Scripts.Inspect(Level).Actors.Select(actor => Value(actor, "Seen"))));
            Clock.Stop(Level);
        }

        Assert.Single(results);
    }
}
