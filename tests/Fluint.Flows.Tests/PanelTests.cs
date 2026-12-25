//
// PanelTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Globalization;
using Fluint.Layer.Commands;
using Fluint.Layer.Flows;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Flows.Tests;

/// <summary>The flow panel, used as a person uses it: with the mouse on the drawing, the keyboard, and the controls beside it.</summary>
public sealed class PanelTests(ITestOutputHelper output) : IDisposable
{
    private const string Small = """
        {"fluint_flow":1,"settings":{"speed":2}}
        {"name":"clock","box":"clock","at":[0,0],"to":{"out":["find.when"]}}
        {"name":"find","box":"find","set":{"class":"ant"},"at":[200,0],"to":{"out":["turn.in"]}}
        {"name":"turn","box":"turn","set":{"degrees":10},"at":[400,0]}
        """;

    private readonly FlowHost _host = new();

    private FlowView View => _host.Workspace.Flows.View;

    private IFlowEditor Editor => _host.Packet.GetSingleton<IFlowEditor>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private Person Open(string text = Small, string path = "flows/a.flow")
    {
        _host.Write(path, text);
        return OpenAt(path);
    }

    private Person OpenAt(string path)
    {
        Opener.Open(path, "You");
        return new Person(_host);
    }

    private IFileOpener Opener => _host.Packet.GetInstances().OfType<IFileOpener>().Single(opener => opener.CanOpen("flows/a.flow"));

    private FlowDocument Flow(string path = "flows/a.flow")
    {
        return Editor.Look(path).Flow;
    }

