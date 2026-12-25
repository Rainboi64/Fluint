//
// EditorTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Flows.Tests;

/// <summary>Drawing a flow: changes, their history, and what happens when somebody else has the file too.</summary>
public sealed class EditorTests(ITestOutputHelper output) : IDisposable
{
    private const string Path = "flows/test.flow";

    private const string Small = """
        {"fluint_flow":1,"beat":1,"settings":{"limit":3}}
        {"name":"clock","box":"clock","at":[0,0],"to":{"out":["if.in"]}}
        {"name":"if","box":"if","set":{"than":"$limit"},"at":[200,0]}

        """;

    private readonly FlowHost _host = new();

    private IFlowEditor Editor => _host.Packet.GetSingleton<IFlowEditor>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private static string Sample(string name, [CallerFilePath] string file = "")
    {
        return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file)!, "..", "..", "samples", "flows", name);
    }

    private string Text(string path = Path)
    {
        return Encoding.UTF8.GetString(_host.Project.Read(path));
    }

    private FlowDrawing Do(params FlowChange[] changes)
    {
        return Editor.Change(Path, changes, "person");
    }

    private LevelEditException Refused(params FlowChange[] changes)
    {
        var before = Text();
        var exception = Assert.Throws<LevelEditException>(() => Do(changes));
        Assert.Equal(before, Text());
        return exception;
    }

    private static JsonElement Json(string text)
    {
        return JsonDocument.Parse(text).RootElement;
    }

    [Theory]
    [InlineData("life.flow")]
    [InlineData("ants.flow")]
    [InlineData("tree.flow")]
    [InlineData("snowflake.flow")]
    public void ASampleIsDrawnAndStaysAsItIsToTheLastByte(string name)
    {
        var bytes = File.ReadAllBytes(Sample(name));
        _host.Project.Write($"flows/{name}", bytes);
        var drawing = Editor.Look($"flows/{name}");
        Assert.Empty(drawing.Problems);
        Assert.Null(drawing.Damage);
        Assert.Equal(bytes, _host.Format.Write(drawing.Flow));

        // A change that changes nothing is none.
        var box = drawing.Flow.Boxes[0];
        Assert.Same(drawing, Editor.Change(drawing.Path, [new MoveFlowBox(box.Name, box.Position)], "person"));
        Assert.Empty(Editor.Look(drawing.Path).Undo);
        Assert.Equal(bytes, _host.Project.Read(drawing.Path));

        Editor.Change(drawing.Path, [new MoveFlowBox(box.Name, new Vector2(-300, 7))], "person");
        Editor.Undo(drawing.Path, "person");
        Assert.Equal(bytes, _host.Project.Read(drawing.Path));
    }

    public static TheoryData<string> Kinds => new(Changes.Keys);

    private static readonly Dictionary<string, FlowChange> Changes = new()
    {
        ["add"] = new AddFlowBox("count", "how many", new Vector2(400, 0)),
        ["remove"] = new RemoveFlowBox("if"),
        ["move"] = new MoveFlowBox("if", new Vector2(10, 20)),
        ["rename"] = new RenameFlowBox("if", "is it more"),
        ["set"] = new SetFlowBox("if", PropertyMap.Empty.With("than", "7")),
        ["unset"] = new SetFlowBox("if", null, ["than"]),
        ["connect"] = new ConnectFlow("if.yes", "clock.when"),
        ["cut"] = new CutFlow("clock.out", "if.in"),
        ["about"] = new SetFlow("Counts."),
        ["beat"] = new SetFlow(Beat: 0.25),
        ["grid"] = new SetFlow(Grid: Json("""{"size":[8,1,8],"layers":{"heat":"number"}}""")),
        ["settings"] = new SetFlow(Settings: PropertyMap.Empty.With("limit", "5").With("more", "\"text\"")),
        ["tidy"] = new TidyFlow()
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryKindOfChangeIsSavedAndCanBeTakenBack(string kind)
    {
        _host.Write(Path, kind == "tidy" ? Small.Replace("[200,0]", "[50,300]") : kind == "connect" ? Small.Replace("\"box\":\"clock\"", "\"box\":\"find\"").Replace(",\"to\":{\"out\":[\"if.in\"]}", "") : Small);
        var before = Text();
        var after = Do(Changes[kind]);
        var changed = Text();
        Assert.NotEqual(before, changed);
        Assert.Equal(changed, Encoding.UTF8.GetString(_host.Format.Write(after.Flow)));
        Assert.Equal("person", Assert.Single(after.Undo).By);

        Editor.Undo(Path, "person");
        Assert.Equal(before, Text());
        Assert.Single(Editor.Look(Path).Redo);
        Editor.Redo(Path, "person");
        Assert.Equal(changed, Text());
        Assert.Equal("nothing_to_undo", Assert.Throws<LevelEditException>(() => Editor.Redo(Path, "person")).Code);
    }

    [Fact]
    public void AWireStaysWithARenamedBoxAndGoesWithARemovedOne()
    {
        _host.Write(Path, Small);
        Assert.Equal(new FlowWire("out", "more", "in"), Assert.Single(Do(new RenameFlowBox("if", "more")).Flow.Find("clock")!.Wires));
        Assert.Empty(Do(new RemoveFlowBox("more")).Flow.Find("clock")!.Wires);
    }

    [Fact]
    public void AWireThatDoesNotFitIsRefusedWithTheReason()
    {
        _host.Write(Path, """
            {"fluint_flow":1}
            {"name":"clock","box":"clock","at":[0,0]}
            {"name":"put","box":"place","at":[200,0]}
            {"name":"pass","box":"if","at":[200,100],"to":{"yes":["put.in"]}}
            {"name":"unfinished","box":"read-cells","at":[0,300]}
            """);
        var refused = Refused(new ConnectFlow("clock.out", "put.in"));
        Assert.Contains("needs Place, but clock.out sends Number", refused.Message);
        Assert.Equal(refused.Message, "put: " + Editor.WhyNot(Editor.Look(Path).Flow, "clock", "put"));

        // Only the whole flow shows this one, and the box that is not finished must not hide it.
        Assert.Contains("needs Place, but pass.yes sends Number", Refused(new ConnectFlow("clock.out", "pass.in")).Message);
        Assert.Contains("circle", Refused(new ConnectFlow("pass.no", "pass.in")).Message);
        Assert.Contains("no output \"nothing\"", Refused(new ConnectFlow("clock.nothing", "pass.in")).Message);
        Assert.Contains("It has in.", Refused(new ConnectFlow("clock.out", "pass.out")).Hint);
        Assert.Contains("no box \"nobody\"", Refused(new ConnectFlow("clock.out", "nobody.in")).Message);
        Assert.Contains("there are yes → put.in", Refused(new CutFlow("pass.no", "put.in")).Hint);
    }

    [Fact]
    public void ASettingThatIsNotAllowedIsRefused_AndAFlowThatIsNotWholeIsNot()
    {
        _host.Write(Path, Small);
        Assert.Contains("It has to be a number", Refused(new SetFlowBox("if", PropertyMap.Empty.With("than", "\"many\""))).Hint);
        Assert.Contains("no setting \"wrong\"", Refused(new SetFlowBox("if", PropertyMap.Empty.With("wrong", "1"))).Message);
        Assert.Contains("asks for the setting \"nothing\"", Refused(new SetFlowBox("if", PropertyMap.Empty.With("than", "\"$nothing\""))).Message);
        Assert.Contains("beat", Refused(new SetFlow(Beat: 0)).Message);
        Assert.Contains("size", Refused(new SetFlow(Grid: Json("""{"size":[0,1,1]}"""))).Message);

        // It has no layer yet, and the flow has no grid. That is an error, but one can draw on.
        var drawing = Do(new AddFlowBox("read-cells"));
        Assert.Contains(drawing.Problems, problem => problem is { IsError: true, Box: "read-cells" });
        drawing = Do(new SetFlowBox("read-cells", PropertyMap.Empty.WithText("layer", "heat")), new SetFlow(Grid: Json("""{"size":[8,1,8],"layers":{"heat":"number"}}""")));
        Assert.DoesNotContain(drawing.Problems, problem => problem.IsError);
        Assert.Contains("no layer \"cold\"", Refused(new SetFlowBox("read-cells", PropertyMap.Empty.WithText("layer", "cold"))).Message);
        Assert.Null(Do(new SetFlow(Grid: Json("false"))).Flow.Grid);
    }

    [Theory]
    [InlineData("Дерево 2", true)]
    [InlineData("شجرة", true)]
    [InlineData("a_b-c d", true)]
    [InlineData("a.b", false)]
    [InlineData("a/b", false)]
    [InlineData("a\nb", false)]
    [InlineData("\"", false)]
    [InlineData("  ", false)]
    [InlineData("🌳", false)]
    [InlineData("if", false)]
    public void ANameThatWouldNotSurviveTheFileIsRefused(string name, bool isFine)
    {
        _host.Write(Path, Small);
        if (!isFine)
        {
            Refused(new RenameFlowBox("clock", name));
            Refused(new AddFlowBox("clock", name));
            return;
        }

        Do(new RenameFlowBox("clock", name));
        Assert.Equal(name, _host.Format.Read(Path, _host.Project.Read(Path)).Boxes.Single(box => box.Node == "clock").Name);
    }

    [Fact]
    public void ManyChangesAreAllDoneOrNone_AndABoxGetsAFreeNameAndAPlace()
    {
        _host.Write(Path, Small);
        Refused(new AddFlowBox("count"), new RemoveFlowBox("nobody"));
        var drawing = Do(new AddFlowBox("count"), new AddFlowBox("count"), new ConnectFlow("clock.out", "count 2.in"));
        Assert.Single(drawing.Undo);
        Assert.Equal(["clock", "count", "count 2", "if"], drawing.Flow.Boxes.Select(box => box.Name));
        Assert.True(drawing.Places["count 2"].Y > drawing.Places["count"].Y && drawing.Places["count"].Y > drawing.Places["if"].Y);
        Assert.Contains("Did you mean count", Refused(new AddFlowBox("count-all")).Hint);
        Assert.Contains("inside of itself", Refused(new AddFlowBox(Path)).Message);
    }

    [Fact]
    public void OneMovementOfTheHandIsOneStep()
    {
        _host.Write(Path, Small);
        foreach (var number in (int[])[4, 5, 6])
        {
            Editor.Change(Path, [new SetFlowBox("if", PropertyMap.Empty.WithNumber("than", number))], "person", null, "drag 1");
        }

        Editor.Change(Path, [new SetFlowBox("if", PropertyMap.Empty.WithNumber("than", 9))], "person", null, "drag 2");
        Assert.Equal(2, Editor.Look(Path).Undo.Count);
        Editor.Undo(Path, "person");
        Assert.Equal("6", Editor.Look(Path).Flow.Find("if")!.Settings["than"]);
        Assert.Equal(Small, (Editor.Undo(Path, "person"), Text()).Item2);

        // Back to where it began.
        Editor.Change(Path, [new SetFlowBox("if", PropertyMap.Empty.WithNumber("than", 4))], "person", null, "drag 3");
        Editor.Change(Path, [new SetFlowBox("if", PropertyMap.Empty.WithText("than", "$limit"))], "person", null, "drag 3");
        Assert.Empty(Editor.Look(Path).Undo);
    }

    [Fact]
    public void AChangeFromOutsideIsSeenAndNeverWrittenOver()
    {
        _host.Write(Path, Small);
        Editor.Look(Path);
        File.WriteAllText(System.IO.Path.Combine(_host.Workspace.ProjectFolder, Path), Small.Replace("\"at\":[0,0]", "\"at\":[0,0],\"set\":{\"seconds\":2}"));

        // At once, also when the file system has not noticed yet.
        var drawing = Do(new MoveFlowBox("if", new Vector2(300, 0)));
        Assert.Equal("2", drawing.Flow.Find("clock")!.Settings["seconds"]);
        Assert.Equal([FlowDesk.Outside, "person"], drawing.Undo.Select(step => step.By));
        Assert.Contains("\"seconds\":2", Text());

        // The hand of a person and an agent at the same time: each changes only what it says.
        Editor.Change(Path, [new SetFlowBox("if", PropertyMap.Empty.WithNumber("than", 4))], "person", null, "drag");
        Editor.Change(Path, [new SetFlowBox("clock", PropertyMap.Empty.WithNumber("seconds", 3))], "agent");
        drawing = Editor.Change(Path, [new SetFlowBox("if", PropertyMap.Empty.WithNumber("than", 5))], "person", null, "drag");
        Assert.Equal(("3", "5"), (drawing.Flow.Find("clock")!.Settings["seconds"], drawing.Flow.Find("if")!.Settings["than"]));
        Assert.Equal([FlowDesk.Outside, "person", "person", "agent", "person"], drawing.Undo.Select(step => step.By));
        while (Editor.Look(Path).Undo.Count > 0)
        {
            Editor.Undo(Path, "person");
        }

        Assert.Equal(Small, Text());
    }

    [Fact]
    public void ADamagedFileStaysAsItIsUntilSomebodyCorrectsIt()
    {
        _host.Write(Path, Small);
        Do(new MoveFlowBox("if", new Vector2(300, 0)));
        const string damaged = "<<<<<<< HEAD\nnonsense";
        _host.Write(Path, damaged);
        var drawing = Editor.Look(Path);
        Assert.Contains("merge conflict", drawing.Damage);
        Assert.Equal(2, drawing.Flow.Boxes.Length);
        Refused(new MoveFlowBox("if", Vector2.Zero));
        Assert.Equal("damaged_file", Assert.Throws<LevelEditException>(() => Editor.Undo(Path, "person")).Code);
        Assert.Equal(damaged, Text());

        _host.Write(Path, Small);
        Assert.Null(Editor.Look(Path).Damage);
        _host.Project.Delete(Path);
        Assert.Contains("There is no flow", Editor.Look(Path).Damage);
        Assert.Throws<LevelEditException>(() => Do(new MoveFlowBox("if", Vector2.Zero)));
        Assert.Null(_host.Project.Find(Path));

        _host.Write("flows/never.flow", damaged);
        Assert.Contains("merge conflict", Assert.Throws<LevelEditException>(() => Editor.Look("flows/never.flow")).Message);
    }

    [Fact]
    public void ABoxWhoseModuleIsMissingIsStillDrawnAndKept()
    {
        _host.Write(Path, """
            {"fluint_flow":1}
            {"name":"clock","box":"clock","at":[0,0],"to":{"out":["odd.somewhere"]}}
            {"name":"count","box":"count","at":[400,0]}
            {"name":"odd","box":"from-another-module","set":{"power":9},"at":[200,0],"to":{"left":["count.in"]}}
            """);
        var drawing = Editor.Look(Path);
        Assert.Contains(drawing.Problems, problem => problem is { Box: "odd", IsError: true });
        var shape = FlowBoxShape.Of(drawing.Flow, Editor.Nodes)["odd"];
        Assert.Null(shape.Info);
        Assert.Equal(("somewhere", "left"), (shape.Inputs.Single().Name, shape.Outputs.Single().Name));

        drawing = Do(new MoveFlowBox("odd", new Vector2(200, 50)), new RenameFlowBox("odd", "strange"), new SetFlowBox("strange", PropertyMap.Empty.With("power", "8")));
        Assert.Equal("8", drawing.Flow.Find("strange")!.Settings["power"]);
        Assert.Equal("strange", drawing.Flow.Find("clock")!.Wires.Single().To);
        Assert.Contains("module may be missing", Refused(new ConnectFlow("clock.out", "strange.in")).Hint);
    }

    [Fact]
    public void AChangeReachesTheFlowThatRuns()
    {
        _host.Write(Path, """
            {"fluint_flow":1,"beat":0.1,"grid":{"size":[4,1,1],"layers":{"a":"number"}}}
            {"name":"clock","box":"clock","set":{"seconds":0.1},"at":[0,0],"to":{"out":["cells.when"]}}
            {"name":"cells","box":"cells","at":[200,0],"to":{"out":["write.in"]}}
            {"name":"write","box":"write-cells","set":{"layer":"a","value":1},"at":[400,0]}
            """);
        _host.Runner.Start(_host.Session, new RunStart { Path = Path, Seed = 1, Speed = 0, Ticks = 0 });
        _host.Step(3);
        Assert.Equal([1, 1, 1, 1], _host.Runner.ReadGrid(_host.Level, "a"));
        var ticks = _host.Runner.GetStatus(_host.Level)!.Ticks;

        Do(new SetFlowBox("write", PropertyMap.Empty.WithNumber("value", 7)));
        var status = _host.Step(2);
        Assert.Equal((1, ticks + 2), (status.Changes, status.Ticks));
        Assert.Equal([7, 7, 7, 7], _host.Runner.ReadGrid(_host.Level, "a"));

        // Moving a box is nothing that the run has to know.
        Do(new MoveFlowBox("write", new Vector2(400, 40)));
        Assert.Equal(1, _host.Runner.GetStatus(_host.Level)!.Changes);

        // One that breaks it is saved and drawn, and the run goes on with the last rules that worked.
        var drawing = Do(new SetFlowBox("write", null, ["layer"]));
        Assert.Contains(drawing.Problems, problem => problem is { Box: "write", IsError: true });
        status = _host.Step(1);
        Assert.Contains(status.Rejected, problem => problem.Box == "write");
        Assert.Equal(RunState.Paused, status.State);
        Editor.Undo(Path, "person");
        Assert.Empty(_host.Runner.GetStatus(_host.Level)!.Rejected);
    }

    [Fact]
    public void AFlowWithoutPlacesIsPutInOrder_AndGetsThemWithTheFirstMove()
    {
        var text = string.Join('\n', File.ReadAllLines(Sample("tree.flow")).Select(line => System.Text.RegularExpressions.Regex.Replace(line, ",\"at\":\\[[^]]*\\]", ""))) + "\n";
        _host.Write(Path, text);
        var drawing = Editor.Look(Path);
        AssertReadable(drawing);
        Assert.Equal(text, Text());

        var after = Do(new MoveFlowBox("leaf", new Vector2(5000, 0)));
        Assert.All(after.Flow.Boxes.Where(box => box.Name != "leaf"), box => Assert.Equal(drawing.Places[box.Name], box.Position));
        Assert.Equal(text, (Editor.Undo(Path, "person"), Text()).Item2);
    }

    [Theory]
    [InlineData("life.flow")]
    [InlineData("ants.flow")]
    [InlineData("tree.flow")]
    [InlineData("snowflake.flow")]
    public void TidyPutsEveryBoxWhereItCanBeRead(string name)
    {
        _host.Project.Write(Path, File.ReadAllBytes(Sample(name)));
        AssertReadable(Do(new TidyFlow()));
    }

    private void AssertReadable(FlowDrawing drawing)
    {
        var shapes = FlowBoxShape.Of(drawing.Flow, Editor.Nodes).Values.Select(shape => (shape.Box, At: drawing.Places[shape.Box.Name], shape.Size)).ToList();
        foreach (var a in shapes)
        {
            foreach (var b in shapes.Where(b => b.Box != a.Box))
            {
                Assert.False(a.At.X < b.At.X + b.Size.X && b.At.X < a.At.X + a.Size.X && a.At.Y < b.At.Y + b.Size.Y && b.At.Y < a.At.Y + a.Size.Y, $"{a.Box.Name} covers {b.Box.Name}.");
            }

            // Only a wire that leads back in a circle goes to the left, and that takes a port that sends later.
            var node = Editor.Nodes[a.Box.Node];
            Assert.All(a.Box.Wires.Where(wire => !node.Outputs.Single(port => port.Name == wire.Port).Later), wire => Assert.True(drawing.Places[wire.To].X > a.At.X));
        }
    }

    [Fact]
    public void FiveHundredBoxesAreNoWork()
    {
        var text = new StringBuilder("{\"fluint_flow\":1}\n{\"name\":\"b0\",\"box\":\"clock\",\"to\":{\"out\":[\"b1.in\"]}}\n");
        for (var i = 1; i < 500; i++)
        {
            text.Append($"{{\"name\":\"b{i}\",\"box\":\"calculate\"{(i < 499 ? $",\"to\":{{\"out\":[\"b{i + 1}.in\"{(i < 450 && i % 3 == 0 ? $",\"b{i + 40}.in\"" : "")}]}}" : "")}}}\n");
        }

        _host.Write(Path, text.ToString());
        AssertReadable(Do(new TidyFlow()));
        var clock = Stopwatch.StartNew();
        var work = Measured.Bytes(() =>
        {
            for (var i = 0; i < 10; i++)
            {
                Editor.Change(Path, [new SetFlowBox("b7", PropertyMap.Empty.WithNumber("by", i))], "person", null, "drag");
            }
        });
        output.WriteLine($"{clock.ElapsedMilliseconds / 10.0} ms and {work / 10} bytes for each change");
        Assert.InRange(work / 10, 0, 40_000_000);
        Measured.Under(3000, clock.ElapsedMilliseconds, "ten changes");
    }

    [Fact]
    public void ABoxOfBoxesDoesTheSameAsTheBoxesDid()
    {
        _host.Project.Write("flows/life.flow", File.ReadAllBytes(Sample("life.flow")));
        double[] Alive()
        {
            _host.Runner.Start(_host.Session, new RunStart { Path = "flows/life.flow", Seed = 1, Speed = 0, Ticks = 0 });
            _host.Step(60);
            var alive = _host.Runner.ReadGrid(_host.Level, "alive");
            _host.Runner.Stop(_host.Level, false);
            return alive;
        }

        var before = Alive();
        Assert.Contains(1.0, before);
        var drawing = Editor.Gather("flows/life.flow", ["count", "three", "two", "born", "die"], "flows/rules.flow", "person");
        Assert.DoesNotContain(drawing.Problems, problem => problem.IsError);
        Assert.Equal("flows/rules.flow", drawing.Flow.Find("rules")!.Node);
        Assert.Equal(["in"], Editor.Nodes["flows/rules.flow"].Inputs.Select(port => port.Name));
        Assert.Empty(Editor.Look("flows/rules.flow").Problems.Where(problem => problem.IsError));
        Assert.Equal(before, Alive());

        Editor.Undo("flows/life.flow", "person");
        Assert.Equal(File.ReadAllBytes(Sample("life.flow")), _host.Project.Read("flows/life.flow"));
        Assert.NotNull(_host.Project.Find("flows/rules.flow"));
        Assert.Equal("already_exists", Assert.Throws<LevelEditException>(() => Editor.Gather("flows/life.flow", ["count"], "flows/rules.flow", "person")).Code);
    }

    [Fact]
    public void ABoxOfBoxesTakesTheSettingsAlong()
    {
        _host.Project.Write("flows/tree.flow", File.ReadAllBytes(Sample("tree.flow")));
        var calculator = _host.Packet.GetSingleton<IGrowthCalculator>();
        var before = calculator.Grow(new GrowthStart("flows/tree.flow", 5, PropertyMap.Empty.With("branches", "2"), new GrownFrom([new Vector3(0, 0, 0)], 0)), null, CancellationToken.None);
        var drawing = Editor.Gather("flows/tree.flow", ["branches", "one further", "go on", "next"], "flows/branches.flow", "person");
        Assert.DoesNotContain(drawing.Problems, problem => problem.IsError);
        Assert.Equal(["branches", "lean", "levels"], Editor.Nodes["flows/branches.flow"].Settings.Select(setting => setting.Name));
        var after = calculator.Grow(new GrowthStart("flows/tree.flow", 5, PropertyMap.Empty.With("branches", "2"), new GrownFrom([new Vector3(0, 0, 0)], 0)), null, CancellationToken.None);
        Assert.Equal(before.Pieces.Length, after.Pieces.Length);
    }

    [Fact]
    public void ANewFlowIsEmpty()
    {
        var drawing = Editor.Make("flows/deep/new one.flow", "person");
        Assert.Empty(drawing.Flow.Boxes);
        Assert.Throws<LevelEditException>(() => Editor.Make("flows/deep/new one.flow", "person"));
        Assert.Throws<LevelEditException>(() => Editor.Make("flows/new.txt", "person"));
        Assert.Single(Editor.Change(drawing.Path, [new AddFlowBox("clock")], "person").Flow.Boxes);
    }
}
