//
// MachineToolTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Machines.Editor;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>A person takes a tool, clicks something, and it moves.</summary>
public sealed class MachineToolTests : IDisposable
{
    private const LevelView Front = LevelView.Front;

    private readonly MapDriver _map;
    private readonly IMachines _machines;

    // A wall with a post in front of it, and wheels, bars and boxes at it. All axes of the wheels point at the viewer.
    public MachineToolTests()
    {
        var host = new Levels.Tests.TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        _machines = host.Packet.GetSingleton<IMachines>();
        _map = new MapDriver(host, [new SelectTool(), .. ToolsOf(host)]);
        IReadOnlyList<IMapOverlay> overlays = [new JointCard(host.Packet.GetSingleton<IOutlines>(), host.Packet.GetSingleton<IMatter>())];
        _map.Map.Overlays = () => overlays;
        _map.Session.Grid = new LevelGrid(0.25f, false);
        _map.Box("post", new(-0.2f, -1, -0.5f), new(0.2f, 0.2f, 0));
        Do("""{"op": "create_cylinder", "name": "wheel", "min": [-0.5, -0.5, 0], "max": [0.5, 0.5, 0.2], "axis": "z", "sides": 32}""");
        _map.Box("plate", new(1, -1, -0.2f), new(4, 1, 0));
        Do("""{"op": "create_cylinder", "name": "large", "min": [1.5, -0.5, 0], "max": [2.5, 0.5, 0.2], "axis": "z", "sides": 32}""");
        Do("""{"op": "create_cylinder", "name": "small", "min": [2.5, -0.25, 0], "max": [3, 0.25, 0.2], "axis": "z", "sides": 32}""");
        _map.Box("floor", new(-3.5f, -1.2f, -0.5f), new(-1.5f, -1, 0.5f));
        _map.Box("crate", new(-3, -1, -0.2f), new(-2.6f, -0.6f, 0.2f));
        _map.Session.Selection = LevelSelection.Empty;
    }

    public void Dispose()
    {
        _map.Dispose();
    }

    /// <summary>All tools for machines, as the program makes them.</summary>
    internal static IReadOnlyList<IMapTool> ToolsOf(Levels.Tests.TestHost host)
    {
        var packet = host.Packet;
        var (machines, edges, finder, matter) = (packet.GetSingleton<IMachines>(), packet.GetSingleton<IRoundEdges>(), packet.GetSingleton<IJointFinder>(), packet.GetSingleton<IMatter>());
        return
        [
            new MotorTool(machines, edges, finder, matter), new HingeTool(machines, edges, finder, matter), new SliderTool(machines, edges, finder, matter), new SpringTool(machines, edges, finder, matter),
            new LooseTool(machines), new CableTool(machines, edges), new GearsTool(machines, edges, finder), new CamTool(machines, edges, finder, packet.GetSingleton<IOutlines>()), new FixedTool(machines, edges)
        ];
    }

    private void Do(string json)
    {
        var result = _map.Host.Editor.ExecuteJson(_map.Session, json);
        Assert.True(result.Ok, result.Error?.Message);
        _map.Frame();
    }

    private void Take(string tool)
    {
        _map.Map.State.Tool = tool;
        _map.Frame();
    }

    private StableId Id(string name)
    {
        return _map.Document.IdOf(Assert.Single(_map.Document.FindByName(name)));
    }

    private List<Entity> Joints => [.. _map.Document.Objects().Where(_map.Document.Registry.Has<Joint>)];

    private (JointKind Kind, string Part, string? On) Tell(Entity entity)
    {
        var joint = _map.Document.Registry.Get<Joint>(entity);
        return (joint.Kind, NameOf(joint.Part)!, NameOf(joint.On));

        string? NameOf(StableId id)
        {
            return _map.Document.Registry.TryGetEntity(id, out var one) ? _map.Document.NameOf(one) : null;
        }
    }

    // One click was one undo step, after which everything is as before.
    private void UndoIsOneStep(int steps)
    {
        Assert.Equal(steps + 1, _map.Session.History.Undo.Count);
        Assert.True(_map.Host.Editor.Undo(_map.Session).Ok);
        Assert.Equal(steps, _map.Session.History.Undo.Count);
    }

