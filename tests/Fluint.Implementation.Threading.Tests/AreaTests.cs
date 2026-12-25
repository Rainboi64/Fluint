#nullable enable

using System.Numerics;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.UI.Panels;
using Fluint.UI.Base.Panels;
using ImGuiNET;
using Assert = Xunit.Assert;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>Panels that are open more than once, and the menu in the corner of every place.</summary>
[Collection("ImGui")]
public class AreaTests
{
    private const string One = "lab.picture", Two = "lab.picture#2", Three = "lab.picture#3", List = "lab.list", Details = "lab.details", Extra = "lab.extra";

    private static DockLab Lab(FakeStates? states = null)
    {
        var lab = new DockLab(states, typeof(PicturePanel), typeof(PicturesWorkspace));
        lab.Frames(6);
        return lab;
    }

    [Theory]
    [InlineData("lab.picture", "lab.picture", 1, null)]
    [InlineData("lab.picture#12", "lab.picture", 12, null)]
    [InlineData("lab.picture#2:front", "lab.picture", 2, "front")]
    [InlineData("lab.picture:front", "lab.picture", 0, "front")]
    [InlineData("odd#name", "odd#name", 1, null)]
    public void AnIdSaysWhichCopy(string id, string panel, int number, string? variant)
    {
        Assert.Equal(new PanelId(panel, number, variant), PanelId.Parse(id));
        Assert.Equal(id, PanelId.Parse(id).ToString());
    }

    [Fact]
    public void TwoCopiesHaveStatesNotesAndTitlesOfTheirOwn()
    {
        using var lab = Lab();
        Assert.Equal([List, One, Two, Details], [.. lab.Places.Keys]);
        Assert.Equal(["Top", "3D"], new[] { One, Two }.Select(Title));

        Assert.Equal("You put Top to the right of Top.", lab.Layout.Split(One, PanelSide.Right, null, "You")!.Text);
        lab.Frames(6);
        Assert.InRange(lab.Places[Three].Size.X, 355, 362);
        lab.Layout.Note(Three, JsonSerializer.SerializeToElement(new { at = 7 }));
        Assert.Null(lab.Layout.NoteOf(One));
        Assert.Equal("You changed Top to 3D.", lab.Layout.Show(Three, "lab.picture:3d", "You")!.Text);
        Assert.Equal(["Top", "3D", "3D"], new[] { One, Two, Three }.Select(Title));

        // Both are there again after a restart, and the note was no step of the undo.
        lab.Restart();
        Assert.Equal("3D", Title(Three));
        Assert.Equal(7, lab.Layout.NoteOf(Three)!.Value.GetProperty("at").GetInt32());

        string Title(string id)
        {
            return lab.Host.Find(id)!.Title;
        }
    }

    [Fact]
    public void AVariantMeansTheCopyThatWasUsedLast()
    {
        using var lab = Lab();
        lab.Layout.Split(Two, PanelSide.Right, null, "You");
        lab.Frames(6);
        Point(Three);
        Assert.Equal(Three, lab.Layout.Find("lab.picture:3d"));
        Point(Two);
        Assert.Equal(Two, lab.Layout.Find("lab.picture:3d"));
        Assert.Equal(One, lab.Layout.Find("old.top"));
        Assert.Null(lab.Layout.Find("lab.picture:front"));

        // A new one goes beside the last view, and is a copy of its own.
        Assert.Equal("You opened Front.", lab.Layout.Open("lab.picture:front", "You")!.Text);
        Assert.Equal("lab.picture#4", lab.Layout.Find("lab.picture:front"));

        void Point(string panel)
        {
            var at = lab.Places[panel].Min + new Vector2(50, 50);
            ImGui.GetIO().AddMousePosEvent(at.X, at.Y);
            lab.Frames(2);
        }
    }

    [Fact]
    public void APanelComesWhereAViewWasAndTheViewsComeBack()
    {
        using var lab = Lab();
        var before = lab.Layout.Arrangement;
        Assert.Equal("You put Details in the place of 3D.", lab.Layout.Show(Two, Details, "You")!.Text);
        lab.Frames(6);
        Assert.Equal([List, One, Details], [.. lab.Places.Keys]);
        Assert.Equal([Details], lab.Layout.Arrangement.AmongViews);
        lab.Layout.Split(Details, PanelSide.Right, null, "You"); // Details can be open once, so the new half is a view.
        lab.Layout.Show(One, Extra, "You");
        lab.Layout.Move(List, PanelSide.Right, null, "You"); // Not a view, so it stays there.

        Assert.Equal("You brought back the 2 views.", lab.Layout.ResetViews("You")!.Text);
        Assert.Equal([One, Two, Details, List], PanelTree.PanelsOf(lab.Layout.Arrangement));
        Assert.Empty(lab.Layout.Arrangement.AmongViews);
        Assert.Null(lab.Layout.ResetViews("You"));
        for (var i = 0; i < 5; i++)
        {
            lab.Layout.Undo("You");
        }

        Assert.Same(before, lab.Layout.Arrangement);
    }

