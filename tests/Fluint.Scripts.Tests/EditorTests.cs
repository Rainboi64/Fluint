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
    private const string Test = "materials/test.script";

    // Spots in a colour, where there are enough of two kinds of noise, and a function that is used twice.
    private const string Spots = """
        {"fluint_script":1}
        {"variable":"Much","type":"number","default":0.5,"setting":true,"min":0,"max":1,"about":"Much of it is dirty."}
        {"variable":"Tint","type":"color","default":"#6b2f14","setting":true}
        {"function":"Speckle","takes":[{"name":"at","type":"place"},{"name":"size","type":"number"}],"gives":[{"name":"value","type":"number"}]}
        {"in":"Speckle","name":"in","box":"function","at":[0,0]}
        {"in":"Speckle","name":"half","box":"divided-by","from":{"a":"in.size"},"set":{"b":2},"at":[200,100]}
        {"in":"Speckle","name":"large","box":"noise","from":{"at":"in.at","size":"in.size"},"at":[400,0]}
        {"in":"Speckle","name":"small","box":"noise","from":{"at":"in.at","size":"half"},"at":[400,200]}
        {"in":"Speckle","name":"both","box":"mix","from":{"a":"large","b":"small"},"set":{"by":0.3},"at":[600,0]}
        {"in":"Speckle","name":"out","box":"return","from":{"value":"both"},"at":[800,0]}
        {"name":"point","box":"point","then":"dirty","at":[0,0]}
        {"name":"wide","box":"call:Speckle","from":{"at":"point.at"},"set":{"size":0.6},"at":[200,300]}
        {"name":"fine","box":"call:Speckle","from":{"at":"point.at"},"set":{"size":0.1},"at":[200,500]}
        {"name":"much","box":"get:Much","at":[200,700]}
        {"name":"tint","box":"get:Tint","at":[600,300]}
        {"name":"wide enough","box":"more-than","from":{"a":"wide","b":"much"},"at":[400,300]}
        {"name":"fine enough","box":"more-than","from":{"a":"fine","b":"much"},"at":[400,500]}
        {"name":"both enough","box":"all-of","from":{"a":"wide enough","b":"fine enough"},"at":[600,500]}
        {"name":"dirty","box":"if","from":{"is":"both enough"},"then":{"yes":"spot","no":"clean"},"at":[800,0]}
        {"name":"spot","box":"surface","from":{"color":"tint"},"at":[1000,0]}
        {"name":"clean","box":"surface","set":{"roughness":0.4},"at":[1000,300]}
        """;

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

    public static TheoryData<string, string> Drawings
    {
        get
        {
            var all = new TheoryData<string, string> { { Spots, "" }, { Spots, "Speckle" }, { SurfaceCases.All.Single(one => one.Name == "ways").Text, "First" } };
            foreach (var sample in ScriptHost.SampleNames)
            {
                all.Add(ScriptHost.Sample(sample), "");
            }

            return all;
        }
    }

    [Theory]
    [MemberData(nameof(Drawings))]
    public void AMaterialIsDrawnWithoutAMistake(string script, string function)
    {
        Open(script);
        var drawing = Editor.Look(Test);
        Assert.Empty(drawing.Problems);
        var graph = Editor.Graph(drawing, function);
        Assert.Same(graph, Editor.Graph(Editor.Look(Test), function));
        var calls = drawing.Script.Boxes.Where(box => box.In == function && box.Kind.StartsWith(ScriptKinds.Call, StringComparison.Ordinal)).Select(box => box.Name).ToHashSet();
        Assert.Equal(function.Length == 0 && script.Contains("call:", StringComparison.Ordinal), calls.Count > 0);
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
    public void WhatAMaterialBeginsAndEndsWith_BelongsOutsideOfFunctions()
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

        // Every point is calculated by itself, and the box that forgets it is named.
        Change(new AddScriptVariable("Count", "number"), new AddScriptBox("increase:Count", "count", new Vector2(200, 200)), new ConnectScript("point", "count"), new ConnectScript("count", "surface"));
        Assert.Contains(Editor.Look(Test).Problems, problem => problem is { Box: "count", IsError: true });
        Assert.NotNull(Drawn("count").Problem);
    }

    [Fact]
    public void ABoxReadsLikeInThePicture()
    {
        Open(Spots);
        var much = Drawn("much");
        Assert.Equal((NodeLook.Pill, "Much"), (much.Look, much.Title));
        Assert.Equal(NodeLook.Start, Drawn("point").Look);
        var dirty = Drawn("dirty");
        Assert.Equal(["@yes", "@no"], dirty.Outputs.Select(pin => pin.Id));
        Assert.Equal(["@in", "is"], dirty.Inputs.Select(pin => pin.Id));
        // Two are used and one is free for the next; the others are only shown when they are needed.
        Assert.Equal(["a", "b", "c"], Drawn("both enough").Inputs.Where(pin => !pin.IsQuiet).Select(pin => pin.Id));
        Assert.Equal("0.6", Drawn("wide").Inputs.Single(pin => pin.Id == "size").Json);
    }

    [Fact]
    public void AMaterialIsDrawnBoxByBox_Looks_AndIsTakenBack()
    {
        Editor.Make(Test, "You");
        Change(new AddScriptVariable("Glow", "number", Default: System.Text.Json.JsonDocument.Parse("3").RootElement));
        Change(new AddScriptBox("get:Glow", At: new Vector2(0, 0)), new AddScriptBox("surface", At: new Vector2(400, 0)), new AddScriptBox("plus", "sum", new Vector2(200, 0)));
        var drawing = Change(new ConnectScript("Glow", "sum.a"), new ConnectScript("sum.result", "surface.glow"), new SetScriptBox("sum", PropertyMap.Empty.With("b", "4")));
        Assert.Empty(drawing.Problems);
        Assert.Contains("""{"name":"surface","box":"surface","from":{"glow":"sum"},"at":[400,0]}""", File());
        Assert.Equal(7, _host.Look(File()).Glow);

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
             {"name":"begin","box":"point","then":"check"}
             {"name":"check","box":"if","set":{"is":true},"then":{"yes":"set"}}
             {"name":"n","box":"get:N"}
             {"name":"set","box":"set:N","set":{"to":1}}
             {"name":"a","box":"plus","set":{"a":1,"b":1}}
             {"name":"b","box":"plus","from":{"a":"a"},"set":{"b":1}}
             {"name":"place","box":"place","set":{"east":1,"up":2,"south":3}}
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
        Open(Spots);
        var drawing = Change(new RenameScriptVariable("Much", "Dirt"));
        Assert.Empty(drawing.Problems);
        Assert.DoesNotContain("\"Much\"", File());
        Assert.DoesNotContain(":Much", File());
        Assert.Contains("\"about\":\"Much of it", File());
        Assert.Contains("There is \"Tint\" already", Refused(new RenameScriptVariable("Dirt", "Tint")));
    }

    [Fact]
    public void ARenamedFunctionAndItsPinsAreFollowedInOtherScripts()
    {
        Open("""
             {"function":"Branch","takes":[{"name":"Length","type":"number"}],"gives":[{"name":"value","type":"number"}]}
             {"name":"surface","box":"surface","from":{"glow":"mine"}}
             {"name":"mine","box":"call:Branch","set":{"Length":4}}
             {"in":"Branch","name":"in","box":"function"}
             {"in":"Branch","name":"half","box":"divided-by","from":{"a":"in"},"set":{"b":2}}
             {"in":"Branch","name":"out","box":"return","from":{"value":"half"}}
             """);
        Open("""
             {"name":"surface","box":"surface","from":{"glow":"branch"}}
             {"name":"branch","box":"materials/test.script:Branch","set":{"Length":1}}
             """, "materials/other.script");
        Assert.Empty(Editor.Look("materials/other.script").Problems);
        Change(new RenameScriptFunction("Branch", "Twig"), new RenameScriptPin("Twig", "Length", "Long"));
        Assert.Empty(Editor.Look(Test).Problems);
        Assert.Empty(Editor.Look("materials/other.script").Problems);
        Assert.Contains("""{"name":"branch","box":"materials/test.script:Twig","set":{"Long":1}""", File("materials/other.script"));
    }

    [Fact]
    public void AVariableThatGetsAnotherTypeLosesWhatDoesNotFit()
    {
        Open("""{"variable":"N","type":"number","default":2,"setting":true,"min":0,"max":5}""");
        var variable = Assert.Single(Change(new SetScriptVariable("N", "truth")).Script.Variables);
        Assert.Equal(("truth", null, null, null, true), (variable.Type, variable.Default, variable.Min, variable.Max, variable.IsSetting));
        Assert.False(Assert.Single(Change(new SetScriptVariable("N", Per: ScriptPer.Run)).Script.Variables).IsSetting);
        Assert.Contains("There is no type", Refused(new SetScriptVariable("N", "money")));
    }

    [Fact]
    public void SomeBoxesBecomeAFunction_AndTheScriptDoesTheSame()
    {
        const string text = """
                            {"variable":"N","type":"number","per":"run","default":1}
                            {"name":"begin","box":"point","then":"first"}
                            {"variable":"M","type":"number","default":3}
                            {"name":"m","box":"get:M"}
                            {"name":"n","box":"get:N"}
                            {"name":"twice","box":"times","from":{"a":"m"},"set":{"b":2}}
                            {"name":"first","box":"set:N","from":{"to":"twice"},"then":"second"}
                            {"name":"second","box":"set:N","from":{"to":"more"},"then":"surface"}
                            {"name":"surface","box":"surface","from":{"glow":"n"}}
                            {"name":"more","box":"plus","from":{"a":"n","b":"twice"}}
                            """;
        Assert.Equal(12, _host.Look(text).Glow);
        Open(text);
        var drawing = Change(new GatherScript(["twice", "first"], "Double"));
        Assert.Empty(drawing.Problems);
        var function = Assert.Single(drawing.Script.Functions);
        Assert.Equal(["m"], function.Takes.Select(pin => pin.Name));
        Assert.Equal(["twice"], function.Gives.Select(pin => pin.Name));
        Assert.Equal(["Double", "begin", "m", "more", "n", "second", "surface"], drawing.Script.Boxes.Where(box => box.In.Length == 0).Select(box => box.Name).Order(StringComparer.Ordinal));
        Assert.Contains("call:Double", File());
        Assert.Equal(12, _host.Look(File()).Glow);
        Editor.Undo(Test, "You");
        Assert.Empty(Editor.Look(Test).Script.Functions);
    }

    [Fact]
    public void ALoopBecomesAFunctionOnlyAsAWhole()
    {
        Open(SurfaceCases.All.Single(one => one.Name == "ways").Text);
        Assert.Contains("goes on", Refused(new GatherScript(["sum up", "low"], "Part")));
        Assert.Contains("cannot be in another function", Refused(new GatherScript(["p", "side"], "Part")));
        Assert.Empty(Change(new GatherScript(["sum up", "odd", "is odd", "low", "add", "add less", "rounds"], "Sum up")).Problems);
    }

    [Fact]
    public void WhatWasCopiedGetsNewNames_AndItsVariables()
    {
        Open(Spots);
        var piece = ScriptPiece.Of(Editor.Look(Test).Script, "", new HashSet<string> { "tint", "wide enough", "much" });
        Assert.NotNull(piece);
        Change(new PasteScript(piece, new Vector2(500, 500)));
        Assert.Equal("much 2", Assert.Single(Box("wide enough 2").From).Box);

        Open("", "materials/empty.script");
        var other = Editor.Change("materials/empty.script", [new PasteScript(piece, Vector2.Zero)], "You");
        Assert.Equal(["Much", "Tint"], other.Script.Variables.Select(variable => variable.Name).Order(StringComparer.Ordinal));
        Assert.Contains(other.Script.Boxes, box => box.Name == "wide enough" && box.Position.X >= 0);
    }

    [Fact]
    public void AScriptWithoutPlacesGetsThem_WhenOneBoxIsMoved()
    {
        Open("""
             {"name":"begin","box":"point","then":"wait"}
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
        Open(Spots);
        Change(new AddScriptNote("Where it is dirty", new Vector2(180, 260), new Vector2(420, 300)));
        var before = Inside();
        Assert.Contains("wide", before);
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
             {"variable":"far","type":"number","per":"run"}
             {"name":"begin","box":"point"}
             {"name":"surface","box":"surface"}
             """);
        var drawing = Change(new AddScriptBox("set:far", "keep"), new ConnectScript("begin", "keep"), new AddScriptBox("if", "check"), new ConnectScript("keep", "check"));
        Assert.Contains(drawing.Problems, problem => problem.Box == "keep");
        Assert.Contains("keep", File());
        Assert.NotNull(Drawn("keep").Problem);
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
        Open(Spots);
        var drawing = Editor.Look(Test);
        var all = Editor.Choices(drawing, "");
        Assert.Contains(all, choice => choice.Kind == "set:Much");
        Assert.Equal(all.Count, all.Select(choice => choice.Kind).Distinct().Count());
        foreach (var end in new[] { new NodeEnd("wide enough", "result", true), new NodeEnd("tint", "value", true), new NodeEnd("point", "at", true), new NodeEnd("point", "@", true) })
        {
            var some = Editor.Choices(drawing, "", end);
            Assert.InRange(some.Count, 3, all.Count - 1);
            // Whatever is offered can be connected.
            foreach (var choice in some)
            {
                Editor.Change(Test, [new AddScriptBox(choice.Kind, "new one"), end.Pin.StartsWith('@') ? new ConnectScript("point", "new one") : new ConnectScript($"{end.Box}.{end.Pin}", $"new one.{choice.Pin}")], "You");
                Editor.Undo(Test, "You");
            }
        }

        var back = Editor.Choices(drawing, "", new NodeEnd("fine", "size", false));
        Assert.Contains(back, choice => choice is { Kind: "get:Much", Pin: "value" });
        Assert.DoesNotContain(back, choice => choice.Kind == "get:Tint");
    }

    [Fact]
    public void TheFirstLineCanBeSet()
    {
        Open("");
        Change(new SetScript("It shines."));
        Assert.StartsWith("""{"fluint_script":1,"about":"It shines."}""", File());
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