    private int Steps => _map.Session.History.Undo.Count;

    private OthersTests.Paper Drawn(Vector2? pointer = null)
    {
        var paper = new OthersTests.Paper(_map.Map.ViewOf(_map.Of(Front))!) { Pointer = pointer };
        _map.Map.Draw(paper);
        return paper;
    }

    [Fact]
    public void OneClickWithAMotorIsEnough()
    {
        Take("motor");
        Assert.Contains("Click a wheel", _map.Map.Hint);
        var steps = Steps;
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        var joint = Assert.Single(Joints);
        Assert.Equal((JointKind.Hinge, "wheel", "post"), Tell(joint));
        Assert.Equal(30, _map.Document.Registry.Get<Motor>(joint).Speed);
        MapDriver.Near(new Vector3(0, 0, 1), _map.Document.PoseOf(joint).DirectionToWorld(new(0, 1, 0)).ToVector3());
        Assert.Equal([_map.Document.NameOf(joint)], _map.Selected());
        UndoIsOneStep(steps);
        Assert.Empty(Joints);
    }

    [Fact]
    public void OneClickOnTheCardGivesAMotorItsKeys_AndTheOtherWayTurnsThem()
    {
        Take("motor");
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        Take("select");
        var joint = Assert.Single(Joints);
        var registry = _map.Document.Registry;
        var steps = Steps;
        ClickOnCard("Keys");
        Assert.Equal([(Key.W, KeyDoes.Speed, 30f), (Key.S, KeyDoes.Speed, -30f)], registry.Get<JointKeys>(joint).Items.Select(key => (key.Key, key.Does, key.Value)).OrderByDescending(key => key.Value));
        Assert.Equal(0, registry.Get<Motor>(joint).Speed);
        Assert.Contains("W S", Drawn().Texts);
        ClickOnCard("Other way");
        Assert.Equal([(Key.S, 30f), (Key.W, -30f)], registry.Get<JointKeys>(joint).Items.Select(key => (key.Key, key.Value)).OrderByDescending(key => key.Value));
        Assert.True(_map.Host.Editor.Undo(_map.Session).Ok);
        UndoIsOneStep(steps);
        Assert.Equal((30, false), (registry.Get<Motor>(joint).Speed, registry.Has<JointKeys>(joint)));
    }

    private void ClickOnCard(string word)
    {
        var place = Drawn().PlaceOf(word) + _map.Map.State.Panes[_map.Of(Front)].Position + new Vector2(4, 6);
        _map.Input.MouseLocation = place;
        _map.Frame();
        _map.Input.Press(MouseButton.Left);
        _map.Frame();
        _map.Input.Release(MouseButton.Left);
        _map.Frame();
    }

    [Fact]
    public void ItShowsWhatItFoundBeforeTheClick()
    {
        Take("motor");
        _map.Input.MouseLocation = _map.On(Front, new(0.3f, 0.1f, 0.2f));
        _map.Frame(2);
        Assert.Contains("wheel turns on post", _map.Map.Hint);
        Assert.Empty(Joints);
        var before = Drawn().InLevel;
        _map.Frame(36);
        Assert.InRange(before.Zip(Drawn().InLevel, (one, other) => (one.From - other.From).Length()).Max(), 0.05f, 0.5f);
        Assert.Contains("wheel on post", Drawn().Texts);
    }

    [Theory]
    [InlineData("hinge", "wheel", JointKind.Hinge, "post")]
    [InlineData("slider", "crate", JointKind.Slider, "floor")]
    [InlineData("spring", "crate", JointKind.Slider, "floor")]
    [InlineData("motor", "crate", JointKind.Slider, "floor")]
    public void EachToolMakesItsJoint(string tool, string part, JointKind kind, string on)
    {
        Take(tool);
        var steps = Steps;
        _map.Click(Front, _map.Document.BoundsOf(_map.Document.FindByName(part).Single())!.Value.Center + new Vector3(0.1f, 0.05f, 0));
        var joint = Assert.Single(Joints);
        Assert.Equal((kind, part, on), Tell(joint));
        Assert.Equal((tool == "motor", tool == "spring"), (_map.Document.Registry.Has<Motor>(joint), _map.Document.Registry.Has<JointSpring>(joint)));
        UndoIsOneStep(steps);
        Assert.Empty(Joints);
    }

