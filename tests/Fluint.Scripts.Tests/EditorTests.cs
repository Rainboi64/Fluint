//
// EditorTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;
using Fluint.Tests;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>Drawing scripts: every change is a change of the file, and nothing that somebody wrote is lost.</summary>
public sealed class EditorTests(Xunit.Abstractions.ITestOutputHelper output) : IDisposable
{
    private const string Test = "scripts/test.script";
    private readonly ScriptHost _host = new();

    private IScriptEditor Editor => _host.Packet.GetSingleton<IScriptEditor>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private void Open(string text, string path = Test)
    {
        _host.Write(path, text.Contains("\"fluint_script\"", StringComparison.Ordinal) ? text : $"{{\"fluint_script\":1}}\n{text}");
    }

    private ScriptDrawing Change(params ScriptChange[] changes)
    {
        return Editor.Change(Test, changes, "You");
    }

    private string File(string path = Test)
    {
        return Encoding.UTF8.GetString(_host.Project.Read(path));
    }

    private ScriptBox Box(string name, string function = "")
    {
        return Assert.Single(Editor.Look(Test).Script.Boxes, box => box.Name == name && box.In == function);
    }

    private string Refused(params ScriptChange[] changes)
    {
        var before = File();
        var exception = Assert.Throws<LevelEditException>(() => Change(changes));
        Assert.Equal(before, File());
        return $"{exception.Message} {exception.Hint}";
    }

    private NodeBox Drawn(string name, string function = "")
    {
        return Assert.Single(Editor.Graph(Editor.Look(Test), function).Boxes, box => box.Id == name);
    }

    [Theory]
    [InlineData("fire", "")]
    [InlineData("life", "")]
    [InlineData("tree", "")]
    [InlineData("tree", "Branch")]
    public void EverySampleIsDrawnWithoutAMistake(string sample, string function)
    {
        Open(ScriptHost.Sample(sample));
        var drawing = Editor.Look(Test);
        Assert.Empty(drawing.Problems);
        var graph = Editor.Graph(drawing, function);
        Assert.Same(graph, Editor.Graph(Editor.Look(Test), function));
        var calls = drawing.Script.Boxes.Where(box => box.In == function && box.Kind.StartsWith(ScriptKinds.Call, StringComparison.Ordinal)).Select(box => box.Name).ToHashSet();
        Assert.Equal(sample == "tree", calls.Count > 0);
        Assert.All(graph.Boxes.Where(box => calls.Contains(box.Id)), box => Assert.Equal(NodeLook.Start, box.Look));
        var boxes = graph.Boxes.ToDictionary(box => box.Id);
        Assert.Equal(drawing.Script.Boxes.Where(box => box.In == function).Sum(box => box.From.Length + box.Then.Length), graph.Wires.Length);
        Assert.All(graph.Wires, wire =>
        {
            Assert.Contains(boxes[wire.From.Box].Outputs, pin => pin.Id == wire.From.Pin);
            Assert.Contains(boxes[wire.To.Box].Inputs, pin => pin.Id == wire.To.Pin);
            // A wire that is there can be laid again, so the rules of drawing are those of running.
            Assert.Null(Editor.WhyNot(drawing, function, wire.From, wire.To));
        });
    }

