//
// ItemTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Machines;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Scripts that point at something in the level, and get and set what it has.</summary>
public sealed class ItemTests : IDisposable
{
    private readonly ScriptHost _host = new();

    private LevelDocument Level => _host.Level;

    private ILevelRunner Clock => _host.Packet.GetSingleton<ILevelRunner>();

    private IMachines Machines => _host.Packet.GetSingleton<IMachines>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private void Box(string name, float x, float y = 0)
    {
        _host.Do(FormattableString.Invariant($$"""{"op":"create_box","name":"{{name}}","min":[{{x}},{{y}},0],"max":[{{x + 1}},{{y + 1}},1]}"""));
    }

    private void Hinge(string name, string part, float x, string more = "")
    {
        _host.Do(FormattableString.Invariant($$"""{"op":"create_joint","kind":"hinge","name":"{{name}}","part":"{{part}}","at":[{{x + 0.5}},0.5,0],"axis":[0,0,1]{{more}}}"""));
    }

    private void Add(string script, string item)
    {
        _host.Do($$"""{"op":"add_script","script":"{{script}}","objects":["{{item}}"]}""");
    }

    private Entity Find(string name)
    {
        return Assert.Single(Level.FindByName(name));
    }

    private string Point(string name)
    {
        return $$"""{"id":"{{Level.IdOf(Find(name))}}","name":"{{name}}"}""";
    }

    private StageThing Thing(string name)
    {
        return Assert.Single(Level.Motion.Things, thing => thing.Name == name);
    }

    private JointReading Joint(string name)
    {
        return Machines.Read(Level, Level.IdOf(Find(name)));
    }

    // A script that sets one property of one thing at every beat.
    private void WriteSet(string item, string property, string value)
    {
        _host.Write("scripts/set.script", $$$"""
            {"fluint_script":1,"beat":0.1}
            {"name":"beat","box":"beat","then":"set"}
            {"name":"it","box":"points-at","set":{{{item}}}}
            {"name":"set","box":"set-property:{{{property}}}","from":{"item":"it"},"set":{"to":{{{value}}}}}
            """);
    }

    private string Message()
    {
        return string.Join('\n', _host.Packet.GetSingleton<ILevelScripts>().Inspect(Level).Actors.SelectMany(actor => actor.Problems).Select(problem => problem.ToString()));
    }

    [Theory]
    [InlineData("motor.speed", "-15")]
    [InlineData("motor.strongest", "50")]
    [InlineData("joint_resistance.friction", "4")]
    public void WhatAMotorHas_IsSetWhileItPlays_AndPutBack(string property, string value)
    {
        Box("wheel", 0);
        Box("box", 5);
        Hinge("turn", "wheel", 0, ""","speed":30""");
        WriteSet(Point("turn"), property, value);
        Add("set", "box");
        var before = _host.State();
        var atFirst = Joint("turn");
        Clock.RunTo(Level, 1);
        Assert.Equal("", Message());
        var now = Joint("turn");
        var wanted = double.Parse(value, CultureInfo.InvariantCulture);
        Assert.Equal(wanted, property switch { "motor.speed" => now.Motor, "motor.strongest" => now.Strongest, _ => now.Friction } ?? double.NaN, 1e-6);
        Assert.Equal(before, _host.State());
        Clock.Stop(Level);
        Assert.Equal((atFirst.Motor, atFirst.Strongest, atFirst.Friction), (Joint("turn").Motor, Joint("turn").Strongest, Joint("turn").Friction));
        Clock.RunTo(Level, 0.05);
        Assert.Equal(30 * 6 * 0.05, Joint("turn").Value!.Value, 1e-3); // Degrees, from turns in a minute.
    }

    [Fact]
    public void ALampFollowsHowFarAHingeIsOpen()
    {
        _host.Write("scripts/lamp.script", """
            {"fluint_script":1,"beat":0.01}
            {"name":"beat","box":"beat","then":"set"}
            {"name":"door","box":"points-at","set":{"name":"turn"}}
            {"name":"open","box":"get-property:joint.at","from":{"item":"door"}}
            {"name":"lamp","box":"points-at","set":{"name":"lamp"}}
            {"name":"set","box":"set-property:light.intensity","from":{"item":"lamp","to":"open"},"then":"color"}
            {"name":"color","box":"set-property:light.color","from":{"item":"lamp"},"set":{"to":"#ff0000"}}
            """);
        Box("wheel", 0);
        Box("box", 5);
        Hinge("turn", "wheel", 0, ""","speed":30""");
        _host.Do("""{"op":"create_entity","name":"lamp","class":"light","position":[0,3,0],"properties":{"intensity":2}}""");
        Add("lamp", "box");
        var lights = _host.Packet.GetSingleton<ILevelLights>();
        Assert.Equal(2, Assert.Single(lights.Of(Level).Lamps).Color.X, 5);
        Clock.RunTo(Level, 1);
        Assert.Equal("", Message());
        var color = Assert.Single(lights.Of(Level).Lamps).Color;
        // It reads where the hinge was before the step, which is a degree and a half back.
        Assert.Equal(Joint("turn").Value!.Value - 1.5, color.X, 1e-3);
        Assert.Equal(0, color.Y);
        Clock.Stop(Level);
        Assert.Equal(2, Assert.Single(lights.Of(Level).Lamps).Color.Y, 5);
    }