    [Fact]
    public void AToolAddsToTheJointThereIs()
    {
        Take("hinge");
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        Take("motor");
        var steps = Steps;
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        Assert.True(_map.Document.Registry.Has<Motor>(Assert.Single(Joints)));
        Take("spring");
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        Assert.True(_map.Document.Registry.Has<JointSpring>(Assert.Single(Joints)));
        Assert.Equal(steps + 2, Steps);

        // Once more changes nothing. What it cannot be as well, it says.
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        Assert.Equal(steps + 2, Steps);
        Take("slider");
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        Assert.Contains("turns already", _map.Map.Message.Text);
        Assert.Equal(steps + 2, Steps);
    }

    [Fact]
    public void LooseFallsAndASecondClickHoldsIt()
    {
        Take("loose");
        var steps = Steps;
        _map.Click(Front, new(-2.8f, -0.8f, 0.2f));
        Assert.True(_map.Document.Registry.Has<Loose>(_map.Document.FindByName("crate").Single()));
        Assert.Equal(["crate"], _map.Selected());
        _map.Click(Front, new(-2.8f, -0.8f, 0.2f));
        Assert.False(_map.Document.Registry.Has<Loose>(_map.Document.FindByName("crate").Single()));
        Assert.Equal(steps + 2, Steps);
    }

    [Fact]
    public void LooseOnAWheelMeansWhatCarriesIt_AndScrollingTheWheelItself()
    {
        Do("""{"op": "create_joint", "kind": "hinge", "part": "small", "on": "large", "at": [2.75, 0, 0.2], "axis": [0, 0, 1]}""");
        Do("""{"op": "create_joint", "kind": "hinge", "part": "large", "on": "plate", "at": [2, 0, 0.2], "axis": [0, 0, 1]}""");
        _map.Session.Selection = LevelSelection.Empty;
        Take("loose");
        var on = new Vector3(2.75f, 0.1f, 0.2f);
        _map.Input.MouseLocation = _map.On(Front, on);
        _map.Frame(2);
        Assert.Contains("plate   Click: the whole machine is free", _map.Map.Hint);
        Assert.Contains("Scroll", _map.Map.Hint);
        _map.Wheel(-1);
        _map.Wheel(0);
        Assert.Contains("small   Click: its machine feels its weight", _map.Map.Hint);
        _map.Wheel(1);
        _map.Wheel(0);
        _map.Click(Front, on);
        Assert.True(IsLoose("plate"));
        Assert.False(IsLoose("small") || IsLoose("large"));
        Assert.Equal(["plate"], _map.Selected());
        _map.Frame();
        Assert.Contains("plate falls", _map.Map.Hint);
        _map.Click(Front, on);
        Assert.False(IsLoose("plate"));

        bool IsLoose(string name)
        {
            return _map.Document.Registry.Has<Loose>(_map.Document.FindByName(name).Single());
        }
    }

    [Fact]
    public void GearsMakeTheHingesToo()
    {
        Take("gears");
        var steps = Steps;
        _map.Click(Front, new(1.8f, 0.1f, 0.2f));
        Assert.Contains("large: now click the other wheel", _map.Map.Hint);
        _map.Click(Front, new(2.8f, 0.05f, 0.2f));
        Assert.True(Joints.Count == 3, _map.Map.Message.Text);
        Assert.Contains((JointKind.Hinge, "large", "plate"), Joints.Select(Tell));
        Assert.Contains((JointKind.Hinge, "small", "plate"), Joints.Select(Tell));
        Assert.Contains((JointKind.Gears, "large", "small"), Joints.Select(Tell));

        // The small one is half as large, so it turns twice as fast, the other way.
        var large = Joints.Single(joint => Tell(joint) == (JointKind.Hinge, "large", "plate"));
        var small = Joints.Single(joint => Tell(joint) == (JointKind.Hinge, "small", "plate"));
        Assert.True(_machines.Drive(_map.Document, _map.Document.IdOf(large), 30).Arrived);
        Assert.Equal(-60, _machines.Read(_map.Document, _map.Document.IdOf(small)).Value!.Value, 2);
        UndoIsOneStep(steps);
        Assert.Empty(Joints);
    }