    [Fact]
    public void AMaterialIsDrawnLikeEveryScript_AndAMistakeIsAtItsBox()
    {
        Open("""
             {"variable":"Top","type":"color","default":"#c0392b","setting":true}
             {"name":"point","box":"point","at":[0,0]}
             {"name":"way","box":"parts-of-place","from":{"place":"point.facing"},"at":[200,0]}
             {"name":"surface","box":"surface","set":{"roughness":0.4},"at":[600,0]}
             """);
        Assert.Empty(Editor.Look(Test).Problems);
        Assert.Equal(["at", "on", "facing", "time"], Drawn("point").Outputs.Where(pin => !pin.IsOrder).Select(pin => pin.Id));
        Assert.Contains(Drawn("surface").Inputs, pin => pin.Id == "roughness");
        Assert.Contains("Where a surface begins", Editor.Look(Test).Reading.PinsOf(Box("point"))!.About);

        Assert.Contains(Editor.Choices(Editor.Look(Test), "", new NodeEnd("way", "up", true)), choice => choice is { Kind: "surface", Pin: "roughness" });
        Change(new AddScriptFunction("Inner"));
        Assert.DoesNotContain(Editor.Choices(Editor.Look(Test), "Inner", null), choice => choice.Kind is "point" or "surface");
        Change(new RemoveScriptFunction("Inner"));

        // A graphics card has no chance, and the box that wants it is named.
        Change(new AddScriptBox("chance", "dice", new Vector2(200, 200)), new AddScriptBox("choose", "either", new Vector2(400, 200), PropertyMap.Empty.With("yes", "1").With("no", "0")),
            new ConnectScript("dice", "either.is"), new ConnectScript("either", "surface.metalness"));
        Assert.Contains(Editor.Look(Test).Problems, problem => problem is { Box: "dice", IsError: true });
        Assert.NotNull(Drawn("dice").Problem);
    }

    [Fact]
    public void ABoxReadsLikeInThePicture()
    {
        Open(ScriptHost.Sample("fire"));
        var fire = Drawn("fire");
        Assert.Equal((NodeLook.Pill, "Fire"), (fire.Look, fire.Title));
        var beat = Drawn("beat");
        Assert.Equal((NodeLook.Start, "Every cell, each beat"), (beat.Look, beat.Title));
        var burning = Drawn("burning");
        Assert.Equal(["@yes", "@no"], burning.Outputs.Select(pin => pin.Id));
        Assert.Equal(["@in", "is"], burning.Inputs.Select(pin => pin.Id));
        Assert.Equal("Set Fire", Drawn("light").Title);
        // Three are used and one is free for the next; the others are only shown when they are needed.
        Assert.Equal(["a", "b", "c", "d"], Drawn("dry and near").Inputs.Where(pin => !pin.IsQuiet).Select(pin => pin.Id));
        Assert.Equal("Fire", PanelValues.TextOf(Drawn("any fire").Inputs.Single(pin => pin.Id == "has").Json!));
    }

    [Fact]
    public void AScriptIsDrawnBoxByBox_Runs_AndIsTakenBack()
    {
        Editor.Make(Test, "You");
        Change(new AddScriptVariable("Count", "whole"));
        Change(new AddScriptBox("start", At: new Vector2(0, 0)), new AddScriptBox("set:Count", At: new Vector2(200, 0)), new AddScriptBox("plus", "sum", new Vector2(0, 100)));
        var drawing = Change(new ConnectScript("start", "Count"), new ConnectScript("sum.result", "Count.to"), new SetScriptBox("sum", PropertyMap.Empty.With("a", "3").With("b", "4")));
        Assert.Empty(drawing.Problems);
        Assert.Contains("""{"name":"Count","box":"set:Count","from":{"to":"sum"},"at":[200,0]}""", File());
        _host.Runner.Start(_host.Session, new Layer.Playing.RunStart { Path = Test, Speed = 0, Ticks = 1 });
        _host.Wait();
        Assert.Equal("7", _host.Value("Count"));

        var full = File();
        while (Editor.Look(Test).Undo.Count > 0)
        {
            Editor.Undo(Test, "You");
        }

        Assert.Empty(Editor.Look(Test).Script.Boxes);
        while (Editor.Look(Test).Redo.Count > 0)
        {
            Editor.Redo(Test, "You");
        }

        Assert.Equal(full, File());
    }

