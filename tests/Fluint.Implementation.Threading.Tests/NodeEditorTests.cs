//
// NodeEditorTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Fluint.Layer.Commands;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;
using Fluint.Tests;
using ImGuiNET;
using Assert = Xunit.Assert;
using Place = Fluint.Layer.Mathematics.Vector2;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>Boxes and wires with a real mouse in real ImGui frames. It knows nothing of scripts, so these tests do not either.</summary>
[Collection("ImGui")]
public sealed class NodeEditorTests : IDisposable
{
    private static readonly ValueInfo Number = new("value", "Value", "", ValueKind.Number, "1") { Min = 0, Max = 100, Step = 1 };
    private readonly List<NodeAction> _actions = [];
    private readonly PanelLab _lab;
    private readonly NodeView _view = new() { ShowsAll = false, Center = new Place(142, 292), Scale = 1 };

    // Two that act, one below the other, and one that gives a value. The panel is 284 wide, and at this scale and centre the drawing begins at its corner.
    private NodeGraph _graph = new()
    {
        Boxes =
        [
            new NodeBox("a", "First", new Place(10, 20)) { Inputs = [Order("in")], Outputs = [Order("then"), Value("out")] },
            new NodeBox("b", "Second", new Place(150, 20)) { Inputs = [Order("in"), Value("size") with { Value = Number, Json = "5" }, Value("on") with { Value = new ValueInfo("on", "On", "", ValueKind.Truth, null) }], Outputs = [Order("then")] },
            new NodeBox("c", "Third", new Place(10, 200)) { Inputs = [Value("size") with { Value = Number }], Outputs = [Value("out")] }
        ],
        Wires = [new NodeWire(new NodeEnd("a", "then", true), new NodeEnd("b", "in", false))],
        Frames = [new NodeFrame("#note", "A note", new Place(0, 160), new Place(120, 140))]
    };

    public NodeEditorTests()
    {
        _lab = new PanelLab(ui => _actions.AddRange(ui.Nodes("drawing", _graph, _view, new NodeLive())));
        _lab.Frame("test.first");
        _lab.Frame("test.first");
    }

    public void Dispose()
    {
        _lab.Dispose();
    }

    private static NodePin Order(string id)
    {
        return new NodePin(id, "", 0xFFFFFF) { IsOrder = true };
    }

    private static NodePin Value(string id)
    {
        return new NodePin(id, id, 0x88AAFF);
    }

    private Vector2 At(NodeEnd end)
    {
        var shape = NodeShape.Of(_graph)[end.Box];
        return Screen(shape.Box.Position + shape.PlaceOf(end)!.Value);
    }

    private Vector2 Plate(string box, string pin)
    {
        var shape = NodeShape.Of(_graph)[box];
        var (from, to) = shape.PlateOf(Array.FindIndex(shape.Inputs, one => one.Id == pin));
        return Screen(shape.Box.Position + (from + to) / 2);
    }

    private Vector2 Screen(Place place)
    {
        var screen = _view.ToScreen(place);
        return PanelLab.Origin + new Vector2(screen.X, screen.Y);
    }

    private void Drag(Vector2 from, Vector2 to, int button = 0)
    {
        var io = ImGui.GetIO();
        io.AddMousePosEvent(from.X, from.Y);
        _lab.Frame("test.first");
        _lab.Frame("test.first");
        io.AddMouseButtonEvent(button, true);
        _lab.Frame("test.first");
        for (var i = 1; i <= 5; i++)
        {
            var at = Vector2.Lerp(from, to, i / 5f);
            io.AddMousePosEvent(at.X, at.Y);
            _lab.Frame("test.first");
        }

        _lab.Frame("test.first");
        io.AddMouseButtonEvent(button, false);
        _lab.Frame("test.first");
        _lab.Frame("test.first");
    }

    private void Press(ImGuiKey key, bool command = false, bool shift = false)
    {
        var io = ImGui.GetIO();
        io.AddKeyEvent(ImGuiKey.ModCtrl, command);
        io.AddKeyEvent(ImGuiKey.ModShift, shift);
        io.AddKeyEvent(key, true);
        _lab.Frame("test.first");
        io.AddKeyEvent(key, false);
        io.AddKeyEvent(ImGuiKey.ModCtrl, false);
        io.AddKeyEvent(ImGuiKey.ModShift, false);
        _lab.Frame("test.first");
    }