    [Fact]
    public void ACableLiesOnWheelsThatTurn_AndIsTiedToEverythingElse()
    {
        Do("""[{"op": "create_joint", "kind": "hinge", "name": "a", "part": "large", "on": "plate", "at": [2, 0, 0], "axis": [0, 0, 1]}, {"op": "create_joint", "kind": "hinge", "name": "b", "part": "wheel", "on": "post", "at": [0, 0, 0], "axis": [0, 0, 1]}]""");
        Take("cable");
        var steps = Steps;
        _map.Click(Front, new(0, 0.5f, 0.2f));
        _map.Click(Front, new(2, 0.5f, 0.2f));
        var cable = _map.Document.Registry.Get<Cable>(Joints.Single(joint => Tell(joint).Kind == JointKind.Cable));
        Assert.Equal((0.5, 0.5), (Math.Round(Math.Abs(cable.Radius), 3), Math.Round(Math.Abs(cable.OnRadius), 3)));
        Assert.Equal(Math.Sign(cable.Radius), Math.Sign(cable.OnRadius));
        UndoIsOneStep(steps);
        _map.Click(Front, new(0, 0.5f, 0.2f));
        _map.Click(Front, new(-2.8f, -0.6f, 0.2f)); // The upper edge of the crate.
        cable = _map.Document.Registry.Get<Cable>(Joints.Single(joint => Tell(joint).Kind == JointKind.Cable));
        Assert.Equal((0.5, 0), (Math.Round(Math.Abs(cable.Radius), 3), cable.OnRadius));
    }

    [Fact]
    public void FixedHoldsOneThingToAnother()
    {
        Take("fixed");
        var steps = Steps;
        _map.Click(Front, new(-2.8f, -0.8f, 0.2f));
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        Assert.Equal((JointKind.Fixed, "crate", "wheel"), Tell(Assert.Single(Joints)));
        UndoIsOneStep(steps);
        _map.Click(Front, new(-2.8f, -0.8f, 0.2f));
        _map.Click(Front, new(4.6f, 3.4f, 0));
        Assert.Equal((JointKind.Fixed, "crate", null), Tell(Assert.Single(Joints)));
    }

    [Fact]
    public void WhatIsWrongIsCorrectedWithoutStartingOver()
    {
        // The axis: X turns it, X again goes back to what was found.
        Take("motor");
        _map.Input.MouseLocation = _map.On(Front, new(-2.8f, -0.8f, 0.2f));
        _map.Frame(2);
        _map.Press(Key.Y);
        _map.Click(Front, new(-2.8f, -0.8f, 0.2f));
        MapDriver.Near(new Vector3(0, 1, 0), Axis());

        // It is there now, and the mouse is still on it, so the key turns the joint.
        _map.Press(Key.X);
        MapDriver.Near(new Vector3(1, 0, 0), Axis());

        // What it sits on: Shift, then the other thing.
        _map.Session.Selection = LevelSelection.Empty;
        _map.Input.Press(Key.LeftShift);
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        _map.Input.Release(Key.LeftShift);
        Assert.Contains("wheel: now click what it sits on", _map.Map.Hint);
        _map.Click(Front, new(3.6f, 0.7f, 0));
        Assert.Contains((JointKind.Hinge, "wheel", "plate"), Joints.Select(Tell));

        Vector3 Axis()
        {
            return _map.Document.PoseOf(Assert.Single(Joints)).DirectionToWorld(new(0, 1, 0)).ToVector3();
        }
    }

    [Fact]
    public void ScrollingTakesTheGroupOrTheBlockInIt()
    {
        Do("""{"op": "group", "name": "cart", "objects": ["crate", "floor"]}""");
        _map.Session.Selection = LevelSelection.Empty;
        Take("slider");
        _map.Input.MouseLocation = _map.On(Front, new(-2.8f, -0.8f, 0.2f));
        _map.Frame(2);
        Assert.Contains("cart slides on the level", _map.Map.Hint);
        _map.Input.MouseScrollDelta = new Vector2(0, -1);
        _map.Frame();
        _map.Input.MouseScrollDelta = default;
        _map.Frame();
        Assert.Contains("crate slides on floor", _map.Map.Hint);
        _map.Click(Front, new(-2.8f, -0.8f, 0.2f));
        Assert.Equal((JointKind.Slider, "crate", "floor"), Tell(Assert.Single(Joints)));
    }