    [Fact]
    public void AWireThatDoesNotFitIsRefusedWithTheReason()
    {
        Open("""
             {"variable":"N","type":"number"}
             {"name":"begin","box":"start","then":"check"}
             {"name":"check","box":"if","set":{"is":true},"then":{"yes":"set"}}
             {"name":"n","box":"get:N"}
             {"name":"set","box":"set:N","set":{"to":1}}
             {"name":"a","box":"plus","set":{"a":1,"b":1}}
             {"name":"b","box":"plus","from":{"a":"a"},"set":{"b":1}}
             {"name":"place","box":"place","set":{"x":1,"y":2,"z":3}}
             """);
        Assert.Contains("needs a truth", Refused(new ConnectScript("n", "check.is")));
        Assert.Contains("circle", Refused(new ConnectScript("b", "a.a")));
        Assert.Contains("circle", Refused(new ConnectScript("set", "check")));
        Assert.Contains("only works something out", Refused(new ConnectScript("begin", "a")));
        Assert.Contains("nothing comes before it", Refused(new ConnectScript("set", "begin")));
        Assert.Contains("needs a number", Refused(new ConnectScript("place", "set.to")));
        Assert.Contains("no input \"nothing\"", Refused(new ConnectScript("n", "set.nothing")));
        Assert.Contains("more than one way out", Refused(new ConnectScript("check", "set")));
        Assert.Contains("cannot be \"many\"", Refused(new SetScriptBox("a", PropertyMap.Empty.WithText("a", "many"))));
        Assert.Contains("There is no box \"iff\"", Refused(new AddScriptBox("iff")));
        Assert.Contains("There is no variable \"M\"", Refused(new AddScriptBox("get:M")));

        // All or none.
        Assert.Contains("circle", Refused(new SetScriptBox("a", PropertyMap.Empty.With("a", "5")), new ConnectScript("b", "a.a")));
        Assert.Equal("1", Box("a").Set["a"]);
    }

    [Fact]
    public void AWireTakesThePlaceOfAValue_AndAValueThatOfAWire()
    {
        Open("""
             {"name":"a","box":"plus","set":{"a":1,"b":1}}
             {"name":"b","box":"plus","set":{"a":5,"b":1}}
             """);
        Change(new ConnectScript("a", "b.a"));
        Assert.Equal((null, "a"), (Box("b").Set["a"], Assert.Single(Box("b").From).Box));
        Change(new SetScriptBox("b", PropertyMap.Empty.With("a", "2")));
        Assert.Equal("2", Box("b").Set["a"]);
        Assert.Empty(Box("b").From);
        Assert.Contains("No wire leads", Refused(new CutScript("a", "b.a")));
    }

    [Fact]
    public void ARenamedVariableKeepsAllUses()
    {
        Open(ScriptHost.Sample("fire"));
        var drawing = Change(new RenameScriptVariable("Fire", "Flame"));
        Assert.Empty(drawing.Problems);
        Assert.DoesNotContain("\"Fire\"", File().Replace("\"about\":\"Fire", "", StringComparison.Ordinal));
        Assert.Contains("""{"has":"Flame","within":1}""", File());
        Assert.Contains("There is \"Fuel\" already", Refused(new RenameScriptVariable("Flame", "Fuel")));
    }

    [Fact]
    public void ARenamedFunctionAndItsPinsAreFollowedInOtherScripts()
    {
        Open("""
             {"function":"Branch","takes":[{"name":"Length","type":"number"}],"gives":[{"name":"value","type":"number"}]}
             {"name":"begin","box":"start","then":"keep"}
             {"variable":"kept","type":"number"}
             {"name":"keep","box":"set:kept","from":{"to":"mine"}}
             {"name":"mine","box":"call:Branch","set":{"Length":4}}
             {"in":"Branch","name":"in","box":"function"}
             {"in":"Branch","name":"half","box":"divided-by","from":{"a":"in"},"set":{"b":2}}
             {"in":"Branch","name":"out","box":"return","from":{"value":"half"}}
             """);
        Open("""
             {"variable":"kept","type":"number"}
             {"name":"begin","box":"start","then":"keep"}
             {"name":"keep","box":"set:kept","from":{"to":"branch"}}
             {"name":"branch","box":"scripts/test.script:Branch","set":{"Length":1}}
             """, "scripts/other.script");
        Assert.Empty(Editor.Look("scripts/other.script").Problems);
        Change(new RenameScriptFunction("Branch", "Twig"), new RenameScriptPin("Twig", "Length", "Long"));
        Assert.Empty(Editor.Look(Test).Problems);
        Assert.Empty(Editor.Look("scripts/other.script").Problems);
        Assert.Contains("""{"name":"branch","box":"scripts/test.script:Twig","set":{"Long":1}""", File("scripts/other.script"));
    }