    [Fact]
    public void ALayoutOfAnEarlierVersionOpensAsItWas()
    {
        var states = new FakeStates();
        states.All[(PanelLayoutStore.Scope, PanelLayoutStore.Key)] =
            """
            {"format":1,"current":"mine","working":{"pictures":{"main":{"kind":"tabs","panels":["old.3d"]},"closed":{"old.top":{"side":"Tab","beside":["old.3d"],"share":0.5}}}},
            "saved":{"mine":{"main":{"kind":"split","direction":"Across","share":0.3,"first":{"kind":"tabs","panels":["lab.list"]},
            "second":{"kind":"split","direction":"Down","share":0.6,"first":{"kind":"tabs","panels":["old.3d"]},"second":{"kind":"tabs","panels":["old.top","lab.extra"],"front":"old.top"}}}}}}
            """;
        using var lab = Lab(states);
        Assert.Equal([List, Two, One], [.. lab.Places.Keys]);
        Assert.Equal("3D", lab.Host.Find(Two)!.Title);
        Assert.InRange(lab.Places[Two].Size.Y, 410, 425);

        // The spot of a closed one too.
        lab.Layout.Switch("pictures", "You");
        lab.Layout.Open("old.top", "You");
        Assert.Equal([Two, One], PanelTree.TabsOf(lab.Layout.Arrangement, Two)!.Panels);
    }

    [Fact]
    public void ACopyOfASavedWorkspaceKeepsItsNotes()
    {
        using var lab = Lab();
        lab.Layout.Note(One, JsonSerializer.SerializeToElement(1));
        lab.Layout.Save("Mine", "You");
        lab.Layout.Note(One, JsonSerializer.SerializeToElement(2));
        lab.Restart();
        Assert.Equal(2, lab.Layout.NoteOf(One)!.Value.GetInt32());
        lab.Layout.Close(List, "You");
        lab.Layout.Undo("You");
        Assert.Equal(2, lab.Layout.NoteOf(One)!.Value.GetInt32());
        lab.Layout.Close(List, "You");
        lab.Layout.Reset("You");
        Assert.Equal(1, lab.Layout.NoteOf(One)!.Value.GetInt32());
    }

    [Fact]
    public void AnyPanelFillsTheSpaceOfTheViewsForAWhile()
    {
        using var lab = Lab();
        var before = lab.Layout.Arrangement;
        lab.Layout.ShowAlone(Details);
        lab.Frames(4);
        Assert.Equal([List, Details], [.. lab.Places.Keys]);
        Assert.Same(before, lab.Layout.Arrangement);
        Assert.False(lab.Layout.CanUndo);
        lab.Layout.Change(One, JsonSerializer.SerializeToElement(new { shows = "front" }), "You");
        Assert.Equal(Details, lab.Layout.Alone); // Nothing moved.
        lab.Layout.Split(One, PanelSide.Below, null, "You");
        Assert.Null(lab.Layout.Alone);
        lab.Frames(4);
        Assert.Equal(5, lab.Places.Count);
    }

    [Fact]
    public void TheNameInTheCornerOpensTheMenu()
    {
        using var lab = Lab();
        lab.Click(lab.TabOf(One));
        Assert.True(IsMenuOpen);
        Choose(lab, One, 1); // Front
        Assert.False(IsMenuOpen);
        Assert.Equal("You changed Top to Front.", lab.Layout.LastChange!.Text);

        // Below the directions are the panels, behind one line: Details, Extra, List.
        lab.Click(lab.TabOf(One));
        ChoosePanel(lab, One, 1);
        Assert.Equal("You put Extra in the place of Front.", lab.Layout.LastChange!.Text);

        // The same menu on a panel. A drag of the tab opens nothing.
        lab.Click(lab.TabOf(Extra));
        Choose(lab, Extra, 0);
        Assert.Equal([List, Three, Two, Details], PanelTree.PanelsOf(lab.Layout.Arrangement)); // The first one is closed, and showed the front.
        lab.Drag(lab.TabOf(Three), lab.TabOf(Three) + new Vector2(8, 0));
        Assert.False(IsMenuOpen);
        lab.Click(lab.TabOf(Three));
        ImGui.GetIO().AddKeyEvent(ImGuiKey.Escape, true);
        lab.Frames(3);
        Assert.False(IsMenuOpen);
    }

    [Fact]
    public void TheButtonAtTheEndOfTheTabsFillsTheSpace()
    {
        using var lab = Lab();
        lab.Layout.Move(Extra, PanelSide.Tab, One, "You");
        lab.Frames(6);
        var (min, size) = lab.Places[Extra];
        var at = min + new Vector2(size.X - 36, -14);
        lab.Click(at);
        Assert.Equal(Extra, lab.Layout.Alone);
        lab.Click(at);
        Assert.Null(lab.Layout.Alone);
    }