    [Fact]
    public void SeveralThingsInTheWayAreNoQuestion_TheFirstOneCounts()
    {
        // A glass in front of the wheel does not matter for what the wheel sits on.
        _map.Box("glass", new(-1, 0.6f, 0.4f), new(1, 1, 0.5f));
        _map.Session.Selection = LevelSelection.Empty;
        Take("motor");
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        Assert.Equal((JointKind.Hinge, "wheel", "post"), Tell(Assert.Single(Joints)));
    }

    [Fact]
    public void JTakesTheToolUsedLast()
    {
        _map.Press(Key.J);
        Assert.Equal("motor", _map.Map.State.Tool);
        Take("gears");
        _map.Press(Key.Escape);
        Assert.Equal("select", _map.Map.State.Tool);
        _map.Press(Key.J);
        Assert.Equal("gears", _map.Map.State.Tool);
    }

    private void Press(string text)
    {
        _map.Input.MouseLocation = _map.Map.State.Panes[_map.Of(Front)].Position + Drawn().Words.Single(one => one.Text == text).At + new Vector2(4, 5);
        _map.Frame();
        _map.Input.Press(MouseButton.Left);
        _map.Frame();
        _map.Input.Release(MouseButton.Left);
        _map.Frame();
    }

    [Fact]
    public void TheCardChangesTheSpeedAndTheWay_AndTakesItAway()
    {
        Take("motor");
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        var pane = _map.Map.State.Panes[_map.Of(Front)].Position;
        var texts = Drawn().Words;
        Assert.Contains(texts, one => one.Text == "wheel");
        Assert.Contains(texts, one => one.Text == "on post");
        var steps = Steps;
        var speed = texts.Single(one => one.Text == "30 rpm").At + new Vector2(4, 5);
        _map.Input.MouseLocation = pane + speed;
        _map.Frame();
        for (var i = 0; i < 3; i++)
        {
            _map.Input.MouseScrollDelta = new Vector2(0, 1);
            _map.Frame();
        }

        _map.Input.MouseScrollDelta = default;
        _map.Frame();
        Assert.Equal(45, Speed());
        Assert.Equal(steps + 1, Steps); // All of it is one step.
        Press("Other way");
        Assert.Equal(-45, Speed());

        // What it sits on: a click on the line, then on the other thing. The tool does not hear of that.
        Press("on post");
        Assert.Contains(Drawn().Words, one => one.Text == "Click what it sits on");
        _map.Click(Front, new(3.6f, 0.7f, 0));
        Assert.Equal((JointKind.Hinge, "wheel", "plate"), Tell(Assert.Single(Joints)));
        Press("Remove");
        Assert.Empty(Joints);
        Assert.DoesNotContain(Drawn().Words, one => one.Text == "Remove");

        float Speed()
        {
            return _map.Document.Registry.Get<Motor>(Assert.Single(Joints)).Speed;
        }
    }

    [Fact]
    public void OnTheCardAMotorGoesToAPlaceInstead()
    {
        Take("motor");
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        Assert.Null(Place());
        Press("on and on");
        Assert.Equal(30, Place());
        var line = _map.Map.State.Panes[_map.Of(Front)].Position + Drawn().Words.Single(one => one.Text == "to 30°").At + new Vector2(4, 5);
        _map.Input.MouseLocation = line;
        _map.Frame();
        _map.Input.MouseScrollDelta = new Vector2(0, 1);
        _map.Frame(2);
        _map.Input.MouseScrollDelta = default;
        _map.Frame();
        Assert.Equal(35, Place());
        Press("Other way");
        Assert.Equal(-35, Place());
        Assert.Equal(30, _map.Document.Registry.Get<Motor>(Assert.Single(Joints)).Speed);
        Press("to -35°");
        Assert.Null(Place());

        float? Place()
        {
            return _map.Document.Registry.TryGet<MotorPlace>(Assert.Single(Joints), out var place) ? place.To : null;
        }
    }

