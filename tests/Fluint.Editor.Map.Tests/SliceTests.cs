//
// SliceTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>What the editor has on the wheel for what is selected, and that a slice does the same as the key.</summary>
public class SliceTests
{
    private static MapDriver Open(params IMapSlices[] more)
    {
        var map = new MapDriver(tools: [new SelectTool(), new BlockTool(), new ElementTool(), new BrushTool()]);
        map.Map.Slices = () => [.. more, new EditSlices()];
        var forms = map.Host.Packet.GetInstances().OfType<IEntityCatalog>().SelectMany(catalog => catalog.Forms).ToList();
        map.Map.FormOf = name => forms.Find(form => form.ClassName == name);
        return map;
    }

    /// <summary>A box "a" from (0, 0, 0) to (2, 2, 2), selected, and the mouse on it from above.</summary>
    private static MapDriver Block(params IMapSlices[] more)
    {
        var map = Open(more);
        map.Box("a", new Vector3(0, 0, 0), new Vector3(2, 2, 2));
        map.Click(LevelView.Top, new Vector3(1, 2, 1));
        Assert.Equal(["a"], map.Selected());
        return map;
    }

    private static MapDriver Editing(ElementKind kind, bool isPicked = true)
    {
        var map = Block();
        map.Press(Key.Tab);
        map.Press(Key.D1 + (int)kind);
        if (isPicked)
        {
            map.Press(Key.LeftSuper, Key.A);
            Assert.NotEmpty(map.Session.Selection.Picked);
        }

        return map;
    }

    private static string[] Offered(MapDriver map)
    {
        return [.. map.Map.Wheel().Ring.Select(slice => $"{slice.Place} {slice.Title}")];
    }

    private static WheelSlice Slice(MapDriver map, string title)
    {
        return map.Map.WheelOf(map.Map.State.ActiveView)!.Slices.Single(slice => slice.Title == title);
    }

    private static void Run(MapDriver map, string title)
    {
        var slice = Slice(map, title);
        Assert.Null(slice.Problem);
        slice.Run!();
        map.Frame();
    }

    [Fact]
    public void WithNothingSelected_ItMakesSomethingNew()
    {
        using var map = Open();
        Assert.Equal(["Up Block", "UpRight Room", "Right Cylinder", "Down Brush", "DownLeft Light", "UpLeft Walk"], Offered(map));

        foreach (var (title, shape) in ((string, string)[])[("Room", "create_room"), ("Cylinder", "create_cylinder"), ("Stairs", "create_stairs"), ("Arch", "create_arch"), ("Block", "create_box")])
        {
            Run(map, title);
            Assert.Equal((BlockTool.ToolId, shape), (map.Map.State.Tool, map.Map.State.Shape));
            map.Map.State.Tool = "select";
            map.Frame();
        }

        Run(map, "Brush");
        Assert.Equal(BrushTool.ToolId, map.Map.State.Tool);
        map.Map.State.Tool = "select";
        map.Frame();
        Run(map, "Light");
        Assert.Equal("light", Assert.Single(map.Map.Scene.Objects).Class);
    }

    [Fact]
    public void AnObjectHasTheEditsForWholeObjects()
    {
        using var map = Block();
        Assert.Equal(["Up Move", "UpRight Turn", "Right Resize", "DownRight Duplicate", "Down Material", "DownLeft Cut", "Left Round edges", "UpLeft Edit"], Offered(map));
        Assert.Equal("Block selected", map.Map.Wheel().Title);
        Assert.All(map.Map.Wheel().Ring, slice => Assert.Null(slice.Problem));
        Assert.Contains("alone", Slice(map, "Group").Problem);

        Run(map, "Duplicate");
        Assert.Equal(2, map.Document.Objects().Count());
        map.Session.Selection = LevelSelection.Of(map.Document.Objects().Select(map.Document.IdOf));
        Assert.Equal("cut", Slice(map, "Round edges").Behind); // The place on the left is for one block.
        Run(map, "Group");
        Assert.Single(map.Session.Selection.Objects);
        Assert.DoesNotContain("Left Round edges", Offered(map));
        Assert.Contains("group", Slice(map, "Edit").Problem);
        Assert.Null(Slice(map, "Material").Problem); // There is a block in it.
    }

    [Fact]
    public void MoveFollowsTheMouseLikeTheKey()
    {
        using var map = Block();
        Run(map, "Move");
        Assert.True(map.Map.Transform.IsRunning);
        Assert.Equal(["Down Direction", "Left Done", "UpLeft Put back"], Offered(map)); // First this has to end.
        map.MoveTo(LevelView.Top, new Vector3(4, 2, 1));
        map.Click(LevelView.Top, new Vector3(4, 2, 1));
        MapDriver.Near(new Vector3(3, 0, 0), map.Bounds("a").Min);
    }

    [Fact]
    public void EditOpensTheBlock_AndCutTakesTheToolThatCuts()
    {
        using var map = Block();
        Run(map, "Cut");
        Assert.Equal((BlockTool.ToolId, "create_box"), (map.Map.State.Tool, map.Map.State.Shape));
        Assert.Contains("cuts", map.Map.Message.Text);
        map.Map.State.Tool = "select";
        map.Frame();
        Run(map, "Edit");
        Assert.True(map.Map.Edit.IsOn);
    }