    [Fact]
    public void AVariableThatGetsAnotherTypeLosesWhatDoesNotFit()
    {
        Open("""{"variable":"N","type":"number","default":2,"setting":true,"min":0,"max":5}""");
        var variable = Assert.Single(Change(new SetScriptVariable("N", "truth")).Script.Variables);
        Assert.Equal(("truth", null, null, null, true), (variable.Type, variable.Default, variable.Min, variable.Max, variable.IsSetting));
        Assert.False(Assert.Single(Change(new SetScriptVariable("N", Per: ScriptPer.Cell)).Script.Variables).IsSetting);
        Assert.Contains("There is no type", Refused(new SetScriptVariable("N", "money")));
    }

    [Fact]
    public void AVariableCanBelongToTheLevel()
    {
        Open("");
        Change(new AddScriptVariable("Water", "number", Shared: true), new AddScriptVariable("Catch", "number", Setting: true), new AddScriptVariable("Way", "place"));
        Assert.Contains("""{"variable":"Water","type":"number","of":"level"}""", File());
        Assert.True(Look("Catch", new SetScriptVariable("Catch", Shared: true)) is { IsShared: true, IsSetting: false });
        Assert.True(Look("Catch", new SetScriptVariable("Catch", Setting: true)) is { IsShared: false, IsSetting: true });
        Assert.True(Look("Water", new SetScriptVariable("Water", Per: ScriptPer.Cell)) is { IsShared: true, Per: ScriptPer.Cell });
        Assert.Contains("every object", Refused(new SetScriptVariable("Water", Per: ScriptPer.Script, Shared: true, Setting: true)));
        Assert.Contains("cannot belong to the level", Refused(new SetScriptVariable("Water", Per: ScriptPer.Run, Shared: true)));
        Assert.Contains("cannot belong to the level", Refused(new SetScriptVariable("Water", "block", ScriptPer.Script)));
        Assert.False(Look("Water", new SetScriptVariable("Water", Per: ScriptPer.Run)).IsShared);

        ScriptVariable Look(string name, SetScriptVariable set)
        {
            return Change(set).Script.Variables.Single(variable => variable.Name == name);
        }
    }

    [Fact]
    public void AGridCanBeOneOfTheLevel()
    {
        Open("");
        var script = Grid("""{"name":"ground"}""");
        Assert.Equal(("ground", null), (script.GridName, script.Grid));
        Assert.Contains("\"grid\":{\"name\":\"ground\"}", File());
        script = Grid("""{"name":"ground","size":[8,1,8],"cell":2}""");
        Assert.Equal(("ground", 8, 2f), (script.GridName, script.Grid!.East, script.Grid.CellSize));
        Assert.Equal("ground", Change(new SetScript("It rains.")).Script.GridName);
        script = Grid("false");
        Assert.False(script.HasGrid);

        ScriptDocument Grid(string json)
        {
            return Change(new SetScript(Grid: System.Text.Json.JsonDocument.Parse(json).RootElement)).Script;
        }
    }

    [Fact]
    public void SomeBoxesBecomeAFunction_AndTheScriptDoesTheSame()
    {
        const string text = """
                            {"variable":"N","type":"number","default":1}
                            {"name":"begin","box":"start","then":"first"}
                            {"name":"n","box":"get:N"}
                            {"name":"twice","box":"times","from":{"a":"n"},"set":{"b":2}}
                            {"name":"first","box":"set:N","from":{"to":"twice"},"then":"second"}
                            {"name":"second","box":"set:N","from":{"to":"more"}}
                            {"name":"more","box":"plus","from":{"a":"n","b":"twice"}}
                            """;
        Assert.Equal("6", ScriptHost.Run(text)["N"]);
        Open(text);
        var drawing = Change(new GatherScript(["twice", "first"], "Double"));
        Assert.Empty(drawing.Problems);
        var function = Assert.Single(drawing.Script.Functions);
        Assert.Equal(["n"], function.Takes.Select(pin => pin.Name));
        Assert.Equal(["twice"], function.Gives.Select(pin => pin.Name));
        Assert.Equal(["Double", "begin", "more", "n", "second"], drawing.Script.Boxes.Where(box => box.In.Length == 0).Select(box => box.Name).Order(StringComparer.Ordinal));
        Assert.Contains("call:Double", File());
        Assert.NotNull(ScriptHost.Run(File())["N"]);
        Editor.Undo(Test, "You");
        Assert.Empty(Editor.Look(Test).Script.Functions);
    }