    [Fact]
    public void TheCardIsNotInTheWayOfTheNextTool()
    {
        Take("motor");
        _map.Click(Front, new(1.7f, 0.1f, 0.2f));
        Assert.True(HasCard());
        Take("gears");
        Assert.False(HasCard());
        Take("select");
        Assert.True(HasCard());

        // The gears that were just made have their card, until somebody begins with the next ones.
        Take("gears");
        _map.Click(Front, new(1.7f, 0.1f, 0.2f));
        _map.Click(Front, new(2.8f, 0, 0.2f));
        Assert.True(HasCard());
        _map.Click(Front, new(1.7f, 0.1f, 0.2f));
        Assert.False(HasCard());

        bool HasCard()
        {
            return Drawn().Texts.Contains("Remove");
        }
    }

    // What is on the wheel for machines, opened where the mouse is.
    private Dictionary<string, Fluint.Layer.UI.Panels.WheelSlice> Wheel(Vector3? at)
    {
        var packet = _map.Host.Packet;
        IReadOnlyList<IMapSlices> slices = [new EditSlices(), new MachineSlices(packet.GetSingleton<IJointFinder>(), packet.GetSingleton<IMatter>(), packet.GetSingleton<IRoundEdges>())];
        _map.Map.Slices = () => slices;
        _map.Input.MouseLocation = _map.On(Front, at ?? new(-5, 3, 0));
        _map.Frame(2);
        return _map.Map.Wheel().BehindOf("machine").ToDictionary(slice => slice.Id);
    }

    [Fact]
    public void OnTheWheelAMotorNeedsNoClick()
    {
        var steps = Steps;
        var wheel = Wheel(new(0.3f, 0.1f, 0.2f));
        Assert.Equal("A cam, G gears, P spring, H hinge, M motor, S slider, L loose, C cable, F fixed", string.Join(", ", wheel.Values.Select(slice => $"{slice.Letter} {slice.Id}")));
        Assert.Equal("motor", Assert.Single(wheel.Values, slice => slice.IsUsual).Id);
        wheel["motor"].Run!();
        _map.Frame();
        Assert.Equal((JointKind.Hinge, "wheel", "post"), Tell(Assert.Single(Joints)));
        Assert.Equal("select", _map.Map.State.Tool);
        Assert.Contains("30 rpm", Drawn().Texts);
        Assert.NotNull(Wheel(new(0.3f, 0.1f, 0.2f))["slider"].Problem);
        UndoIsOneStep(steps);
        // J goes on with what the wheel was used for.
        Wheel(new(0.3f, 0.1f, 0.2f))["hinge"].Run!();
        _map.Press(Key.J);
        Assert.Equal("hinge", _map.Map.State.Tool);
    }

    private void Type(params Key[] letters)
    {
        var slice = _map.Map.Typed(letters);
        Assert.Null(slice.Problem);
        slice.Run!();
        _map.Frame(2);
    }

    private Motor OnlyMotor => Assert.Single(_map.Document.Registry.View<Motor>().ToArray().Select(_map.Document.Registry.Get<Motor>));

    [Fact]
    public void ASelectedJointHasAWheelOfItsOwn()
    {
        Do("""{"op": "create_joint", "part": "wheel"}""");
        _map.Session.Selection = LevelSelection.Of(_map.Document.IdOf(Assert.Single(_map.Document.Registry.View<Joint>().ToArray())));
        Wheel(null);
        Assert.Equal("Hinge selected", _map.Map.Wheel().Title);
        Assert.Equal(["Motor", "Sits on", "Machine", "Remove"], _map.Map.Wheel().Ring.Select(slice => slice.Title));
        Type(Key.M);
        Assert.Equal(["Speed", "Other way", "Go to a place", "Strength", "Sits on", "Machine", "Remove"], _map.Map.Wheel().Ring.Select(slice => slice.Title));
        Type(Key.E, Key.D6);
        Type(Key.W);
        Type(Key.F, Key.D2);
        Assert.Equal((-60, 100), (OnlyMotor.Speed, OnlyMotor.Strongest));
        Assert.True(_map.Map.Typed(Key.E, Key.D6).IsSet);
        Type(Key.O);
        Assert.Equal("select", _map.Map.State.Tool);
        Type(Key.X);
        Assert.Empty(Joints);
    }