    private string Sample(string name)
    {
        _host.Write($"flows/{name}.flow", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", $"{name}.flow")));
        return $"flows/{name}.flow";
    }

    // ---------------------------------------------------------------------------------------------------------
    // Looking
    // ---------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("tree")]
    [InlineData("life")]
    [InlineData("ants")]
    [InlineData("snowflake")]
    public void ASampleIsShownWholeAndItsFileStaysTheSame(string name)
    {
        var path = Sample(name);
        var before = _host.Project.Read(path);
        var person = OpenAt(path);
        person.Move(new Vector2(500, 300));
        person.Frame(3);
        foreach (var box in Flow(path).Boxes)
        {
            var at = person.On(box.Name);
            Assert.InRange(at.X, 0, person.Size.X);
            Assert.InRange(at.Y, 0, person.Size.Y);
        }

        Assert.True(person.Drawn.Curves >= Flow(path).Boxes.Sum(box => box.Wires.Length));
        Assert.Equal(before, _host.Project.Read(path));
    }

    [Fact]
    public void WithoutAFlowAllOfThemAreListedAndANewOneCanBeMade()
    {
        _host.Write("flows/a.flow", Small);
        var person = new Person(_host);
        Assert.Contains(person.Seen, control => control.Id == "flow.flows/a.flow");
        person.Use("new", "my first");
        Assert.Equal("flows/my first.flow", View.Path);
        Assert.Empty(Flow("flows/my first.flow").Boxes);
        person.Use("way.all");
        person.Use("flow.flows/a.flow");
        Assert.Equal("flows/a.flow", View.Path);

        person.Use("way.all");
        person.Use("new", "a");
        Assert.Null(View.Path);
        Assert.Contains("already", person.All);
    }

    [Fact]
    public void TheWheelMakesItLargerAtTheMouseAndTheFingersSlideIt()
    {
        var person = Open();
        var at = person.On("turn");
        var scale = View.Cameras["flows/a.flow"].Scale;
        person.Move(at, new CanvasInput { Wheel = 3 });
        Assert.True(View.Cameras["flows/a.flow"].Scale > scale);
        Assert.True((person.On("turn") - at).Length() < 0.5f, "What was at the mouse moved away.");
        person.Move(at, new CanvasInput { Pan = new Vector2(30, -12) });
        Assert.True((person.On("turn") - at - new Vector2(30, -12)).Length() < 0.5f);
        person.Drag(new Vector2(20, 600), new Vector2(60, 610), MouseButton.Middle);
        Assert.True((person.On("turn") - at - new Vector2(70, -2)).Length() < 0.5f);
        person.Press(Key.F);
        Assert.True((person.On("turn") - at).Length() < 0.5f);
        Assert.Empty(Editor.Look("flows/a.flow").Undo);
    }

    [Fact]
    public void AfterAMomentTheMouseExplainsAPort()
    {
        var person = Open();
        person.Move(person.Input("find", "when"));
        Assert.DoesNotContain(person.Drawn.Texts, text => text.Contains("signal", StringComparison.Ordinal));
        Patient.Until(() => person.Drawn.Texts.Any(text => text.Contains("signal", StringComparison.Ordinal)), () => person.Frame());
    }

    [Fact]
    public void WhatIsWrongIsMarkedAndSaid()
    {
        var person = Open("""
            {"fluint_flow":1}
            {"name":"a","box":"nobody-knows-this","at":[0,0]}
            {"name":"b","box":"turn","set":{"degrees":"much"},"at":[300,0]}
            """);
        Assert.Contains("nobody-knows-this", person.All);
        person.Click(person.On("b"));
        Assert.Contains(person.Seen, control => control.Text.Contains("degrees", StringComparison.OrdinalIgnoreCase) && control.Text.Contains("number", StringComparison.Ordinal));
        person.Use("set.degrees", "5");
        Assert.All(Editor.Look("flows/a.flow").Problems, problem => Assert.Equal("a", problem.Box));
    }

    // ---------------------------------------------------------------------------------------------------------
    // The mouse
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void BoxesAreSelectedAndMovedTogetherInOneStep()
    {
        var person = Open();
        person.Click(person.On("clock"));
        Assert.Equal(["clock"], View.Selected);
        person.Click(person.On("turn"), shift: true);
        Assert.Equal(["clock", "turn"], View.Selected.Order());

        var bytes = _host.Project.Read("flows/a.flow");
        var scale = View.Cameras["flows/a.flow"].Scale;
        person.Drag(person.On("turn"), person.On("turn") + new Vector2(43, 28) * scale, onTheWay: () => Assert.Equal(bytes, _host.Project.Read("flows/a.flow")));
        Assert.Equal((new Vector2(40, 30), new Vector2(200, 0), new Vector2(440, 30)), (Flow().Find("clock")!.Position, Flow().Find("find")!.Position, Flow().Find("turn")!.Position));
        Assert.Single(Editor.Look("flows/a.flow").Undo);
        person.Press(Key.Z, true);
        Assert.Equal(bytes, _host.Project.Read("flows/a.flow"));
        person.Press(Key.Z, true, true);
        Assert.Equal(new Vector2(40, 30), Flow().Find("clock")!.Position);

        person.Click(new Vector2(20, 650));
        Assert.Empty(View.Selected);
        person.Drag(person.On("find") + new Vector2(-80, -90), person.On("turn") + new Vector2(10, 10));
        Assert.Equal(["find", "turn"], View.Selected.Order());
    }

    [Fact]
    public void EscPutsADragBack()
    {
        var person = Open();
        var isPressed = false;
        person.Drag(person.On("turn"), person.On("turn") + new Vector2(60, 60), onTheWay: () =>
        {
            if (!isPressed)
            {
                isPressed = true;
                person.Frame(new CanvasInput { Held = MouseButton.Left, Keys = [Key.Escape], HasKeyboard = true });
            }
        });
        Assert.Equal(new Vector2(400, 0), Flow().Find("turn")!.Position);
        Assert.Empty(Editor.Look("flows/a.flow").Undo);
    }

    [Fact]
    public void AWireIsPulledFromEitherEndAndSaysWhyItDoesNotFit()
    {
        var person = Open("""
            {"fluint_flow":1}
            {"name":"cells","box":"cells","at":[0,0]}
            {"name":"clock","box":"clock","at":[0,200]}
            {"name":"count","box":"count","at":[300,0]}
            {"name":"move","box":"move","at":[300,200]}
            """);
        person.Drag(person.Output("cells", "out"), person.Input("count", "in"));
        Assert.Equal(new FlowWire("out", "count", "in"), Assert.Single(Flow().Find("cells")!.Wires));

        // The other way round, and onto the middle of the box.
        person.Drag(person.Input("count", "in"), person.On("clock"));
        Assert.Equal(new FlowWire("out", "count", "in"), Assert.Single(Flow().Find("clock")!.Wires));

        var isSaid = false;
        person.Drag(person.Output("clock", "out"), person.Input("move", "in"), onTheWay: () => isSaid |= person.Drawn.Texts.Any(text => text.Contains("needs", StringComparison.Ordinal)));
        Assert.True(isSaid, "The reason was not at the mouse.");
        Assert.Single(Flow().Find("clock")!.Wires);
        Assert.Contains("needs", person.All);
    }

    [Fact]
    public void AWireOnFreeGroundOffersTheBoxesThatFit()
    {
        var person = Open();
        person.Drag(person.Output("clock", "out"), person.Output("clock", "out") + new Vector2(20, 200));
        var offered = person.MenuOf("add").Select(item => item.Id).ToList();
        Assert.Contains("calculate", offered);
        Assert.DoesNotContain("move", offered);
        person.Use("add.calculate");
        Assert.Contains(new FlowWire("out", "calculate", "in"), Flow().Find("clock")!.Wires);
        Assert.Equal(["calculate"], View.Selected);
        Assert.Single(Editor.Look("flows/a.flow").Undo);
        Assert.True((person.Input("calculate", "in") - person.Output("clock", "out") - new Vector2(20, 200)).Length() < 8);

        // And from an input, to what can come before it.
        person.Drag(person.Input("find", "when"), person.Input("find", "when") + new Vector2(-20, 300));
        person.Use("add.count");
        Assert.Equal(new FlowWire("out", "find", "when"), Assert.Single(Flow().Find("count")!.Wires));

        // Esc closes the menu, and nothing has happened.
        person.Drag(person.Output("clock", "out"), person.Output("clock", "out") + new Vector2(20, 200));
        person.Press(Key.Escape);
        Assert.Equal(2, Editor.Look("flows/a.flow").Undo.Count);
    }

    [Fact]
    public void ANumberOnABoxIsDraggedInOneStep()
    {
        var person = Open();
        person.Drag(person.Setting("turn", "degrees"), person.Setting("turn", "degrees") + new Vector2(40, 0), steps: 10, onTheWay: () => Thread.Sleep(15));
        var degrees = double.Parse(Flow().Find("turn")!.Settings["degrees"]!, CultureInfo.InvariantCulture);
        Assert.True(degrees > 10, $"It is {degrees}.");
        Assert.Single(Editor.Look("flows/a.flow").Undo);
        person.Press(Key.Z, true);
        Assert.Equal("10", Flow().Find("turn")!.Settings["degrees"]);
        person.Drag(person.Setting("turn", "degrees"), person.Setting("turn", "degrees") + new Vector2(-20, 0));
        person.Drag(person.Setting("turn", "degrees"), person.Setting("turn", "degrees") + new Vector2(-20, 0));
        Assert.Equal(2, Editor.Look("flows/a.flow").Undo.Count);
    }

    [Fact]
    public void ASettingIsTickedChosenAndTakenFromTheFlow()
    {
        var person = Open("""
            {"fluint_flow":1,"settings":{"limit":5},"grid":{"size":[8,1,8],"layers":{"alive":"small","heat":"number"}}}
            {"name":"if","box":"if","at":[0,0]}
            {"name":"read","box":"read-cells","set":{"layer":"alive"},"at":[300,0]}
            """);
        person.Click(person.Setting("read", "layer"));
        Assert.Equal(["alive", "heat"], person.MenuOf("choice").Select(item => item.Id));
        person.Use("choice.heat");
        Assert.Equal("\"heat\"", Flow().Find("read")!.Settings["layer"]);

        person.Click(person.Setting("if", "than"), MouseButton.Right);
        person.Use("setting.$limit");
        Assert.Equal("\"$limit\"", Flow().Find("if")!.Settings["than"]);
        person.Use("set.than.own");
        Assert.Equal("5", Flow().Find("if")!.Settings["than"]);
        person.Click(person.Setting("if", "than"), MouseButton.Right);
        person.Use("setting.lift");
        Assert.Equal(("5", "\"$than\""), (Flow().Settings["than"], Flow().Find("if")!.Settings["than"]));
        person.Click(person.Setting("if", "than"), MouseButton.Right);
        person.Use("setting.default");
        Assert.Null(Flow().Find("if")!.Settings["than"]);
    }

    // ---------------------------------------------------------------------------------------------------------
    // The keyboard
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void BoxesAreCopiedWithTheirWiresAlsoIntoAnotherFlow()
    {
        var person = Open();
        person.Press(Key.A, true);
        person.Press(Key.C, true);
        person.Press(Key.V, true);
        Assert.Equal(["clock", "clock 2", "find", "find 2", "turn", "turn 2"], Flow().Boxes.Select(box => box.Name));
        Assert.Equal(new FlowWire("out", "find 2", "when"), Assert.Single(Flow().Find("clock 2")!.Wires));
        Assert.Equal("10", Flow().Find("turn 2")!.Settings["degrees"]);
        Assert.Equal(["clock 2", "find 2", "turn 2"], View.Selected.Order());
        Assert.Single(Editor.Look("flows/a.flow").Undo);
        person.Press(Key.Delete);
        Assert.Equal(3, Flow().Boxes.Length);
        person.Press(Key.A, true);
        person.Press(Key.D, true);
        Assert.Equal(6, Flow().Boxes.Length);

        person.Use("way.all");
        person.Use("new", "b");
        person.Press(Key.V, true);
        Assert.Equal(["clock", "find", "turn"], Flow("flows/b.flow").Boxes.Select(box => box.Name));
    }

    [Fact]
    public void ASelectedWireIsCut()
    {
        var person = Open();
        person.Click((person.Output("find", "out") + person.Input("turn", "in")) / 2);
        Assert.Contains("find.out > turn.in", person.All);
        person.Press(Key.Backspace);
        Assert.Empty(Flow().Find("find")!.Wires);
        Assert.Equal(3, Flow().Boxes.Length);
    }

    [Fact]
    public void AFlowIsBuiltFromNothing()
    {
        var person = new Person(_host);
        person.Use("new", "blink");
        person.At = new Vector2(100, 100);
        person.Press(Key.Space);
        Assert.Contains(person.MenuOf("add"), item => item is { Id: "clock", Hint.Length: > 0 });
        person.Use("add.clock");
        person.Drag(person.Output("clock", "out"), person.Output("clock", "out") + new Vector2(100, 0));
        person.Use("add.cells");
        person.Click(new Vector2(20, 650));
        person.Use("flow.grid");
        person.Use("flow.grid.east", 6);
        person.Use("flow.layer.new", "heat");
        person.Use("flow.about", "It blinks.");
        person.Drag(person.Output("cells", "out"), person.Output("cells", "out") + new Vector2(100, 0));
        person.Use("add.write-cells");
        person.Use("set.layer", "heat");
        Assert.Empty(Editor.Look("flows/blink.flow").Problems.Where(problem => problem.IsError));
        person.Use("run.step");
        _host.Wait();
        Assert.Equal(6 * 32, _host.Runner.ReadGrid(_host.Level, "heat").Count(value => value == 1));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Inside of boxes
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void TabGoesIntoABoxOfBoxesAndOutAgain()
    {
        var person = Open();
        person.Click(person.On("find"));
        person.Click(person.On("turn"), shift: true);
        person.Use("gather.name", "spin");
        var box = Assert.Single(View.Selected);
        Assert.Equal("flows/spin.flow", Flow().Find(box)!.Node);
        Assert.Equal(["clock", box], Flow().Boxes.Select(one => one.Name).Order(StringComparer.Ordinal));

        person.Press(Key.Tab);
        Assert.Equal(["flows/a.flow", "flows/spin.flow"], View.Trail.Select(place => place.Path));
        Assert.Contains(person.Seen, control => control.Id == "way.1" && control.Text == box);
        Assert.NotNull(Flow("flows/spin.flow").Find("find"));
        person.Press(Key.Tab);
        Assert.Equal("flows/a.flow", View.Path);
        Assert.Equal([box], View.Selected);
        person.Click(person.On(box), isDouble: true);
        Assert.Equal("flows/spin.flow", View.Path);
        person.Use("way.0");
        Assert.Equal("flows/a.flow", View.Path);
        person.Press(Key.Escape);
        person.Press(Key.Tab);
        Assert.Equal("flows/a.flow", View.Path);

        person.Press(Key.Z, true);
        Assert.Equal(["clock", "find", "turn"], Flow().Boxes.Select(one => one.Name));
    }

    [Fact]
    public void ACSharpBoxWithoutSourceSaysSo()
    {
        var person = Open();
        person.Click(person.On("turn"));
        person.Press(Key.Tab);
        Assert.Contains("Fluint.Flows.Boxes", person.All);
        Assert.Contains("not here", person.All);
        Assert.True(person.Seen.Single(control => control.Id == "box.code").IsPersonOnly);
    }

    [Fact]
    public void TheCodeOfABoxIsFoundInTheSourceOfItsModule()
    {
        // Not opened here: that would start the code editor of whoever runs the tests.
        var type = AppDomain.CurrentDomain.GetAssemblies().Last(assembly => assembly.GetName().Name == "Fluint.Flows.Panel").GetType("Fluint.Flows.Panel.Source")!;
        var source = Activator.CreateInstance(type, System.Reflection.DispatchProxy.Create<Fluint.Layer.Modularity.IModuleWorkshop, Shelf>(), null);
        var find = type.GetMethod("FileOf", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Equal(Path.Combine("modules", "My.Boxes", "Boxes/Second.cs"), find.Invoke(source, ["second", "My.Boxes"]));
        Assert.Null(find.Invoke(source, ["third", "My.Boxes"]));
        Assert.Null(find.Invoke(source, ["second", "Fluint.Flows.Boxes"]));
    }

    /// <summary>A workshop with the source of one module.</summary>
    public class Shelf : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
        {
            return method!.Name switch
            {
                "get_SourceFolder" => "modules",
                "get_SourceModules" => new[] { "My.Boxes" },
                "ListFiles" => new[] { "First.cs", "Boxes/Second.cs", "notes.txt" },
                "ReadFile" => args![1] is "First.cs" ? "[FlowNode(\"first\", \"Not \\\"second\\\".\")]" : "[Reach(0)]\n[FlowNode(\"second\", \"This one.\")]",
                _ => null
            };
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Running
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void AFlowPlaysPausesAndStartsAgainWithNumbersOnItsWires()
    {
        var person = OpenAt(Sample("life"));
        person.Use("run.seed", 7);
        person.Use("run.speed", 0);
        person.Use("run.step");
        _host.Wait();
        person.Use("run.step");
        _host.Wait();
        Patient.Until(() => person.All.Contains("tick 2", StringComparison.Ordinal), () => person.Frame());
        var status = _host.Runner.GetStatus(_host.Level)!;
        Assert.Equal((7L, 2L, FlowState.Paused), (status.Seed, status.Ticks, status.State));
        Assert.True(status.Wires.Max(wire => wire.Total) > 0);
        Assert.Contains(person.Drawn.Texts, text => text.Contains(" · ", StringComparison.Ordinal) || int.TryParse(text, out _));

        // The picture of the grid is on the boxes that work with it.
        var empty = person.Drawn.Fills.Count;
        person.Use("run.play");
        Patient.Until(() => person.Drawn.Fills.Count > empty + 20, () => person.Frame(), () => $"{person.Drawn.Fills.Count} after {empty}");

        // A change while it plays counts from the next tick, and it plays on.
        person.Click(person.On("three"));
        person.Use("set.than", 2);
        Assert.Equal(1, _host.Runner.GetStatus(_host.Level)!.Changes);
        Assert.Equal(FlowState.Playing, _host.Runner.GetStatus(_host.Level)!.State);

        person.Use("run.play");
        _host.Wait();
        person.Use("run.seed", 9);
        person.Use("run.restart");
        Assert.Equal((9L, 0L), (_host.Wait().Seed, _host.Runner.GetStatus(_host.Level)!.Ticks));
        person.Use("run.stop");
        Assert.Equal(FlowState.Stopped, _host.Runner.GetStatus(_host.Level)!.State);
    }

    [Fact]
    public void AChangeThatCannotRunIsSaidAndTheOldRulesGoOn()
    {
        var person = Open("""
            {"fluint_flow":1,"beat":1,"grid":{"size":[4,1,4],"layers":{"heat":"number"}}}
            {"name":"clock","box":"clock","at":[0,0],"to":{"out":["all.when"]}}
            {"name":"all","box":"cells","at":[200,0],"to":{"out":["write.in"]}}
            {"name":"write","box":"write-cells","set":{"layer":"heat"},"at":[400,0]}
            """);
        person.Use("run.step");
        _host.Wait();
        person.Use("flow.layer.heat.remove");
        Patient.Until(() => person.All.Contains("rules from before", StringComparison.Ordinal), () => person.Frame());
        person.Use("run.step");
        Assert.Equal(2, _host.Wait().Ticks);
        person.Use("undo");
        Patient.Until(() => !person.All.Contains("rules from before", StringComparison.Ordinal), () => person.Frame());
    }

    [Fact]
    public void ATreeGrowsAgainWhileItsFlowIsChanged()
    {
        var person = OpenAt(Sample("tree"));
        Assert.DoesNotContain(person.Seen, control => control.Id == "run.play");
        person.Use("run.grow");
        var prefabs = _host.Packet.GetSingleton<IPrefabs>();
        prefabs.Update(_host.Level, TimeSpan.MaxValue);
        var tree = Assert.Single(_host.Level.Objects());
        var before = _host.Level.Growths.Of(_host.Level.IdOf(tree)).Pieces.Length;
        Patient.Until(() => person.All.Contains("One in this level grows again", StringComparison.Ordinal), () => person.Frame());
        Patient.Until(() => person.Drawn.Texts.Any(text => text.StartsWith("363", StringComparison.Ordinal) || text.StartsWith("120", StringComparison.Ordinal)), () => person.Frame());

        person.Use("flow.set.branches", 4);
        prefabs.Update(_host.Level, TimeSpan.MaxValue);
        Assert.True(_host.Level.Growths.Of(_host.Level.IdOf(tree)).Pieces.Length > before);
    }

    [Fact]
    public void NumbersAreOnTheWiresInsideOfABoxToo()
    {
        _host.Write("flows/inner.flow", """
            {"fluint_flow":1}
            {"name":"in","box":"input","at":[0,0],"to":{"out":["add.in"]}}
            {"name":"add","box":"calculate","at":[200,0],"to":{"out":["out.in"]}}
            {"name":"out","box":"output","at":[400,0]}
            """);
        var person = Open("""
            {"fluint_flow":1,"beat":1}
            {"name":"clock","box":"clock","at":[0,0],"to":{"out":["inner.in"]}}
            {"name":"inner","box":"flows/inner.flow","at":[200,0],"to":{"out":["count.in"]}}
            {"name":"count","box":"count","at":[400,0]}
            """);
        person.Use("run.step");
        output.WriteLine(string.Join('\n', _host.Wait().Wires.Select(wire => $"{wire.From} > {wire.To}: {wire.Total}")));
        Patient.Until(() => person.Drawn.Texts.Count(text => text.StartsWith("1 · ", StringComparison.Ordinal)) == 2, () => person.Frame());
        person.Click(person.On("inner"), isDouble: true);
        Patient.Until(() => person.Drawn.Texts.Count(text => text.StartsWith("1 · ", StringComparison.Ordinal)) == 2, () => person.Frame());
    }

    // ---------------------------------------------------------------------------------------------------------
    // Others
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void WhatSomebodyElseChangesIsThereAtOnceAndADragDoesNotOverwriteIt()
    {
        var person = Open();
        person.Drag(person.On("turn"), person.On("turn") + new Vector2(100, 100), onTheWay: () =>
        {
            if (Flow().Find("find 2") == null)
            {
                Editor.Change("flows/a.flow", [new AddFlowBox("find", "find 2", new Vector2(0, 300)), new RemoveFlowBox("clock")], "agent");
            }
        });
        Assert.Equal(["find", "find 2", "turn"], Flow().Boxes.Select(box => box.Name));
        Assert.NotEqual(new Vector2(400, 0), Flow().Find("turn")!.Position);

        // The box is gone while it is in the hand.
        person.Drag(person.On("turn"), person.On("turn") + new Vector2(50, 0), onTheWay: () =>
        {
            if (Flow().Find("turn") != null)
            {
                Editor.Change("flows/a.flow", [new RemoveFlowBox("turn")], "agent");
            }
        });
        Assert.Equal(["find", "find 2"], Flow().Boxes.Select(box => box.Name));
    }

    [Fact]
    public void ADamagedFileIsShownAsItWasAndNotTouched()
    {
        var person = Open();
        _host.Write("flows/a.flow", "{\"fluint_flow\":1}\n{\"name\":\"clo");
        person.Frame();
        Assert.Contains("cannot be read", person.All);
        Assert.Contains("turn", person.Drawn.Texts);
        person.Drag(person.On("turn"), person.On("turn") + new Vector2(100, 100));
        person.Press(Key.Delete);
        Assert.Equal("{\"fluint_flow\":1}\n{\"name\":\"clo", System.Text.Encoding.UTF8.GetString(_host.Project.Read("flows/a.flow")));
        _host.Write("flows/a.flow", Small);
        person.Frame();
        Assert.DoesNotContain("cannot be read", person.All);

        _host.Project.Delete("flows/a.flow");
        person.Frame();
        Assert.Contains("no flow", person.All);
    }

    [Fact]
    public void NamesWithOddLettersWork()
    {
        var person = Open("""
            {"fluint_flow":1}
            {"name":"شجرة 1","box":"clock","at":[0,0]}
            {"name":"Größe_ß-2","box":"count","at":[300,0]}
            """, "flows/häuser & بيوت.flow");
        person.Drag(person.Output("شجرة 1", "out"), person.Input("Größe_ß-2", "in"));
        Assert.Single(Flow("flows/häuser & بيوت.flow").Find("شجرة 1")!.Wires);
        person.Click(person.On("Größe_ß-2"));
        person.Use("box.rename", "樹");
        Assert.Equal(["樹"], View.Selected);
        person.Use("box.rename", "a.b");
        Assert.NotNull(Flow("flows/häuser & بيوت.flow").Find("樹"));
        Assert.Contains("a.b", person.All);
    }

    [Fact]
    public void AnAgentOpensAFlowAndPressesTheSameControls()
    {
        _host.Write("flows/a.flow", Small);
        var gateway = _host.Packet.GetSingleton<ICommandGateway>();
        var agent = CommandCaller.Agent("claude", "1");
        var opened = gateway.Invoke(agent, "flow-open", System.Text.Json.JsonSerializer.SerializeToElement(new { flow = "a" }));
        Assert.Equal(CommandStatus.Success, opened.Status);
        Assert.Equal("flows/a.flow", View.Path);
        Assert.NotEqual(CommandStatus.Success, gateway.Invoke(agent, "flow-open", System.Text.Json.JsonSerializer.SerializeToElement(new { flow = "none" })).Status);
        Assert.Equal("flows/a.flow", View.Path);

        var panel = new Person(_host);
        using (CommandContext.Enter(new CommandContext(agent, (_, _) => throw new NotSupportedException(), (_, _) => throw new NotSupportedException())))
        {
            panel.Use("box.turn");
            panel.Use("set.degrees", 45);
            panel.Use("add.forward");
        }

        Assert.Equal("45", Flow().Find("turn")!.Settings["degrees"]);
        Assert.NotNull(Flow().Find("forward"));
        Assert.All(Editor.Look("flows/a.flow").Undo, step => Assert.Contains("claude", step.By));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Time
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void FiveHundredBoxesStaySmooth()
    {
        var lines = Enumerable.Range(0, 500).Select(i => FormattableString.Invariant(
            $$$"""{"name":"box {{{i}}}","box":"calculate","at":[{{{i % 25 * 200}}},{{{i / 25 * 120}}}],"to":{"out":["box {{{(i + 1) % 500}}}.in","box {{{(i + 26) % 500}}}.in"]}}"""));
        var person = Open(string.Join('\n', lines.Prepend("""{"fluint_flow":1}""")));
        person.Move(new Vector2(500, 350));
        var work = Measured.Bytes(() => person.Frame(100)) / 100;
        var looking = Time(() => person.Frame(100)) / 100;
        person.Move(new Vector2(500, 350), new CanvasInput { Wheel = 5 });
        var near = Time(() => person.Frame(100)) / 100;
        person.Press(Key.F);
        person.Press(Key.A, true);
        var frames = 0;
        var dragging = Time(() => person.Drag(person.On("box 260"), person.On("box 260") + new Vector2(80, 60), steps: 50, onTheWay: () => frames++)) / 55;
        output.WriteLine($"look {Time(() => { for (var i = 0; i < 100; i++) { Editor.Look("flows/a.flow"); } }) / 100:0.000} ms, nodes {Time(() => { for (var i = 0; i < 100; i++) { _ = Editor.Nodes; } }) / 100:0.000} ms");
        person.At = null;
        output.WriteLine($"no mouse {Time(() => person.Frame(100)) / 100:0.00}");
        output.WriteLine($"500 boxes: {looking:0.00} ms to draw all, {near:0.00} ms near, {dragging:0.00} ms for a frame while all are dragged");
        output.WriteLine($"{work} bytes for a frame");
        Assert.InRange(work, 0, 1_500_000);
        Measured.Under(12, looking, "a frame with all");
        Measured.Under(12, near, "a frame from near");
        Measured.Under(40, dragging, "a frame of a drag");
    }

    private static double Time(Action action)
    {
        action();
        var clock = Stopwatch.StartNew();
        action();
        return clock.Elapsed.TotalMilliseconds;
    }
}