    [Fact]
    public void AnAgentChangesPlacesLikeAPerson()
    {
        using var lab = Lab();
        Assert.Contains("\"shows\":{\"lab.picture\":\"Top\",\"lab.picture#2\":\"3D\"}", PanelLab.Json(lab.Ask("layout")));
        Assert.Equal("test-agent changed 3D to Front.", lab.Ask("panel-show", new { place = "2", panel = "front" }).Message);
        Assert.Equal("test-agent put 3D to the right of Front.", lab.Ask("panel-split", new { place = "front", side = "right", panel = "3d" }).Message);
        Assert.Equal("test-agent put Extra in the place of Top.", lab.Ask("panel-show", new { place = "1", panel = "extra" }).Message);
        Assert.Equal("3D fills the space of the views.", lab.Ask("panel-alone", new { panel = "3" }).Message);
        Assert.Equal("test-agent brought back the 2 views.", lab.Ask("layout-reset", new { only = "views" }).Message);
        Assert.Equal("test-agent closed 3D.", lab.Ask("panel-close", new { panel = "3d" }).Message);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(CommandStatus.Success, lab.Ask("layout-undo").Status);
        }

        Assert.False(lab.Layout.CanUndo);
        Assert.Contains("There is no panel", lab.Ask("panel-show", new { place = "7", panel = "front" }).Message + lab.Ask("panel-show", new { place = "lab.list#2", panel = "front" }).Message);
        Assert.Contains("only be open once", lab.Ask("panel-split", new { place = "list", side = "right", panel = "list" }).Message);
    }

    [Fact]
    public void ManyClosedCopiesDoNotPileUp()
    {
        using var lab = Lab();
        for (var i = 0; i < 30; i++)
        {
            lab.Layout.Split(One, PanelSide.Right, null, "You");
        }

        foreach (var copy in PanelTree.PanelsOf(lab.Layout.Arrangement).Where(panel => PanelId.Parse(panel).Number > 2).ToList())
        {
            lab.Layout.Close(copy, "You");
        }

        Assert.Equal(8, lab.Layout.Arrangement.Closed.Count);
        Assert.Equal(10, lab.Layout.Arrangement.States.Count);
    }

    private static bool IsMenuOpen => ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);

    // Lines are as high as the text and the space between two of them.
    private static void Choose(DockLab lab, string panel, int item)
    {
        lab.Click(Line(lab, panel, item));
    }

    private static void ChoosePanel(DockLab lab, string panel, int item)
    {
        var line = Line(lab, panel, 3);
        lab.Click(line);
        lab.Click(line + new Vector2(250, 10 + item * (ImGui.GetTextLineHeight() + 8))); // The other menu is beside it.
    }

    // The menu is right below the handle.
    private static Vector2 Line(DockLab lab, string panel, int item)
    {
        return lab.TabOf(panel) + new Vector2(0, 4 + 8 + 6 + item * (ImGui.GetTextLineHeight() + 8) + (item < 3 ? 0 : 9));
    }
}

public sealed class PicturePanel(DockLab lab) : IEditorPanel
{
    public string Id => "lab.picture";

    public string Title => "Picture";

    public bool IsView => true;

    public bool AllowsCopies => true;

    public IReadOnlyList<PanelVariant> Variants =>
        [.. new[] { ("top", "Top"), ("front", "Front"), ("3d", "3D") }.Select(one => new PanelVariant(one.Item1, one.Item2, JsonSerializer.SerializeToElement(new { shows = one.Item1 })))];

    public IReadOnlyDictionary<string, string> FormerIds => new Dictionary<string, string> { ["old.top"] = "lab.picture#1:top", ["old.3d"] = "lab.picture#2:3d" };

    public void Draw(IPanelUi ui)
    {
        lab.Corners[ui.Panel] = ImGui.GetWindowPos();
        lab.Places[ui.Panel] = (ImGui.GetCursorScreenPos(), ImGui.GetWindowSize());
        ui.Text(ui.State?.GetProperty("shows").GetString() ?? "");
    }
}

public sealed class PicturesWorkspace : IPanelWorkspace
{
    public string Id => "pictures";

    public string Title => "Pictures";

    public int Order => -1;

    public PanelArrangement Arrangement => new(new PanelSplit(PanelDirection.Across, 0.2f, new PanelTabs(["lab.list"]),
        new PanelSplit(PanelDirection.Across, 0.75f,
            new PanelSplit(PanelDirection.Down, 0.5f, new PanelTabs(["lab.picture:top"]), new PanelTabs(["lab.picture#2:3d"])),
            new PanelTabs(["lab.details"]))));
}