    [Fact]
    public void AJointWithAMotorAndASpringHasRoomForBoth()
    {
        Do("""{"op": "create_joint", "part": "wheel", "speed": 30, "stiffness": 50}""");
        _map.Session.Selection = LevelSelection.Of(_map.Document.IdOf(Assert.Single(_map.Document.Registry.View<Joint>().ToArray())));
        Wheel(null);
        Assert.Equal(8, _map.Map.Wheel().Ring.Count);
        var before = _map.Document.Registry.Get<JointSpring>(_map.Document.Registry.View<JointSpring>().ToArray().Single()).Stiffness;
        Type(Key.T, Key.T);
        Assert.True(_map.Document.Registry.Get<JointSpring>(_map.Document.Registry.View<JointSpring>().ToArray().Single()).Stiffness > before);
    }

    [Fact]
    public void WithAToolForMachinesInTheHand_TheOthersAreStillThere()
    {
        foreach (var tool in _map.Map.Tools.Where(tool => tool.Id != "select").Select(tool => tool.Id).ToList())
        {
            Take(tool);
            Wheel(null);
            Assert.Contains(_map.Map.Wheel().Ring, slice => slice.Title == "Put away");
            Assert.Equal(9, _map.Map.Wheel().BehindOf("machine").Count);
        }
    }

    [Fact]
    public void TheWheelIsForWhatIsSelected_WhenTheMouseIsOnNothing()
    {
        _map.Session.Selection = LevelSelection.Of(Id("crate"));
        Wheel(null)["spring"].Run!();
        Assert.Equal((JointKind.Slider, "crate", "floor"), Tell(Assert.Single(Joints)));
        _map.Session.Selection = LevelSelection.Empty;
        Wheel(null)["loose"].Run!();
        _map.Frame();
        Assert.Equal("loose", _map.Map.State.Tool);
    }

    [Fact]
    public void GearsFromTheWheelBeginWithTheWheelUnderTheMouse()
    {
        Wheel(new(1.7f, 0.1f, 0.2f))["gears"].Run!();
        _map.Frame();
        Assert.Contains("large: now click the other wheel", _map.Map.Hint);
        _map.Click(Front, new(2.8f, 0, 0.2f));
        Assert.Equal(3, Joints.Count);
    }

    [Fact]
    public void WhereItCannotKnow_ItAsksForASecondClick()
    {
        // A rod on two wheels that both turn: on either of them it would move in another way.
        Do("""
           [{"op": "create_cylinder", "name": "left", "min": [-0.3, 2.7, 0], "max": [0.3, 3.3, 0.2], "axis": "z", "sides": 32},
            {"op": "create_cylinder", "name": "right", "min": [1.7, 2.7, 0], "max": [2.3, 3.3, 0.2], "axis": "z", "sides": 32},
            {"op": "create_joint", "kind": "hinge", "part": "left", "at": [0, 3, 0], "axis": [0, 0, 1]}, {"op": "create_joint", "kind": "hinge", "part": "right", "at": [2, 3, 0], "axis": [0, 0, 1]}]
           """);
        _map.Box("rod", new(-0.1f, 2.9f, 0.2f), new(2.1f, 3.1f, 0.3f));
        Take("hinge");
        _map.Click(Front, new(1, 3, 0.3f));
        Assert.Equal(2, Joints.Count);
        Assert.Contains("rod: now click what it sits on", _map.Map.Hint);
        _map.Click(Front, new(2.2f, 3.2f, 0.2f));
        Assert.Equal((JointKind.Hinge, "rod", "right"), Tell(Joints.Single(joint => Tell(joint).Part == "rod")));
    }

    [Fact]
    public void ShiftAndClickSaysWhatItSitsOn()
    {
        _map.Box("beam", new(-1, 1, -0.2f), new(1, 1.2f, 0.2f));
        Take("motor");
        _map.Input.Press(Key.LeftShift);
        _map.Click(Front, new(0.3f, 0.1f, 0.2f));
        _map.Input.Release(Key.LeftShift);
        Assert.Empty(Joints);
        Assert.Contains("wheel: now click what it sits on", _map.Map.Hint);
        _map.Click(Front, new(0.8f, 1.1f, 0.2f));
        Assert.Equal((JointKind.Hinge, "wheel", "beam"), Tell(Assert.Single(Joints)));
    }