    [Fact]
    public void ALightCannotBeCut()
    {
        using var map = Open();
        Run(map, "Light");
        Assert.NotEmpty(map.Session.Selection.Objects);
        Assert.Contains("Only blocks", Slice(map, "Cut").Problem);
        Assert.Contains("Only blocks", Slice(map, "Material").Problem);
        Assert.Contains("only a point", Slice(map, "Resize").Problem);
        Assert.Null(Slice(map, "Move").Problem);
    }

    [Theory]
    [InlineData(ElementKind.Corners)]
    [InlineData(ElementKind.Edges)]
    public void CornersAndEdgesHaveWhatThereIsForThem_WhereItAlwaysIs(ElementKind kind)
    {
        using var map = Editing(kind);
        string[] all = ["Up Move", "UpRight Turn", "Right Resize"];
        Assert.Equal(kind == ElementKind.Edges ? [.. all, "DownLeft Round edges"] : all, Offered(map));
        Assert.All(map.Map.Wheel().Ring, slice => Assert.Null(slice.Problem));
    }

    [Fact]
    public void OneCornerCannotBeTurned()
    {
        using var map = Editing(ElementKind.Corners, false);
        Assert.Contains("Nothing is picked", Slice(map, "Move").Problem);
        map.Click(LevelView.Perspective, new Vector3(2, 2, 2));
        Assert.Single(map.Session.Selection.Picked);
        Assert.Null(Slice(map, "Move").Problem);
        Assert.Contains("only a point", Slice(map, "Turn").Problem);
        Assert.Contains("only a point", Slice(map, "Resize").Problem);
    }

    [Fact]
    public void FacesHaveEightEdits()
    {
        using var map = Editing(ElementKind.Faces, false);
        string[] all = ["Up Move", "UpRight Turn", "Right Resize", "DownRight Pull out", "Down Material", "DownLeft Fit image", "Left Inset", "UpLeft Delete"];
        Assert.Equal(all, Offered(map));
        Assert.All(map.Map.Wheel().Ring, slice => Assert.Contains("Nothing is picked", slice.Problem));

        map.Click(LevelView.Perspective, new Vector3(1, 2, 1));
        Assert.Single(map.Session.Selection.Faces);
        Assert.Equal(all, Offered(map));
        Run(map, "Pull out");
        Assert.True(map.Map.Transform.IsRunning);
        map.Press(Key.Escape);
        Run(map, "Fit image");
        Assert.Equal("fit_image", map.Session.History.Undo[^1].Label);
        Assert.True(map.Map.Edit.IsOn);
    }

    [Fact]
    public void TheMaterialGoesOnThePickedFaceOnly()
    {
        using var map = Editing(ElementKind.Faces, false);
        map.Click(LevelView.Perspective, new Vector3(1, 2, 1));
        map.Map.Actions.SetMaterial("brick");
        Assert.True(map.Document.TryGetSolid(map.Document.FindByName("a").Single(), out var solid));
        Assert.Single(solid.Faces, face => face.Material == "brick");
    }

    [Fact]
    public void DeleteRemovesThePickedFaces_AlsoWithTheKey_AndItCanBeTakenBack()
    {
        using var map = Editing(ElementKind.Faces, false);
        map.Click(LevelView.Perspective, new Vector3(1, 2, 1));
        Run(map, "Delete");
        Assert.Equal(5, Faces());
        Assert.True(map.Map.Edit.IsOn);
        Assert.Contains("open there", map.Map.Message.Text);
        map.Map.Actions.Undo();
        Assert.Equal(6, Faces());

        map.Frame();
        map.Click(LevelView.Perspective, new Vector3(1, 2, 1));
        map.Press(Key.Delete);
        Assert.Equal(5, Faces());

        int Faces()
        {
            Assert.True(map.Document.TryGetSolid(map.Document.FindByName("a").Single(), out var solid));
            return solid.Faces.Count();
        }
    }

    [Fact]
    public void AModuleFillsAFreePlace_AndCannotTakeOne()
    {
        using var map = Editing(ElementKind.Edges);
        map.Map.Slices = () => [new Bevel(), new Broken(), new EditSlices()];
        // The editor comes first, whatever the order of the modules is. The second one in a place is left out.
        var slices = map.Map.Wheel().Ring;
        Assert.Equal("Move", slices.First(slice => slice.Place == WheelPlace.Up).Title);
        Assert.Equal("Bevel", slices.Single(slice => slice.Place == WheelPlace.DownRight).Title);
        Assert.Contains("Broken failed: no", map.Map.Message.Text);
    }

    [Fact]
    public void OnlyTheViewWithTheMouseHasIt()
    {
        using var map = Block();
        Assert.Null(map.Map.WheelOf(LevelView.Front.Id()));
    }

    private sealed class Bevel : IMapSlices
    {
        public IReadOnlyList<WheelSlice> Of(IMapContext context, MapWheelKind kind)
        {
            return [new WheelSlice("bevel", "Bevel", Key.B, () => { }) { Place = WheelPlace.DownRight }, new WheelSlice("mine", "Mine", Key.M, () => { }) { Place = WheelPlace.Up }];
        }
    }

    private sealed class Broken : IMapSlices
    {
        public IReadOnlyList<WheelSlice> Of(IMapContext context, MapWheelKind kind)
        {
            throw new InvalidOperationException("no");
        }
    }
}