    [Fact]
    public void ALoopBecomesAFunctionOnlyAsAWhole()
    {
        Open(ScriptHost.Sample("tree"));
        Assert.Contains("goes on", Refused(new GatherScript(["wood", "go on"], "Part", "Branch")));
        Assert.Contains("cannot be in another function", Refused(new GatherScript(["begin", "wood"], "Part", "Branch")));
        Assert.Empty(Change(new GatherScript(["go on", "three", "Branch", "steps are left", "one less", "shorter", "around", "leaning"], "Smaller ones", "Branch")).Problems);
    }

    [Fact]
    public void WhatWasCopiedGetsNewNames_AndItsVariables()
    {
        Open(ScriptHost.Sample("fire"));
        var piece = ScriptPiece.Of(Editor.Look(Test).Script, "", new HashSet<string> { "any fire", "dry and near", "fuel" });
        Assert.NotNull(piece);
        Change(new PasteScript(piece, new Vector2(500, 500)));
        Assert.Equal(["any fire 2", "fuel 2"], Box("dry and near 2").From.Select(wire => wire.Box).Order(StringComparer.Ordinal));

        Open("", "scripts/empty.script");
        var other = Editor.Change("scripts/empty.script", [new PasteScript(piece, Vector2.Zero)], "You");
        Assert.Equal(["Fire", "Fuel"], other.Script.Variables.Select(variable => variable.Name).Order(StringComparer.Ordinal));
        Assert.Contains(other.Script.Boxes, box => box.Name == "any fire" && box.Position.X >= 0);
    }

    [Fact]
    public void AScriptWithoutPlacesGetsThem_WhenOneBoxIsMoved()
    {
        Open("""
             {"name":"begin","box":"start","then":"wait"}
             {"name":"wait","box":"if","from":{"is":"more"}}
             {"name":"more","box":"more-than","set":{"a":1,"b":2}}
             """);
        var graph = Editor.Graph(Editor.Look(Test), "");
        var places = graph.Boxes.ToDictionary(box => box.Id, box => box.Position);
        Assert.Equal(3, places.Values.Distinct().Count());
        // What comes next is to the right, and what a box needs is below it.
        Assert.True(places["begin"].X < places["wait"].X && places["more"].Y > places["wait"].Y);
        Change(new MoveScriptBox("wait", new Vector2(700, 50)));
        Assert.Equal((places["begin"], new Vector2(700, 50), places["more"]), (Box("begin").Position, Box("wait").Position, Box("more").Position));
    }

    [Fact]
    public void TidyTakesACommentAlong()
    {
        Open(ScriptHost.Sample("fire"));
        Change(new AddScriptNote("It dies", new Vector2(180, 0), new Vector2(560, 200)));
        var before = Inside();
        Assert.Contains("dies", before);
        Change(new TidyScript());
        Assert.Subset(Inside(), before);
        return;

        HashSet<string> Inside()
        {
            var graph = Editor.Graph(Editor.Look(Test), "");
            var frame = Assert.Single(graph.Frames);
            return [.. NodeShape.Of(graph).Where(pair => pair.Value.Box.Position + pair.Value.Size / 2 - frame.Position is { X: > 0, Y: > 0 } middle && middle.X < frame.Size.X && middle.Y < frame.Size.Y).Select(pair => pair.Key)];
        }
    }