    [Fact]
    public void MaterialSizeAndPlace_AreSetAndPutBack()
    {
        _host.Write("scripts/shape.script", """
            {"fluint_script":1,"beat":0.1}
            {"name":"beat","box":"beat","then":"paint"}
            {"name":"it","box":"points-at","set":{"name":"one"}}
            {"name":"other","box":"points-at","set":{"name":"two"}}
            {"name":"paint","box":"set-property:material","from":{"item":"it"},"set":{"to":"gold"},"then":"grow"}
            {"name":"grow","box":"set-property:high","from":{"item":"it"},"set":{"to":3},"then":"put"}
            {"name":"there","box":"get-property:place","from":{"item":"other"}}
            {"name":"put","box":"set-property:place","from":{"item":"it","to":"there"}}
            """);
        Box("one", 0);
        Box("two", 5);
        Box("three", 9);
        Add("shape", "three");
        var before = _host.State();
        Clock.RunTo(Level, 0.25);
        Assert.Equal("", Message());
        var thing = Thing("one");
        Assert.Equal(5.5, thing.Pose.Position.X, 4);
        var piece = Assert.Single(thing.Pieces);
        Assert.Contains("gold", LevelJson.Serialize(piece), StringComparison.Ordinal);
        var bounds = piece.Bounds();
        Assert.Equal((1, 3, 1), (Math.Round(bounds!.Value.Max.X - bounds!.Value.Min.X, 3), Math.Round(bounds!.Value.Max.Y - bounds!.Value.Min.Y, 3), Math.Round(bounds!.Value.Max.Z - bounds!.Value.Min.Z, 3)));
        Assert.Equal(before, _host.State());
        Clock.Stop(Level);
        Assert.Empty(Level.Motion.Things);
        Assert.Empty(Level.Motion.Parts);
    }

    [Fact]
    public void WhatIsHidden_IsNotThere_AndComesBack()
    {
        Box("one", 0);
        Box("two", 5);
        WriteSet(Point("one"), "visible", "false");
        Add("set", "two");
        Clock.RunTo(Level, 0.25);
        Assert.Equal("", Message());
        Assert.True(Level.Motion.IsCovered(Find("one")));
        Assert.DoesNotContain(Level.Motion.Things, thing => thing.Name == "one" && thing.Pieces.Length > 0);
        Clock.Stop(Level);
        Assert.False(Level.Motion.IsCovered(Find("one")));
    }

    [Fact]
    public void AnotherNameBreaksNothing_AndSomethingGoneIsSaidInWords()
    {
        Box("one", 0);
        Box("two", 5);
        WriteSet(Point("one"), "material", "\"gold\"");
        Add("set", "two");
        Level.Registry.Set(Find("one"), new ObjectName("first"));
        Clock.RunTo(Level, 0.25);
        Assert.Equal("", Message());
        Assert.Contains("gold", LevelJson.Serialize(Thing("first").Pieces[0]), StringComparison.Ordinal);
        Clock.Stop(Level);
        _host.Do("""{"op":"delete","objects":["first"]}""");
        Clock.RunTo(Level, 0.25);
        Assert.Contains("It points at \"one\", which is not here.", Message(), StringComparison.Ordinal);
    }

