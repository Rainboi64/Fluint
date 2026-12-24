#nullable enable

using System.Numerics;
using Fluint.Layer.Commands;
using Fluint.Layer.UI.Panels;
using Fluint.UI.Base.Panels;
using ImGuiNET;
using Assert = Xunit.Assert;

namespace Fluint.Implementation.Threading.Tests;

[Collection("ImGui")]
public class LayoutTests
{
    private const string List = "lab.list", Details = "lab.details", Top = "lab.top", Solid = "lab.3d", Extra = "lab.extra";

    [Fact]
    public void TheCrossOnATabClosesThePanel()
    {
        using var lab = new DockLab();
        lab.Layout.Switch("looking", "You");
        lab.Frames(6);
        var (min, size) = lab.Places[Details];
        var at = new Vector2(min.X + size.X - 24, min.Y - 18);
        for (var x = 0; x < 20 && lab.Layout.IsOpen(Details); x += 4)
        {
            lab.Drag(at + new Vector2(x, 0), at + new Vector2(x, 0)); // How wide the border is does not matter here.
            lab.Frames(6);
        }

        Assert.False(lab.Layout.IsOpen(Details));
        Assert.True(lab.Layout.IsOpen(List));
    }

    [Fact]
    public void TheFirstWorkspaceIsShownAsItWasWritten()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        Assert.Equal("drawing", lab.Layout.Workspace.Id);
        Assert.Equal([List, Top, Solid, Details], [.. lab.Places.Keys]);
        Assert.InRange(lab.Places[List].Size.X, 236, 242);
        Assert.InRange(lab.Places[Top].Size.X, 715, 722);
        Assert.True(lab.Places[Top].Min.Y < lab.Places[Solid].Min.Y);
        Assert.Equal(lab.Places[Top].Min.X, lab.Places[Solid].Min.X);
    }

    [Fact]
    public void AnUnchangedLayoutIsNotAppliedAgain()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        var before = lab.Layout.Arrangement;
        lab.Frames(5);
        Assert.Same(before, lab.Layout.Arrangement);
        Assert.Equal(0, lab.Layout.Version);
        Assert.Empty(lab.States.All); // Nothing was changed, so nothing is stored.
    }

    [Fact]
    public void APersonDragsATabIntoAnotherPart()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        // Onto the middle of the list, where ImGui offers to make it one of its tabs.
        lab.Drag(lab.TabOf(Details), DockLab.Corner + new Vector2(120, 350));
        Assert.Equal([List, Details], PanelTree.TabsOf(lab.Layout.Arrangement, List)!.Panels);
        Assert.Equal("You moved Details.", lab.Layout.LastChange!.Text);
        // The views have the space now.
        Assert.InRange(lab.Places[Top].Size.X, 945, 965);

        lab.Layout.Undo("You");
        lab.Frames(4);
        Assert.InRange(lab.Places[Top].Size.X, 715, 722);
        Assert.Equal([Details], PanelTree.TabsOf(lab.Layout.Arrangement, Details)!.Panels);
    }

    [Fact]
    public void OnlyPanelsThatShareAPlaceHaveTabs()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        Assert.All([List, Top, Details], panel => Assert.InRange(lab.Places[panel].Min.Y, DockLab.Corner.Y, DockLab.Corner.Y + 8));

        lab.Drag(lab.TabOf(Details), DockLab.Corner + new Vector2(120, 350));
        Assert.True(lab.Places[Details].Min.Y > DockLab.Corner.Y + 16);
        lab.Layout.Close(Details, "You");
        lab.Frames(4);
        Assert.InRange(lab.Places[List].Min.Y, DockLab.Corner.Y, DockLab.Corner.Y + 8);
    }

    [Fact]
    public void TheHandleOfAPanelIsNotThePanelBelowIt()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        var handle = lab.TabOf(Top);
        ImGui.GetIO().AddMousePosEvent(handle.X, handle.Y);
        lab.Frames(4);
        Assert.Null(lab.Pointed);
        ImGui.GetIO().AddMousePosEvent(handle.X, handle.Y + 30);
        lab.Frames(4);
        Assert.Equal(Top, lab.Pointed);
    }

    [Fact]
    public void DraggedOutOfTheMiddleNothingEmptyIsLeft()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        lab.Layout.Close(Solid, "You");
        lab.Frames(4);
        lab.Drag(lab.TabOf(Top), DockLab.Corner + new Vector2(120, 350));
        Assert.Equal([List, Top], PanelTree.TabsOf(lab.Layout.Arrangement, Top)!.Panels);
        // Two parts, and together they fill everything.
        Assert.Equal(DockLab.Space.X, lab.Places[Top].Size.X + lab.Places[Details].Size.X, 4f);
    }

    [Fact]
    public void ADraggedBorderIsKeptAndIsOneStepBack()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        lab.Drag(DockLab.Corner + new Vector2(240, 300), DockLab.Corner + new Vector2(400, 300));
        Assert.InRange(lab.Places[List].Size.X, 390, 410);
        Assert.InRange(((PanelSplit)lab.Layout.Arrangement.Main!).Share, 0.32f, 0.35f);
        Assert.Null(lab.Layout.LastChange); // The person has seen it. There is nothing to tell.

        lab.Restart();
        Assert.InRange(lab.Places[List].Size.X, 390, 410);
        Assert.False(lab.Layout.CanUndo);
        lab.Drag(DockLab.Corner + new Vector2(400, 300), DockLab.Corner + new Vector2(300, 300));
        lab.Layout.Undo("You");
        lab.Frames(4);
        Assert.InRange(lab.Places[List].Size.X, 390, 410);
        Assert.False(lab.Layout.CanUndo);
    }

    [Fact]
    public void AWindowOfItsOwnStaysInsideAndIsKept()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        lab.Layout.Move(Details, PanelSide.Float, null, "You");
        lab.Frames(5);
        var tab = lab.Places[Details].Min + new Vector2(60, -14);
        // Over the menu, where the question of an agent is.
        lab.Drag(tab, new Vector2(500, 10));
        var window = Assert.Single(lab.Layout.Arrangement.Floating);
        Assert.Equal(0, window.Y);
        Assert.True(lab.Places[Details].Min.Y > DockLab.Corner.Y);

        lab.Restart();
        Assert.Equal(window with { Area = null! }, Assert.Single(lab.Layout.Arrangement.Floating) with { Area = null! });
    }

    [Fact]
    public void APanelThatOpensAsATabIsInFront()
    {
        using var lab = new DockLab();
        lab.Layout.Switch("looking", "You");
        lab.Layout.Close(Details, "You");
        lab.Frames(6);
        Assert.True(lab.Places.ContainsKey(List));
        lab.Layout.Open(Details, "You");
        lab.Frames(6);
        Assert.Equal([Solid, Details], [.. lab.Places.Keys]);
    }

    [Fact]
    public void ATabInFrontIsKeptWithoutBeingAStep()
    {
        using var lab = new DockLab();
        lab.Layout.Switch("looking", "You");
        lab.Frames(6);
        Assert.False(lab.Places.ContainsKey(List));
        lab.Drag(lab.TabOf(Details), lab.TabOf(Details)); // A click on the first tab, which is the list.
        Assert.True(lab.Places.ContainsKey(List));
        lab.Restart();
        Assert.True(lab.Places.ContainsKey(List));
        Assert.Equal("looking", lab.Layout.Workspace.Id);
    }

    [Fact]
    public void AClosedPanelOpensWhereItWas()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        var before = lab.Layout.Arrangement;
        foreach (var panel in new[] { List, Top, Solid, Details })
        {
            lab.Layout.Close(panel, "You");
            Assert.False(lab.Layout.IsOpen(panel));
            lab.Frames(4);
            Assert.False(lab.Places.ContainsKey(panel));
            lab.Layout.Open(panel, "You");
            Assert.True(PanelTree.IsAlike(before, lab.Layout.Arrangement, true), panel);
        }

        lab.Frames(4);
        Assert.InRange(lab.Places[List].Size.X, 236, 242);
    }

    [Fact]
    public void AllPanelsButTheLastCanBeClosedAndComeBack()
    {
        using var lab = new DockLab();
        foreach (var panel in new[] { List, Top, Solid })
        {
            lab.Layout.Close(panel, "You");
        }

        lab.Frames(6);
        Assert.Equal(DockLab.Space.X, lab.Places[Details].Size.X);
        Assert.Contains("At least one", Assert.Throws<PanelException>(() => lab.Layout.Close(Details, "You")).Message);
        Assert.Contains("At least one", Assert.Throws<PanelException>(() => lab.Layout.Move(Details, PanelSide.Float, null, "You")).Message);
        // Not with the mouse either.
        lab.Drag(lab.TabOf(Details), new Vector2(700, 500));
        Assert.Empty(lab.Layout.Arrangement.Floating);
        lab.Layout.Open(Top, "You");
        lab.Frames(6);
        Assert.Equal(2, lab.Places.Count);
        lab.Layout.Reset("You");
        lab.Frames(6);
        Assert.Equal(4, lab.Places.Count);
    }

    [Fact]
    public void OneViewAloneTakesThePlaceOfTheOthersAndLeavesTheLayout()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        var before = lab.Layout.Arrangement;
        lab.Layout.ShowAlone(Top);
        lab.Frames(4);
        Assert.Equal([List, Top, Details], [.. lab.Places.Keys]);
        Assert.InRange(lab.Places[Top].Size.X, 715, 722);
        Assert.InRange(lab.Places[Top].Size.Y, 660, 700);

        // It cannot be moved now, and comes back to its place.
        lab.Drag(lab.TabOf(Top), DockLab.Corner + new Vector2(120, 350));
        Assert.Same(before, lab.Layout.Arrangement);
        lab.Frames(4);
        Assert.Equal(3, lab.Places.Count);

        lab.Layout.ShowAlone(null);
        lab.Frames(4);
        Assert.Equal(4, lab.Places.Count);
    }

    [Fact]
    public void WhileAQuestionIsOpenNothingMoves()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        lab.Next = lab.Next with { IsHeld = true };
        Assert.True(lab.Ask("panel-move", new { panel = "details", side = "float" }).Status == CommandStatus.Success);
        lab.Frames(10);
        Assert.InRange(lab.Places[Details].Min.X, 960, 980);
        lab.Next = lab.Next with { IsHeld = false };
        lab.Frames(4);
        Assert.InRange(lab.Places[Details].Min.X, 40, 60);
    }

    [Fact]
    public void ThePanelUnderTheMouseIsKnownBeforeAnyIsDrawn()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        ImGui.GetIO().AddMousePosEvent(600, 200);
        lab.Frames(2);
        Assert.Equal(Top, lab.Pointed);
        ImGui.GetIO().AddMousePosEvent(600, 600);
        lab.Frames(2);
        Assert.Equal(Solid, lab.Pointed);
        ImGui.GetIO().AddMousePosEvent(600, 20);
        lab.Frames(2);
        Assert.Null(lab.Pointed);
    }

    [Fact]
    public void APanelWhoseModuleIsGoneKeepsItsPlace()
    {
        using var lab = new DockLab();
        lab.Layout.Move(Extra, PanelSide.Tab, List, "You");
        lab.Frames(6);
        lab.Restart(typeof(ExtraPanel));
        Assert.Equal([List, Extra], PanelTree.TabsOf(lab.Layout.Arrangement, Extra)!.Panels);
        // Another change does not lose it.
        lab.Layout.Close(Details, "You");
        lab.Restart();
        Assert.True(lab.Places.ContainsKey(Extra));
        lab.Restart(typeof(ExtraPanel));
        lab.Layout.Close(Extra, "You");
        Assert.False(lab.Layout.IsOpen(Extra));
    }

    [Fact]
    public void ASavedWorkspaceHasItsOwnReset()
    {
        using var lab = new DockLab();
        lab.Layout.Close(Details, "You");
        lab.Layout.Save(" Two views ", "You");
        Assert.Equal(new PanelWorkspace("Two views", "Two views", false), lab.Layout.Workspace);
        lab.Layout.Close(List, "You");
        lab.Layout.Reset("You");
        Assert.True(lab.Layout.IsOpen(List));
        Assert.False(lab.Layout.IsOpen(Details));

        lab.Restart();
        Assert.Equal("Two views", lab.Layout.Workspace.Id);
        lab.Layout.Save("two VIEWS", "You");
        Assert.Equal(["drawing", "looking", "two VIEWS"], lab.Layout.Workspaces.Select(workspace => workspace.Id));
        Assert.Contains("comes with Fluint", Assert.Throws<PanelException>(() => lab.Layout.Save("Drawing", "You")).Message);
        Assert.Throws<PanelException>(() => lab.Layout.Save(" ", "You"));
        Assert.Throws<PanelException>(() => lab.Layout.Delete("drawing", "You"));

        lab.Layout.Delete("Two views", "You");
        Assert.Equal("drawing", lab.Layout.Workspace.Id);
        lab.Layout.Undo("You");
        Assert.Equal("two VIEWS", lab.Layout.Workspace.Id);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"hello\"")]
    [InlineData("""{"format":99,"current":"looking"}""")]
    [InlineData("""{"format":"one"}""")]
    [InlineData("""{"format":1,"working":{"drawing":{"main":{"kind":"wall"}}}}""")]
    [InlineData("""{"format":1,"working":{"drawing":{"main":{"kind":"split","share":0.5,"direction":"Across"}},"looking":7},"saved":[]}""")]
    [InlineData("""{"format":1,"working":{"drawing":null}}""")]
    public void AStoredLayoutThatMakesNoSenseIsLeftOut(string stored)
    {
        var states = new FakeStates { All = { [(PanelLayoutStore.Scope, PanelLayoutStore.Key)] = stored } };
        using var lab = new DockLab(states);
        lab.Frames(6);
        Assert.Equal("drawing", lab.Layout.Workspace.Id);
        lab.Layout.Reset("You");
        lab.Frames(4);
        Assert.Equal(4, lab.Places.Count);
    }

    [Fact]
    public void OneBrokenLayoutDoesNotTakeTheOthersWithIt()
    {
        var states = new FakeStates();
        states.All[(PanelLayoutStore.Scope, PanelLayoutStore.Key)] =
            """{"format":1,"current":"mine","working":{"drawing":5},"saved":{"mine":{"main":{"kind":"tabs","panels":["lab.top","lab.top",""],"front":"gone"}}}}""";
        using var lab = new DockLab(states);
        lab.Frames(6);
        Assert.Equal("mine", lab.Layout.Workspace.Id);
        Assert.Equal([Top], PanelTree.PanelsOf(lab.Layout.Arrangement));
        Assert.True(lab.Places.ContainsKey(Top));
    }

    [Fact]
    public void WithoutADiskTheLayoutStillWorks()
    {
        using var lab = new DockLab(new FakeStates { IsBroken = true });
        lab.Frames(6);
        lab.Layout.Close(Details, "You");
        lab.Frames(4);
        Assert.Equal(3, lab.Places.Count);
    }

    [Fact]
    public void AnAgentReadsMovesAndTakesBack()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        Assert.Contains("\"current\":\"drawing\"", PanelLab.Json(lab.Ask("workspaces")));
        Assert.Equal(
            """
            {"workspace":"drawing","main":{"left":"lab.list","right":{"left":{"above":"lab.top","below":"lab.3d","above_share":0.5},
            "right":"lab.details","left_share":0.75},"left_share":0.2},"closed":["lab.extra"]}
            """.ReplaceLineEndings(""), PanelLab.Json(lab.Ask("layout")));

        var moved = lab.Ask("panel-move", new { panel = "details", side = "tab", beside = "list" });
        Assert.Equal("test-agent moved Details to the tabs of List.", moved.Message);
        Assert.Contains("""{"tabs":["lab.list","lab.details"],"front":"lab.details"}""", PanelLab.Json(moved));
        lab.Frames(4);
        Assert.True(lab.Places.ContainsKey(Details));
        Assert.False(lab.Places.ContainsKey(List));

        Assert.Contains("Nothing changed", lab.Ask("panel-move", new { panel = "details", side = "tab", beside = "list" }).Message);
        Assert.True(lab.Ask("panel-open", new { panel = "Extra" }).Status == CommandStatus.Success);
        Assert.True(lab.Ask("panel-close", new { panel = "lab.list" }).Status == CommandStatus.Success);
        Assert.True(lab.Ask("workspace-switch", new { workspace = "looking" }).Status == CommandStatus.Success);
        for (var i = 0; i < 4; i++)
        {
            Assert.True(lab.Ask("layout-undo").Status == CommandStatus.Success);
        }

        Assert.True(PanelTree.IsAlike(new DrawingWorkspace().Arrangement, lab.Layout.Arrangement, true));
        Assert.Contains("no change of the layout", lab.Ask("layout-undo").Message);
    }

    [Theory]
    [InlineData("panel-open", "nothing", null, null, "There is no panel \"nothing\"")]
    [InlineData("panel-move", "details", "right", "details", "beside itself")]
    [InlineData("panel-move", "details", "right", "extra", "not open")]
    [InlineData("panel-move", "details", "tab", null, "Say of which panel")]
    public void WhatCannotBeDoneIsSaid(string command, string panel, string? side, string? beside, string expected)
    {
        using var lab = new DockLab();
        var before = lab.Layout.Arrangement;
        var arguments = new Dictionary<string, string?> { ["panel"] = panel, ["side"] = side, ["beside"] = beside }.Where(entry => entry.Value != null)
            .ToDictionary();
        var answer = lab.Ask(command, arguments);
        Assert.False(answer.Status == CommandStatus.Success);
        Assert.Contains(expected, answer.Message);
        Assert.Same(before, lab.Layout.Arrangement);
    }

    [Theory]
    [InlineData(PanelSide.Left)]
    [InlineData(PanelSide.Right)]
    [InlineData(PanelSide.Above)]
    [InlineData(PanelSide.Below)]
    public void AnyArrangementSurvivesImGuiAndBack(PanelSide side)
    {
        using var lab = new DockLab();
        lab.Layout.Move(List, side, Solid, "You");
        lab.Layout.Move(Extra, side, null, "You");
        lab.Layout.Move(Top, PanelSide.Tab, Details, "You");
        lab.Layout.Move(Solid, PanelSide.Float, null, "You");
        lab.Layout.Move(List, PanelSide.Tab, Solid, "You");
        var expected = lab.Layout.Arrangement;
        lab.Frames(6);
        var text = new DockText().Read(ImGui.SaveIniSettingsToMemory(), [.. PanelTree.PanelsOf(expected)], DockLab.Corner);
        Assert.True(PanelTree.IsAlike(expected, text, true));
        Assert.Equal(expected.Floating[0] with { Area = null! }, text.Floating[0] with { Area = null! });
    }

    [Fact]
    public void APanelTakesThePlaceOfTheOtherViewsAndGivesItBack()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        lab.Drag(DockLab.Corner + new Vector2(240, 300), DockLab.Corner + new Vector2(400, 300)); // The person has sizes of their own.
        var before = lab.Layout.Arrangement;
        Assert.Equal("You opened Extra.", lab.Layout.OpenBeside(Extra, Solid, "You")!.Text);
        lab.Frames(6);
        Assert.Equal([List, Extra, Solid, Details], [.. lab.Places.Keys]);
        Assert.InRange(lab.Places[Extra].Size.Y, 660, 700);

        // It is kept, also over a restart and a change of the sizes in between.
        lab.Restart();
        lab.Drag(new Vector2(lab.Places[Solid].Min.X - 1, 400), new Vector2(lab.Places[Solid].Min.X + 60, 400));
        lab.Layout.Close(Extra, "You");
        lab.Frames(6);
        Assert.Equal(before.Main, lab.Layout.Arrangement.Main, AreSame);
        Assert.Empty(lab.Layout.Arrangement.Instead);

        // And again, as often as one wants. One step back brings the panel back too.
        lab.Layout.OpenBeside(Extra, Solid, "You");
        Assert.False(lab.Layout.IsOpen(Top));
        lab.Layout.Close(Extra, "You");
        Assert.True(lab.Layout.IsOpen(Top));
        lab.Layout.Undo("You");
        Assert.True(lab.Layout.IsOpen(Extra));
        lab.Layout.Close(Extra, "You");
        Assert.Equal(before.Main, lab.Layout.Arrangement.Main, AreSame);
    }

    [Fact]
    public void WhatWasMovedMeanwhileStaysThereWhenTheViewsComeBack()
    {
        using var lab = new DockLab();
        lab.Layout.OpenBeside(Extra, Solid, "You");
        lab.Layout.Move(Solid, PanelSide.Tab, Details, "You");
        lab.Layout.Close(Extra, "You");
        Assert.Equal([List, Top, Details, Solid], PanelTree.PanelsOf(lab.Layout.Arrangement).ToArray());
        lab.Frames(6);
        Assert.Equal(3, lab.Places.Count);
        lab.Layout.Reset("You");

        // The person closed the view that had stayed. The others still come back.
        lab.Layout.OpenBeside(Extra, Solid, "You");
        lab.Layout.Close(Solid, "You");
        lab.Layout.Close(Extra, "You");
        Assert.Equal([List, Top, Details], PanelTree.PanelsOf(lab.Layout.Arrangement).ToArray());
        lab.Layout.Reset("You");

        // Somewhere else is where the person wants it from then on.
        lab.Layout.OpenBeside(Extra, Solid, "You");
        lab.Layout.Move(Extra, PanelSide.Tab, List, "You");
        lab.Layout.Close(Extra, "You");
        Assert.True(PanelTree.IsAlike(new DrawingWorkspace().Arrangement, lab.Layout.Arrangement, true));
        lab.Layout.OpenBeside(Extra, Solid, "You");
        Assert.Equal([List, Extra], PanelTree.TabsOf(lab.Layout.Arrangement, Extra)!.Panels);
        Assert.True(lab.Layout.IsOpen(Top));
    }

    [Fact]
    public void AViewThatWasClosedIsOpenedForThePanelAndClosedWithIt()
    {
        using var lab = new DockLab();
        lab.Layout.Close(Solid, "You");
        var before = lab.Layout.Arrangement;
        lab.Layout.OpenBeside(Extra, Solid, "You");
        Assert.Equal([List, Extra, Solid, Details], PanelTree.PanelsOf(lab.Layout.Arrangement).ToArray());
        lab.Layout.Close(Extra, "You");
        Assert.True(PanelTree.IsAlike(before, lab.Layout.Arrangement, true));

        // Without any other view it simply goes beside.
        lab.Layout.Close(Top, "You");
        lab.Layout.Open(Solid, "You");
        lab.Layout.OpenBeside(Extra, Solid, "You");
        Assert.Empty(lab.Layout.Arrangement.Instead);
        lab.Layout.Close(Extra, "You");
        Assert.True(lab.Layout.IsOpen(Solid));
        Assert.Contains("no panel", Assert.Throws<PanelException>(() => lab.Layout.OpenBeside("gone", Solid, "You")).Message);
    }

    // With the sizes. Lists of panels are not equal by themselves.
    private static bool AreSame(PanelArea? one, PanelArea? other)
    {
        return (one, other) switch
        {
            (PanelTabs a, PanelTabs b) => a.Panels.SequenceEqual(b.Panels),
            (PanelSplit a, PanelSplit b) => a.Direction == b.Direction && MathF.Abs(a.Share - b.Share) < 0.002f && AreSame(a.First, b.First) && AreSame(a.Second, b.Second),
            _ => one == null && other == null
        };
    }
}