    [Fact]
    public void AWholeStrokeIsOneStep()
    {
        Open("""{"name":"a","box":"plus","set":{"a":1,"b":1}}""");
        for (var i = 2; i < 9; i++)
        {
            Editor.Change(Test, [new SetScriptBox("a", PropertyMap.Empty.With("a", $"{i}"))], "You", null, "one");
        }

        Assert.Equal("Set a of \"a\"", Assert.Single(Editor.Look(Test).Undo).Label);
        Editor.Undo(Test, "You");
        Assert.Equal("1", Box("a").Set["a"]);
    }

    [Fact]
    public void AChangeFromOutsideIsAStepOfItsOwn_AndADamagedFileIsNotWrittenOver()
    {
        Open("""{"name":"a","box":"plus","set":{"a":1,"b":1}}""");
        Editor.Look(Test);
        Open("""{"name":"a","box":"plus","set":{"a":1,"b":7}}""");
        var drawing = Editor.Look(Test);
        Assert.Equal((ScriptDesk.Outside, 1), (Assert.Single(drawing.Undo).By, drawing.Touched.Count));
        Open("""{"name":"a","box":"plus","set":""");
        drawing = Editor.Look(Test);
        Assert.NotNull(drawing.Damage);
        Assert.Equal("7", Assert.Single(drawing.Script.Boxes).Set["b"]);
        Assert.Contains("cannot be changed now", Refused(new RemoveScriptBox("a")));
        Assert.True(Editor.Graph(drawing, "").IsLocked);
    }

    [Fact]
    public void AMistakeIsShownAtItsBox_AndIsSaved()
    {
        Open("""
             {"variable":"far","type":"number"}
             {"name":"begin","box":"start"}
             """);
        var drawing = Change(new AddScriptBox("set:far", "keep"), new ConnectScript("begin", "keep"), new AddScriptBox("distance", "check"), new ConnectScript("check", "keep.to"));
        Assert.Contains(drawing.Problems, problem => problem.Box == "check");
        Assert.Contains("check", File());
        Assert.NotNull(Drawn("check").Problem);
        Assert.Null(Drawn("begin").Problem);
    }

    [Fact]
    public void AnUnknownBoxLosesNothing()
    {
        Open("""
             {"name":"a","box":"plus","set":{"a":1,"b":1}}
             {"name":"gone","box":"from-a-module","set":{"how":3},"from":{"what":"a"}}
             {"name":"b","box":"plus","from":{"a":"gone.much"},"set":{"b":1}}
             """);
        var gone = Drawn("gone");
        Assert.Contains(gone.Inputs, pin => pin.Id == "what");
        Assert.Contains(gone.Outputs, pin => pin.Id == "much");
        Assert.NotNull(gone.Problem);
        Change(new MoveScriptBox("gone", new Vector2(10, 10)));
        Assert.Contains("""{"name":"gone","box":"from-a-module","set":{"how":3},"from":{"what":"a"}""", File());
    }

    [Fact]
    public void OnlyWhatFitsIsOfferedForAWire()
    {
        Open(ScriptHost.Sample("fire"));
        var drawing = Editor.Look(Test);
        var all = Editor.Choices(drawing, "");
        Assert.Contains(all, choice => choice.Kind == "set:Fire");
        Assert.Equal(all.Count, all.Select(choice => choice.Kind).Distinct().Count());
        foreach (var end in new[] { new NodeEnd("any fire", "result", true), new NodeEnd("beat", "@", true), new NodeEnd("ease", "value", true), new NodeEnd("look at", "", true) })
        {
            if (Editor.Graph(drawing, "").Boxes.All(box => box.Id != end.Box))
            {
                continue;
            }

            var output = drawing.Reading.PinsOf(drawing.Script.Boxes.First(box => box.Name == end.Box))!.Outputs.FirstOrDefault()?.Name ?? "";
            var from = end.Pin.StartsWith('@') ? end : end with { Pin = output };
            var some = Editor.Choices(drawing, "", from);
            Assert.InRange(some.Count, 3, all.Count - 1);
            // Whatever is offered can be connected.
            foreach (var choice in some)
            {
                Editor.Change(Test, [new AddScriptBox(choice.Kind, "new one"), from.Pin.StartsWith('@') ? new ConnectScript("beat", "new one") : new ConnectScript($"{from.Box}.{from.Pin}", $"new one.{choice.Pin}")], "You");
                Editor.Undo(Test, "You");
            }
        }

        var back = Editor.Choices(drawing, "", new NodeEnd("burning", "is", false));
        Assert.Contains(back, choice => choice is { Kind: "get:Fire", Pin: "value" });
        Assert.DoesNotContain(back, choice => choice.Kind == "get:Catch");
        // The beginnings stay outside of functions.
        Open(ScriptHost.Sample("tree"), "scripts/tree.script");
        Assert.DoesNotContain(Editor.Choices(Editor.Look("scripts/tree.script"), "Branch"), choice => choice.Kind == "every-cell");
    }