    [Fact]
    public void InEveryCopy_ItIsTheOneOfThatCopy()
    {
        Box("foot", 0);
        Box("leaf", 0, 1);
        WriteSet(Point("leaf"), "material", "\"gold\"");
        Add("set", "foot");
        _host.Do("""{"op":"make_prefab","objects":["foot","leaf"],"prefab":"thing","name":"a"}""");
        _host.Do("""{"op":"place_copy","prefab":"thing","name":"b","position":[5,0,0]}""");
        _host.Do("""{"op":"place_copy","prefab":"thing","name":"c","position":[10,0,0]}""");
        Clock.RunTo(Level, 0.25);
        Assert.Equal("", Message());
        foreach (var name in (string[])["a", "b", "c"])
        {
            Assert.Contains("gold", LevelJson.Serialize(Thing(name + "/leaf").Pieces[0]), StringComparison.Ordinal);
            Assert.DoesNotContain("gold", LevelJson.Serialize(Thing(name + "/foot").Pieces[0]), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("joint_limits.most", "5", "Only while the level is stopped")]
    [InlineData("joint.at", "5", "It only tells")]
    [InlineData("motor.sped", "5", "There is no property")]
    public void WhatCannotBeSet_IsSaidBeforeItRuns(string property, string value, string message)
    {
        var problems = _host.Problems($$$"""
            {"name":"beat","box":"start","then":"set"}
            {"name":"it","box":"points-at","set":{"name":"turn"}}
            {"name":"set","box":"set-property:{{{property}}}","from":{"item":"it"},"set":{"to":{{{value}}}}}
            """);
        Assert.Contains("error", problems, StringComparison.Ordinal);
        Assert.Contains(message, problems, StringComparison.Ordinal);
    }

    [Fact]
    public void WhatAnItemHas_IsWhatItReallyHas()
    {
        Box("wheel", 0);
        Hinge("turn", "wheel", 0, ""","speed":30""");
        _host.Do("""{"op":"create_entity","name":"lamp","class":"light","position":[0,3,0]}""");
        var properties = _host.Packet.GetSingleton<IItemProperties>();
        string[] Names(string name)
        {
            return [.. properties.Of(new LevelItem(Level, Find(name))).Select(property => property.Name)];
        }

        var wheel = Names("wheel");
        Assert.Contains("high", wheel);
        Assert.Contains("loose", wheel);
        Assert.DoesNotContain("motor.speed", wheel);
        Assert.DoesNotContain("light.intensity", wheel);
        var turn = Names("turn");
        Assert.Contains("motor.speed", turn);
        Assert.Contains("joint.at", turn);
        Assert.DoesNotContain("high", turn);
        Assert.Contains("light.intensity", Names("lamp"));
        Assert.Equal(30, properties.Find("motor.speed")!.Read(new LevelItem(Level, Find("turn")))!.Value.Number);
        Assert.Equal(properties.All.Count, properties.All.Select(property => property.Name).Distinct().Count());
        // Everything that describes itself can be read without an error, whatever it is asked of.
        foreach (var entity in Level.Objects())
        {
            foreach (var property in properties.All)
            {
                property.Read(new LevelItem(Level, entity));
            }
        }
    }

    [Fact]
    public void TheSameAgain_IsTheSame()
    {
        Box("wheel", 0);
        Box("box", 5);
        Hinge("turn", "wheel", 0, ""","speed":30""");
        _host.Write("scripts/swing.script", """
            {"fluint_script":1,"beat":0.0083}
            {"name":"beat","box":"beat","then":"set"}
            {"name":"it","box":"points-at","set":{"name":"turn"}}
            {"name":"at","box":"get-property:joint.at","from":{"item":"it"}}
            {"name":"less","box":"minus","from":{"b":"at"},"set":{"a":40}}
            {"name":"set","box":"set-property:motor.speed","from":{"item":"it","to":"less"}}
            """);
        Add("swing", "box");
        Clock.RunTo(Level, 1.5);
        Assert.Equal("", Message());
        var once = Joint("turn").Value;
        Clock.Stop(Level);
        Clock.RunTo(Level, 0.3);
        Clock.RunTo(Level, 0.31);
        Clock.RunTo(Level, 1.5);
        Assert.Equal(once, Joint("turn").Value);
        Assert.InRange(once!.Value, 25, 40);
    }

    // A leaf that opens by its setting, and a frame that takes its brightness from how far it is.
    private void Door()
    {
        _host.Write("scripts/door.script", """
            {"fluint_script":1,"beat":0.1}
            {"variable":"Open","type":"number","default":0,"setting":true,"min":0,"max":90}
            {"variable":"Speed","type":"number","default":10,"setting":true}
            {"name":"beat","box":"beat","then":"more"}
            {"name":"speed","box":"get:Speed"}
            {"name":"more","box":"increase:Open","from":{"by":"speed"}}
            """);
        _host.Write("scripts/frame.script", """
            {"fluint_script":1,"beat":0.1}
            {"variable":"Seen","type":"number"}
            {"name":"beat","box":"beat","then":"see"}
            {"name":"leaf","box":"points-at","set":{"name":"leaf"}}
            {"name":"open","box":"get-property:setting.Open","from":{"item":"leaf"}}
            {"name":"see","box":"set:Seen","from":{"to":"open"}}
            """);
        Box("frame", 0);
        Box("leaf", 0, 1);
        Add("door", "leaf");
        Add("frame", "frame");
    }

    private double[] Variables(string name)
    {
        return [.. _host.Packet.GetSingleton<ILevelScripts>().Inspect(Level).Actors.SelectMany(actor => actor.Variables).Where(variable => variable.Name == name).Select(variable => double.Parse(variable.Value, CultureInfo.InvariantCulture))];
    }

    [Fact]
    public void ASettingOfAnotherScript_IsReadAsItWasBeforeTheMoment()
    {
        Door();
        Clock.RunTo(Level, 0.55);
        Assert.Equal("", Message());
        var open = Assert.Single(Variables("Open"));
        Assert.Equal(open - 10, Assert.Single(Variables("Seen")));
    }

    [Fact]
    public void EveryCopyReadsItsOwn_AndACopyOffersItsSettings()
    {
        Door();
        _host.Do("""{"op":"make_prefab","objects":["frame","leaf"],"prefab":"door","name":"a"}""");
        _host.Do("""{"op":"place_copy","prefab":"door","name":"b","position":[5,0,0]}""");
        _host.Do("""{"op":"set_copy_settings","objects":["b"],"set":{"Speed":1}}""");
        _host.Do("""{"op":"place_copy","prefab":"door","name":"c","position":[10,0,0]}""");
        Box("switch", 20);
        WriteSet(Point("c"), "setting.Speed", "0");
        Add("set", "switch");
        Clock.RunTo(Level, 0.95);
        Assert.Equal("", Message());
        var (open, seen) = (Variables("Open"), Variables("Seen"));
        Assert.Equal([open[0] - 10, open[1] - 1, open[2]], seen);
        Assert.Equal(open[0], open[1] * 10, 6);
        Assert.InRange(open[2], 0, 10); // Somebody outside has stopped this one.
        Clock.Stop(Level);
        Clock.RunTo(Level, 0.05);
        Assert.True(Variables("Speed") is [10, 1, _]);
    }

    [Fact]
    public void ASettingThatIsSet_StaysWithinItsLimits()
    {
        Door();
        Box("switch", 20);
        WriteSet(Point("leaf"), "setting.Open", "500");
        Add("set", "switch");
        Clock.RunTo(Level, 0.15);
        Assert.Equal("", Message());
        Assert.InRange(Assert.Single(Variables("Open")), 90, 100);
    }

    [Fact]
    public void WhatScriptsOffer_IsAmongTheProperties()
    {
        Door();
        var properties = _host.Packet.GetSingleton<IItemProperties>();
        var speed = Assert.Single(properties.Of(new LevelItem(Level, Find("leaf"))), property => property.Name == "setting.Speed");
        Assert.Equal(10, speed.Read(new LevelItem(Level, Find("leaf")))!.Value.Number);
        _host.Do("""{"op":"set_properties","objects":["leaf"],"set":{"setting.Speed":3}}""");
        Assert.Equal("3", Assert.Single(_host.Packet.GetSingleton<ILevelScripts>().SettingsOf(Level, Find("leaf")), setting => setting.Variable.Name == "Speed").Value);
    }

    [Fact]
    public void WhatWasSet_CanBeKept()
    {
        Box("wheel", 0);
        Box("one", 5);
        Box("two", 9);
        Hinge("turn", "wheel", 0, ""","speed":30""");
        _host.Write("scripts/all.script", $$$"""
            {"fluint_script":1}
            {"name":"start","box":"start","then":"speed"}
            {"name":"turn","box":"points-at","set":{{{Point("turn")}}} }
            {"name":"one","box":"points-at","set":{{{Point("one")}}} }
            {"name":"speed","box":"set-property:motor.speed","from":{"item":"turn"},"set":{"to":12},"then":"high"}
            {"name":"high","box":"set-property:high","from":{"item":"one"},"set":{"to":3},"then":"hide"}
            {"name":"hide","box":"set-property:visible","from":{"item":"one"},"set":{"to":false}}
            """);
        Add("all", "two");
        var before = _host.State();
        Clock.RunTo(Level, 0.1);
        Assert.Equal("", Message());
        Assert.Equal(before, _host.State());
        _host.Do("""{"op":"keep_things"}""");
        Clock.Stop(Level);
        var (one, turn) = (new LevelItem(Level, Find("one")), new LevelItem(Level, Find("turn")));
        Assert.Equal((3, true), (Math.Round(one.Size.Y, 4), one.IsHidden));
        Assert.True(turn.TryGet<Motor>(out var motor));
        Assert.Equal(12, motor.Speed);
        _host.Editor.Undo(_host.Session);
        Assert.Equal(before, _host.State());
    }
}