    private T Only<T>() where T : NodeAction
    {
        return Assert.Single(_actions.OfType<T>());
    }

    [Fact]
    public void AClickSelects_AndADragMoves()
    {
        _lab.Click(Screen(new Place(30, 30)));
        Assert.Equal(["a"], _view.Selected);
        Drag(Screen(new Place(170, 30)), Screen(new Place(190, 70)));
        Assert.Equal(["b"], _view.Selected);
        Assert.Equal(new Place(170, 60), Only<NodeMoved>().To["b"]);
    }

    [Fact]
    public void AFrameTakesWhatIsInIt()
    {
        Drag(Screen(new Place(60, 170)), Screen(new Place(80, 190)));
        var moved = Only<NodeMoved>().To;
        Assert.Equal(["#note", "c"], moved.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new Place(30, 220), moved["c"]);
    }

    [Fact]
    public void ABoxAroundThingsSelectsThem()
    {
        Drag(Screen(new Place(3, 5)), Screen(new Place(270, 110)));
        Assert.Equal(["a", "b"], _view.Selected.Order(StringComparer.Ordinal));
        Press(ImGuiKey.Delete);
        Assert.Equal(NodeOrder.Delete, Only<NodeOrdered>().What);
    }

    [Fact]
    public void AWireIsLaidFromPinToPin()
    {
        Drag(At(new NodeEnd("c", "out", true)), At(new NodeEnd("b", "size", false)));
        Assert.Equal(new NodeConnected(new NodeWire(new NodeEnd("c", "out", true), new NodeEnd("b", "size", false))), Only<NodeConnected>());
        _actions.Clear();
        // The other way around it is the same wire.
        Drag(At(new NodeEnd("c", "size", false)), At(new NodeEnd("a", "out", true)));
        Assert.Equal(new NodeWire(new NodeEnd("a", "out", true), new NodeEnd("c", "size", false)), Only<NodeConnected>().Wire);
    }

    [Fact]
    public void AWireThatIsRefusedIsNotLaid()
    {
        _graph = _graph with { WhyNot = (_, _) => "No." };
        Drag(At(new NodeEnd("c", "out", true)), At(new NodeEnd("b", "size", false)));
        Assert.DoesNotContain(_actions, action => action is NodeConnected or NodePulled);
    }

    [Fact]
    public void AWhiteWireDoesNotFitToAValue()
    {
        Drag(At(new NodeEnd("c", "out", true)), At(new NodeEnd("b", "in", false)));
        Assert.DoesNotContain(_actions, action => action is NodeConnected);
    }

    [Fact]
    public void AWireThatIsLetGoOnNothingAsksForABox()
    {
        Drag(At(new NodeEnd("a", "out", true)), Screen(new Place(200, 300)));
        var pulled = Only<NodePulled>();
        Assert.Equal((new NodeEnd("a", "out", true), new Place(200, 300)), (pulled.From, pulled.At));
    }

    [Fact]
    public void TheEndOfAWireIsTakenOff()
    {
        _graph = _graph with { Wires = [new NodeWire(new NodeEnd("c", "out", true), new NodeEnd("b", "size", false))] };
        Drag(At(new NodeEnd("b", "size", false)), Screen(new Place(200, 300)));
        Assert.Equal(_graph.Wires[0], Only<NodeCut>().Wire);
    }

    [Fact]
    public void ANumberIsDragged_AndIsOneMovement()
    {
        Drag(Plate("b", "size"), Plate("b", "size") + new Vector2(20, 0));
        var typed = _actions.OfType<NodeTyped>().ToList();
        Assert.True(typed.Count > 1);
        Assert.Equal(("b", "size", "25"), (typed[^1].Box, typed[^1].Pin, typed[^1].Json));
        Assert.False(typed[0].IsContinuing);
        Assert.All(typed.Skip(1), one => Assert.True(one.IsContinuing));
    }

    [Fact]
    public void AClickOnANumberOpensAFieldForIt()
    {
        _lab.Type(Plate("b", "size"), "42");
        Assert.Equal(new NodeTyped("b", "size", "42"), Only<NodeTyped>());
    }

    [Fact]
    public void AClickOnATruthTurnsItOver()
    {
        _lab.Click(Plate("b", "on"));
        Assert.Equal(new NodeTyped("b", "on", "true"), Only<NodeTyped>());
    }

