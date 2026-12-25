#nullable enable

using System.Numerics;
using System.Text.Json;
using Fluint.Layer.UI.Panels;
using Fluint.UI.Base.Panels;
using ImGuiNET;
using Assert = Xunit.Assert;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>What the screen shows differently for now, without a change of the layout.</summary>
[Collection("ImGui")]
public class GlimpseTests
{
    private const string List = "lab.list", Details = "lab.details", Top = "lab.top", Solid = "lab.3d", Extra = "lab.extra";

    [Fact]
    public void OnlyTheViewsAreThere_AndEverythingComesBackAsItWas()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        var before = lab.Layout.Arrangement;
        Show(lab, PanelGlimpse.None with { OnlyViews = true });
        Assert.Equal([Top, Solid], [.. lab.Places.Keys]);
        Assert.Equal(DockLab.Space.X, lab.Places[Top].Size.X, 2f);
        Assert.False(lab.Layout.IsInFront(List));
        Assert.True(lab.Layout.IsInFront(Top));

        Show(lab, PanelGlimpse.None);
        Assert.Equal([List, Top, Solid, Details], [.. lab.Places.Keys]);
        Assert.Same(before, lab.Layout.Arrangement);
        Assert.False(lab.Layout.CanUndo);
        Assert.Empty(lab.States.All);
    }

    [Fact]
    public void WhoeverOpensAPanelIsSeen()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        Assert.Contains("Only the views", Text(lab.Ask("layout-only-views", new { on = true })));
        lab.Frames(4);
        Assert.False(lab.Places.ContainsKey(List));
        lab.Ask("panel-open", new { panel = "list" }); // It is open already, only not to be seen.
        lab.Frames(4);
        Assert.True(lab.Places.ContainsKey(List));

        lab.Ask("layout-only-views");
        Assert.True(lab.Layout.Glimpse.OnlyViews);
        lab.Ask("panel-open", new { panel = "extra" });
        lab.Frames(4);
        Assert.True(lab.Places.ContainsKey(Extra));
        Assert.False(lab.Layout.Glimpse.OnlyViews);
    }

    [Fact]
    public void APanelIsThereForAMoment_OpenOrNot()
    {
        using var lab = new DockLab();
        lab.Frames(6);
        Show(lab, PanelGlimpse.None with { Panel = Extra });
        Assert.True(lab.Places.ContainsKey(Extra));
        Assert.False(lab.Layout.IsOpen(Extra));
        Show(lab, PanelGlimpse.None);
        Assert.False(lab.Places.ContainsKey(Extra));

        // One that is there anyway, while the others are away.
        Show(lab, PanelGlimpse.None with { OnlyViews = true, Panel = List });
        Assert.Equal([List, Top, Solid], [.. lab.Places.Keys]);

        // And one behind another tab.
        lab.Layout.Switch("looking", "You");
        Show(lab, PanelGlimpse.None);
        Assert.False(lab.Places.ContainsKey(List));
        Show(lab, PanelGlimpse.None with { Panel = List });
        Assert.True(lab.Places.ContainsKey(List));
        Show(lab, PanelGlimpse.None with { Panel = "gone" });
        Assert.True(lab.Places.ContainsKey(Details));
    }

    [Fact]
    public void ATallPanelHasTheWholeSide_ButNotThePlaceOfAView()
    {
        using var lab = new DockLab();
        lab.Layout.Move(Extra, PanelSide.Below, Details, "You");
        lab.Frames(6);
        var half = lab.Places[Extra].Size;
        Show(lab, PanelGlimpse.None with { Tall = Extra });
        Assert.False(lab.Places.ContainsKey(Details));
        Assert.Equal(half.X, lab.Places[Extra].Size.X, 2f);
        Assert.True(lab.Places[Extra].Size.Y > half.Y * 1.8f);

        Show(lab, PanelGlimpse.None with { Tall = Top });
        Assert.True(lab.Places.ContainsKey(Solid));
        lab.Layout.Move(Extra, PanelSide.Below, Solid, "You");
        Show(lab, PanelGlimpse.None with { Tall = Extra });
        Assert.True(lab.Places.ContainsKey(Solid));
    }

    [Fact]
    public void APanelToWriteInIsTallWhileThePersonTypes_AndUntilTheMouseLeaves()
    {
        using var lab = new DockLab();
        lab.Layout.Move(Extra, PanelSide.Below, Details, "You");
        lab.Frames(6);
        var io = ImGui.GetIO();
        Click(lab.Places[Extra].Min + new Vector2(60, 34));
        Assert.True(io.WantTextInput);
        Assert.False(lab.Places.ContainsKey(Details));

        // The keyboard is still there, although the whole layout is another one now.
        io.AddInputCharactersUTF8("abc");
        lab.Frames(4);
        Assert.Equal("abc", lab.Words);

        Click(lab.Places[Extra].Min + new Vector2(60, 300));
        Assert.False(io.WantTextInput);
        Assert.False(lab.Places.ContainsKey(Details)); // What is under the mouse stays there.
        Click(lab.Places[Top].Min + new Vector2(60, 60));
        Assert.True(lab.Places.ContainsKey(Details));
        Assert.Equal(PanelGlimpse.None, lab.Layout.Glimpse);

        void Click(Vector2 at)
        {
            io.AddMousePosEvent(at.X, at.Y);
            lab.Frames(2);
            io.AddMouseButtonEvent(0, true);
            lab.Frames(2);
            io.AddMouseButtonEvent(0, false);
            lab.Frames(8);
        }
    }

    [Fact]
    public void ABorderMovedMeanwhileStaysWhereItIs()
    {
        using var lab = new DockLab();
        lab.Layout.Move(Extra, PanelSide.Below, Details, "You");
        lab.Frames(6);
        Show(lab, PanelGlimpse.None with { Tall = Extra });
        var from = new Vector2(lab.Places[Extra].Min.X - 8, 400);
        for (var x = 0; x < 16 && lab.Places[Extra].Size.X < 300; x += 2)
        {
            lab.Drag(from + new Vector2(x, 0), from + new Vector2(x - 150, 0));
        }

        var wide = lab.Places[Extra].Size.X;
        Assert.InRange(wide, 340, 420);
        Show(lab, PanelGlimpse.None);
        Assert.Equal(wide, lab.Places[Extra].Size.X, 3f);
        Assert.Equal(wide, lab.Places[Details].Size.X, 3f);
    }

    private static void Show(DockLab lab, PanelGlimpse glimpse)
    {
        lab.Layout.Glimpse = glimpse;
        lab.Frames(6);
    }

    private static string Text(object result)
    {
        return JsonSerializer.Serialize(result);
    }
}