    // A round disc that turns about a place beside its middle, and three things over it.
    private void Cam()
    {
        Do("""
           [{"op": "create_box", "name": "back", "min": [-1.5, 0.5, -0.4], "max": [2.5, 5.5, -0.2]},
            {"op": "create_cylinder", "name": "disc", "min": [-0.5, 2, -0.2], "max": [0.5, 3, 0], "axis": "z", "sides": 64},
            {"op": "create_box", "name": "follower", "min": [-0.4, 3, -0.2], "max": [0.4, 3.1, 0]}]
           """);
        _map.Session.Selection = LevelSelection.Empty;
    }

    [Fact]
    public void ACamMakesTheHingeAndTheSliderToo()
    {
        Cam();
        Do("""{"op": "create_joint", "kind": "hinge", "name": "turn", "part": "disc", "on": "back", "at": [-0.2, 2.5, 0], "axis": [0, 0, 1], "speed": 30}""");
        Take("cam");
        var steps = Steps;
        _map.Click(Front, new(-0.1f, 3.05f, 0));
        Assert.Contains("follower: now click what pushes it", _map.Map.Hint);
        _map.Input.MouseLocation = _map.On(Front, new(0.1f, 2.6f, 0));
        _map.Frame(2);
        Assert.Contains("follower rides on disc", _map.Map.Hint);
        _map.Click(Front, new(0.1f, 2.6f, 0));
        Assert.Equal(steps + 1, Steps);
        Assert.Equal([(JointKind.Hinge, "disc", "back"), (JointKind.Slider, "follower", "back"), (JointKind.Cam, "follower", "disc")], Joints.Select(Tell).OrderBy(joint => joint.Item1));
        Assert.Contains("Add a spring", Drawn().Texts);

        // After half a turn the middle of the disc is as far on the other side: the plate has gone nowhere. After a quarter it is lower or higher.
        _map.Host.Packet.GetSingleton<ILevelRunner>().RunTo(_map.Document, 0.5);
        var slide = _map.Document.IdOf(Joints.Single(joint => Tell(joint).Kind == JointKind.Slider));
        Assert.Equal(0.2, Math.Abs(_map.Document.Motion.Joints[slide].Value), 3);
        _map.Host.Packet.GetSingleton<ILevelRunner>().Stop(_map.Document);
    }

    [Fact]
    public void TheCardOfACamAddsASpringThatPressesThePartOn()
    {
        Cam();
        Take("cam");
        _map.Click(Front, new(-0.1f, 3.05f, 0));
        _map.Click(Front, new(0.1f, 2.6f, 0));
        var slide = Joints.Single(joint => Tell(joint).Kind == JointKind.Slider);
        var steps = Steps;
        Press("Add a spring");
        Assert.Equal(steps + 1, Steps);
        var spring = _map.Document.Registry.Get<JointSpring>(slide);
        Assert.True(spring.Stiffness > 0);
        // Down, onto the disc.
        Assert.True(spring.Relaxed * _map.Document.PoseOf(slide).DirectionToWorld(new(0, 1, 0)).Y < 0);
        Assert.Contains("How stiff", Drawn().Texts);
    }

    [Fact]
    public void ABarOverACamRocks()
    {
        Cam();
        Do("""[{"op": "delete", "objects": ["follower"]}, {"op": "create_box", "name": "lever", "min": [-0.1, 3, -0.15], "max": [2.3, 3.1, 0]}, {"op": "create_box", "name": "pivot", "min": [2.1, 2.9, 0], "max": [2.3, 3.2, 0.2]}]""");
        Take("cam");
        _map.Click(Front, new(1.1f, 3.05f, 0));
        _map.Click(Front, new(0.1f, 2.6f, 0));
        Assert.Contains((JointKind.Hinge, "lever", "pivot"), Joints.Select(Tell));
        Assert.Contains((JointKind.Cam, "lever", "disc"), Joints.Select(Tell));
    }
}