    [Fact]
    public void KeysAreOrders()
    {
        _lab.Click(Screen(new Place(30, 30)));
        _actions.Clear();
        Press(ImGuiKey.C, true);
        Press(ImGuiKey.V, true);
        Press(ImGuiKey.Z, true);
        Press(ImGuiKey.Z, true, true);
        Press(ImGuiKey.D, true);
        Press(ImGuiKey.Space);
        Press(ImGuiKey.Tab);
        Assert.Equal([NodeOrder.Copy, NodeOrder.Paste, NodeOrder.Undo, NodeOrder.Redo, NodeOrder.Duplicate], _actions.OfType<NodeOrdered>().Select(order => order.What));
        Only<NodeWanted>();
        Assert.Equal("a", Only<NodeOpened>().Box);
    }

    [Fact]
    public void ALockedDrawingCanBeLookedAt()
    {
        _graph = _graph with { IsLocked = true };
        Drag(Screen(new Place(170, 30)), Screen(new Place(190, 70)));
        Drag(At(new NodeEnd("c", "out", true)), At(new NodeEnd("b", "size", false)));
        _lab.Click(Plate("b", "on"));
        Assert.All(_actions, action => Assert.IsType<NodeSelected>(action));
    }

    [Fact]
    public void AnAgentReadsTheBoxes_AndTypesAValue()
    {
        var read = PanelLab.Json(_lab.Ask("panel-read", new { panel = "test.first" }));
        Assert.Contains("3 boxes and 1 wires", read);
        Assert.Contains("drawing.b.size", read);
        Assert.Equal(CommandStatus.Success, _lab.Ask("panel-set", new { panel = "test.first", control = "drawing.b.size", value = "7" }).Status);
        Assert.Equal("7", Only<NodeTyped>().Json);
        Assert.Equal(CommandStatus.Success, _lab.Ask("panel-press", new { panel = "test.first", control = "drawing.c" }).Status);
        Assert.Equal(["c"], _view.Selected);
    }

    [Fact]
    public void TidyPutsWhatComesFirstToTheLeft_AndNothingOnTopOfEachOther()
    {
        var boxes = Enumerable.Range(0, 60).Select(i => new NodeBox($"n{i}", $"Box {i}", Place.Zero) { Inputs = [Value("in")], Outputs = [Value("out")] }).ToArray();
        var wires = Enumerable.Range(1, 59).Select(i => new NodeWire(new NodeEnd($"n{i / 3}", "out", true), new NodeEnd($"n{i}", "in", false))).Where(wire => wire.From.Box != wire.To.Box).ToArray();
        var graph = new NodeGraph { Boxes = [.. boxes], Wires = [.. wires] };
        var places = NodeOrderly.Tidy(graph);
        var shapes = NodeShape.Of(graph);
        Assert.All(wires, wire => Assert.True(places[wire.From.Box].X < places[wire.To.Box].X));
        foreach (var a in places)
        {
            foreach (var b in places.Where(other => string.CompareOrdinal(other.Key, a.Key) > 0))
            {
                var apart = b.Value - a.Value;
                Assert.True(apart.X >= shapes[a.Key].Size.X || -apart.X >= shapes[b.Key].Size.X || apart.Y >= shapes[a.Key].Size.Y || -apart.Y >= shapes[b.Key].Size.Y, $"{a.Key} is on {b.Key}.");
            }
        }
    }

    [Fact]
    public void ThreeHundredBoxesAreDrawnInAFrame()
    {
        _graph = new NodeGraph
        {
            Boxes = [.. Enumerable.Range(0, 300).Select(i => new NodeBox($"n{i}", $"Box {i}", new Place(i % 20 * 160, i / 20 * 90)) { Inputs = [Order("in"), Value("size") with { Value = Number }], Outputs = [Order("then"), Value("out")] })],
            Wires = [.. Enumerable.Range(1, 299).Select(i => new NodeWire(new NodeEnd($"n{i - 1}", "then", true), new NodeEnd($"n{i}", "in", false)))]
        };
        _view.ShowsAll = true;
        for (var i = 0; i < 20; i++)
        {
            _lab.Frame("test.first");
        }

        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 50; i++)
        {
            _lab.Frame("test.first");
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"300 boxes, all in sight: {clock.Elapsed.TotalMilliseconds / 50:0.00} ms a frame"));
        Measured.Under(30, clock.Elapsed.TotalMilliseconds / 50, "300 boxes in sight");
    }
}