    [Fact]
    public void ARunGoesOnWithWhatWasDrawn()
    {
        Open("""
             {"variable":"N","type":"number"}
             {"name":"beat","box":"beat","then":"more"}
             {"name":"more","box":"increase:N","set":{"by":1}}
             """);
        _host.Runner.Start(_host.Session, new Layer.Playing.RunStart { Path = Test, Speed = 0, Ticks = 0 });
        _host.Step(3);
        var before = double.Parse(_host.Value("N"), System.Globalization.CultureInfo.InvariantCulture);
        Change(new SetScriptBox("more", PropertyMap.Empty.With("by", "100")));
        _host.Step();
        Assert.Equal(before + 100, double.Parse(_host.Value("N"), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void TheFirstLineAndTheGridCanBeSet()
    {
        Open("");
        Change(new SetScript("It lives.", 0.5, System.Text.Json.JsonDocument.Parse("""{"size":[8,1,8],"cell":1}""").RootElement));
        Assert.StartsWith("""{"fluint_script":1,"about":"It lives.","beat":0.5,"grid":{"size":[8,1,8]""", File());
        Assert.Contains("cannot be the grid", Refused(new SetScript(Grid: System.Text.Json.JsonDocument.Parse("""{"size":"big"}""").RootElement)));
        Assert.Null(Change(new SetScript(Grid: System.Text.Json.JsonDocument.Parse("false").RootElement)).Script.Grid);
    }

    [Fact]
    public void ThreeHundredBoxesAreDrawnInTime()
    {
        var lines = Enumerable.Range(0, 300).Select(i => $$"""{"name":"b{{i}}","box":"plus","set":{"b":1{{(i == 0 ? ",\"a\":1" : "")}}}{{(i == 0 ? "" : $",\"from\":{{\"a\":\"b{i - 1}\"}}")}}}""");
        Open(string.Join('\n', lines));
        Assert.Equal(300, Editor.Graph(Editor.Look(Test), "").Boxes.Length);
        Change(new SetScriptBox("b7", PropertyMap.Empty.With("b", "2")));
        TimeSpan change = default, look = default, draw = default;
        for (var i = 0; i < 20; i++)
        {
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            Change(new SetScriptBox("b7", PropertyMap.Empty.With("b", $"{i + 3}")));
            var changed = System.Diagnostics.Stopwatch.GetTimestamp();
            var drawing = Editor.Look(Test);
            var looked = System.Diagnostics.Stopwatch.GetTimestamp();
            Editor.Graph(drawing, "");
            draw += System.Diagnostics.Stopwatch.GetElapsedTime(looked);
            look += System.Diagnostics.Stopwatch.GetElapsedTime(changed, looked);
            change += System.Diagnostics.Stopwatch.GetElapsedTime(start, changed);
        }

        output.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"300 boxes: a change with its check and its file {change.TotalMilliseconds / 20:0.0} ms, looking at it again {look.TotalMilliseconds / 20:0.000} ms, making the drawing {draw.TotalMilliseconds / 20:0.00} ms"));

        Measured.Under(1000, (change + look + draw).TotalMilliseconds / 20, "A change in a script with 300 boxes");
    }
}
