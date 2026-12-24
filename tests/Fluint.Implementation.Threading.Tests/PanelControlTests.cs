#nullable enable

using System.Numerics;
using Fluint.Layer.Commands;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Assert = Xunit.Assert;
using Point = Fluint.Layer.Mathematics.Vector2;
using World = Fluint.Layer.Mathematics.Vector3;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>The controls that the panels of the map editor brought: lists, pictures, vectors, and values that are dragged.</summary>
[Collection("ImGui")]
public sealed class PanelControlTests
{
    private static readonly PanelIcon Eye = new("eye", [[new Point(0, 0.5f), new Point(1, 0.5f)]]);

    [Fact]
    public void AListAsksOnlyForTheRowsThatCanBeSeen_AndAnAgentGetsAll()
    {
        var asked = new List<int>();
        var pressed = "";
        using var lab = new PanelLab(ui => ui.List("all", 5000, i =>
        {
            asked.Add(i);
            if (ui.Row($"row.{i}", $"Row {i}") == RowAction.Select)
            {
                pressed = $"row.{i}";
            }
        }));
        lab.Frame("test.first");
        asked.Clear();
        lab.Frame("test.first");
        Assert.Equal(0, asked[0]);
        Assert.InRange(asked.Count, 20, 60);

        Assert.Equal(5001, lab.Host.Read("test.first").Controls.Count);
        Assert.Equal(CommandStatus.Success, lab.Ask("panel-press", new { panel = "test.first", control = "row.4711" }).Status);
        Assert.Equal("row.4711", pressed);

        var io = ImGui.GetIO();
        io.AddMousePosEvent(50, 300);
        lab.Frame("test.first");
        for (var i = 0; i < 10; i++)
        {
            io.AddMouseWheelEvent(0, -5);
            lab.Frame("test.first");
        }

        asked.Clear();
        lab.Frame("test.first");
        Assert.InRange(asked[0], 20, 500);
        Assert.InRange(asked.Count, 20, 60);
    }

    [Fact]
    public void AListScrollsToARowWhenThereIsANewReason()
    {
        var (first, last) = (-1, -1);
        var reason = "nothing";
        using var lab = new PanelLab(ui =>
        {
            first = -1;
            ui.List("all", 1000, i =>
            {
                (first, last) = (first < 0 ? i : first, i);
                ui.Row($"row.{i}", $"Row {i}");
            }, (500, reason));
        });
        for (var i = 0; i < 3; i++)
        {
            lab.Frame("test.first");
        }

        Assert.InRange(500, first, last);
        // The person scrolls away, and stays there.
        var io = ImGui.GetIO();
        io.AddMousePosEvent(50, 300);
        lab.Frame("test.first");
        for (var i = 0; i < 40; i++)
        {
            io.AddMouseWheelEvent(0, 10);
            lab.Frame("test.first");
        }

        Assert.Equal(0, first);
        reason = "selected again";
        lab.Frame("test.first");
        lab.Frame("test.first");
        Assert.InRange(500, first, last);
    }

    [Fact]
    public void AListReportsAClickBelowItsRows()
    {
        var (free, rows) = (0, 0);
        using var lab = new PanelLab(ui => free += ui.List("all", 3, i => rows += ui.Row($"row.{i}", $"Row {i}") == RowAction.None ? 0 : 1) ? 1 : 0);
        lab.Click(PanelLab.Origin + new Vector2(40, 200));
        Assert.Equal((1, 0), (free, rows));
        lab.Click(PanelLab.Origin + new Vector2(40, 25));
        Assert.Equal((1, 1), (free, rows));
        lab.Ask("panel-press", new { panel = "test.first", control = "all" });
        Assert.Equal((2, 1), (free, rows));
    }

    [Fact]
    public void AFailingRowDoesNotBreakTheFrame()
    {
        using var lab = new PanelLab(ui => ui.List("all", 3, i => throw new InvalidOperationException("no")), ui => ui.Text("fine"));
        for (var i = 0; i < 3; i++)
        {
            Assert.True(lab.Frame("test.first", "test.second") > 0);
        }
    }

    [Fact]
    public void ARowHasAnIconAMarkAndAButton()
    {
        var actions = new List<RowAction>();
        var look = new RowLook(Eye, ThemeColor.Entity, true, new RowMark(ThemeColor.Other, "Selected by Ada"), new RowButton(Eye, "Hide"));
        using var lab = new PanelLab(ui =>
        {
            actions.Add(ui.Row("a", "A", look: look));
            ui.Row("b", "B");
        });
        var width = 300 - 2 * PanelLab.Origin.X;
        lab.Click(PanelLab.Origin + new Vector2(width - 6, 8));
        lab.Click(PanelLab.Origin + new Vector2(60, 8));
        Assert.Equal([RowAction.Button, RowAction.Select], actions.Where(action => action != RowAction.None));

        Assert.Contains("""{"kind":"row","id":"a","label":"A","icon":"eye","faded":true,"mark":"Selected by Ada","button":"Hide","enabled":true}""",
            PanelLab.Json(lab.Ask("panel-read", new { panel = "test.first" })));
        actions.Clear();
        lab.Ask("panel-press", new { panel = "test.first", control = "a", action = "button" });
        Assert.Contains(RowAction.Button, actions);
        Assert.Contains("no button", lab.Ask("panel-press", new { panel = "test.first", control = "b", action = "button" }).Message);
    }

    [Fact]
    public void ARightClickOpensAMenu_AndAnAgentSeesItsItemsAsControls()
    {
        var (chosen, isReady) = (new List<string>(), true);
        using var lab = new PanelLab(ui =>
        {
            var action = ui.Row("a", "A");
            if (ui.Menu("menu", action == RowAction.Menu, () =>
                [new("rename", "Rename", "F2", isReady), new("save", "Save", StartsGroup: true, IsPersonOnly: true)]) is { } item)
            {
                chosen.Add(item);
            }
        });
        var io = ImGui.GetIO();
        var row = PanelLab.Origin + new Vector2(60, 8);
        RightClick();
        Assert.True(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup));
        lab.Click(row + new Vector2(20, 18)); // The menu begins where the mouse was.
        Assert.Equal(["rename"], chosen);
        Assert.False(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup));

        // One that cannot be chosen does nothing, and a click beside the menu closes it.
        isReady = false;
        RightClick();
        lab.Click(row + new Vector2(20, 18));
        lab.Click(row + new Vector2(20, 200));
        Assert.Equal(["rename"], chosen);
        Assert.False(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup));

        Assert.EndsWith("""{"kind":"menu_item","id":"menu.rename","label":"Rename","enabled":false},{"kind":"menu_item","id":"menu.save","label":"Save","enabled":true,"person_only":true}]}""",
            PanelLab.Json(lab.Ask("panel-read", new { panel = "test.first" })));
        Assert.Contains("disabled", lab.Ask("panel-press", new { panel = "test.first", control = "menu.rename" }).Message);
        Assert.Contains("Only the person", lab.Ask("panel-press", new { panel = "test.first", control = "menu.save" }).Message);
        isReady = true;
        Assert.Equal(CommandStatus.Success, lab.Ask("panel-press", new { panel = "test.first", control = "menu.rename" }).Status);
        Assert.Equal(["rename", "rename"], chosen);
        return;

        void RightClick()
        {
            io.AddMousePosEvent(row.X, row.Y);
            lab.Frame("test.first");
            foreach (var isDown in new[] { true, false })
            {
                io.AddMouseButtonEvent(1, isDown);
                lab.Frame("test.first");
            }

            lab.Frame("test.first");
        }
    }

    [Fact]
    public void PicturesAreAChoice()
    {
        var shape = "box";
        using var lab = new PanelLab(ui => ui.Pictures("shape", ref shape, [new PanelPicture("box", "Box", Eye), new PanelPicture("room", "Room", Eye, "Walls")], ""));
        lab.Click(PanelLab.Origin + new Vector2(140, 20));
        Assert.Equal("room", shape);
        Assert.Contains("""
                        "kind":"choice","id":"shape","label":"","value":"room","choices":["box","room"],"hint":"room: Walls"
                        """, PanelLab.Json(lab.Ask("panel-read", new { panel = "test.first" })));
        lab.Ask("panel-set", new { panel = "test.first", control = "shape", value = "box" });
        Assert.Equal("box", shape);
    }

    [Fact]
    public void AColourIsTypedOrPicked_AndAnAgentWritesItTheSameWay()
    {
        var (color, steps, changes) = (0xED6AFFu, 0, 0);
        using var lab = new PanelLab(ui =>
        {
            if (ui.Color("accent", ref color, ""))
            {
                changes++;
                steps += ui.IsContinuing ? 0 : 1;
            }
        });
        lab.Type(PanelLab.Origin + new Vector2(150, 8), "102030");
        Assert.Equal((0x102030u, 1), (color, changes));
        lab.Type(PanelLab.Origin + new Vector2(150, 8), "pink");
        Assert.Equal((0x102030u, 1), (color, changes));

        // The square opens the picker, right below the mouse. One drag in it is one step.
        lab.Click(PanelLab.Origin + new Vector2(8, 8));
        Assert.True(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup));
        Drag(lab, PanelLab.Origin + new Vector2(60, 80), 40);
        Assert.Equal(2, steps);
        Assert.True(changes > 6, $"{changes}");
        Assert.NotEqual(0x102030u, color);
        Drag(lab, PanelLab.Origin + new Vector2(60, 80), 20);
        Assert.Equal(3, steps);

        Assert.Equal(CommandStatus.Success, lab.Ask("panel-set", new { panel = "test.first", control = "accent", value = "#ed6aff" }).Status);
        Assert.Equal(0xED6AFFu, color);
        Assert.Contains("""{"kind":"color","id":"accent","label":"","value":"#ED6AFF","enabled":true}""",
            PanelLab.Json(lab.Ask("panel-read", new { panel = "test.first" })));
        Assert.Contains("#RRGGBB", lab.Ask("panel-set", new { panel = "test.first", control = "accent", value = "pink" }).Message);
    }

    [Fact]
    public void AVectorIsThreeNumbers()
    {
        var size = new World(1, 2, 3);
        using var lab = new PanelLab(ui => ui.Vector("size", ref size, "", 0.001f, unit: "m"));
        lab.Type(PanelLab.Origin + new Vector2(130, 8), "4,5 m");
        Assert.Equal(new World(1, 4.5f, 3), size);
        lab.Ask("panel-set", new { panel = "test.first", control = "size.z", value = "7" });
        Assert.Equal(new World(1, 4.5f, 7), size);
        Assert.Contains("below 0.001", lab.Ask("panel-set", new { panel = "test.first", control = "size.x", value = "0" }).Message);
        Assert.Contains("\"id\":\"size.y\",\"label\":\"y\",\"value\":4.5,\"min\":0.001,\"unit\":\"m\"",
            PanelLab.Json(lab.Ask("panel-read", new { panel = "test.first" })));
    }

    [Fact]
    public void ADraggedNumberChangesAtOnce_AndSaysWhatBelongsTogether()
    {
        var (value, steps) = (5f, 0);
        var seen = new List<float>();
        using var lab = new PanelLab(ui =>
        {
            if (ui.Number("width", ref value, 0, 9, "Width", step: 0.1f))
            {
                steps += ui.IsContinuing ? 0 : 1;
                seen.Add(value);
            }
        });
        Drag(lab, PanelLab.Origin + new Vector2(10, 8), 30);
        Assert.Equal((8f, 1), (value, steps));
        Assert.True(seen.Count > 5);
        // Past the limit and back, it is where the mouse is and not somewhere else.
        Drag(lab, PanelLab.Origin + new Vector2(60, 8), 60, -110);
        Assert.Equal((3f, 2), (MathF.Round(value, 3), steps));
        // A click alone is nothing.
        lab.Click(PanelLab.Origin + new Vector2(10, 8));
        Assert.Equal(2, steps);
        lab.Type(PanelLab.Origin + new Vector2(200, 8), "4");
        Assert.Equal((4f, 3), (value, steps));
    }

    [Fact]
    public void ASliderSaysWhatBelongsTogetherToo()
    {
        var (value, steps, changes) = (0f, 0, 0);
        using var lab = new PanelLab(ui =>
        {
            if (ui.Slider("height", ref value, 0, 10, ""))
            {
                changes++;
                steps += ui.IsContinuing ? 0 : 1;
            }
        });
        Drag(lab, PanelLab.Origin + new Vector2(20, 8), 100);
        Assert.Equal(1, steps);
        Assert.True(changes > 5);
        Drag(lab, PanelLab.Origin + new Vector2(150, 8), -50);
        Assert.Equal(2, steps);
    }

    [Fact]
    public void ALongLabelIsNotCutOff()
    {
        var (first, second) = (1, 1);
        float top = 0, below = 0;
        using var lab = new PanelLab(ui =>
        {
            ui.Number("a", ref first, label: "How thick the outer walls of the whole building are");
            top = ImGui.GetItemRectMin().Y;
            ui.Number("b", ref second, label: "Doors");
            below = ImGui.GetItemRectMin().Y;
        });
        lab.Frame("test.first");
        lab.Frame("test.first");
        // It stands above its field, so that one begins lower.
        Assert.True(top >= PanelLab.Origin.Y + ImGui.GetTextLineHeight(), $"{top}");
        Assert.True(below > top);
    }

    [Fact]
    public void ColumnsCanHaveDifferentWidths()
    {
        var widths = new List<float>();
        using var lab = new PanelLab(ui =>
        {
            widths.Clear();
            using (ui.Columns(3f, 1f))
            {
                ui.Canvas("wide", 10, canvas => widths.Add(canvas.Size.X));
                ui.Canvas("narrow", 10, canvas => widths.Add(canvas.Size.X));
            }
        });
        lab.Frame("test.first");
        Assert.Equal(3, widths[0] / widths[1], 0.1f);
        Assert.Throws<PanelException>(() => new Fluint.UI.Base.Panels.PanelReader("p", null!, () => null).Columns(1f, 0f));
    }

    [Fact]
    public void ACanvasFillsTheRestAndKnowsWhereItIs()
    {
        var (size, position) = (Point.Zero, Point.Zero);
        using var lab = new PanelLab(ui =>
        {
            ui.Text("above");
            ui.Canvas("view", 0, canvas => (size, position) = (canvas.Size, canvas.Position));
        });
        lab.Frame("test.first");
        Assert.Equal(PanelLab.Origin.X, position.X);
        Assert.Equal(600 - PanelLab.Origin.Y, position.Y + size.Y, 1f);
    }

    [Fact]
    public void PressingACanvasTakesTheKeyboardFromAField()
    {
        var text = "";
        using var lab = new PanelLab(ui =>
        {
            ui.TextField("name", ref text, "");
            ui.Canvas("view", 100, _ => { });
        });
        lab.Click(PanelLab.Origin + new Vector2(60, 8));
        Assert.True(ImGui.GetIO().WantTextInput);
        lab.Click(PanelLab.Origin + new Vector2(60, 80));
        lab.Frame("test.first");
        Assert.False(ImGui.GetIO().WantTextInput);
    }

    // Goes these ways one after the other, with the button held down.
    [Theory]
    [InlineData("2.5+0.25", 2.75)]
    [InlineData("2,5 m + 25", 27.5)]
    [InlineData("+1", 5.0)]
    [InlineData("*2", 8.0)]
    [InlineData("/ 4", 1.0)]
    [InlineData("*2+1", 9.0)]
    [InlineData("+1*3", 7.0)]
    [InlineData("-1", -1.0)]
    [InlineData("2-3", -1.0)]
    [InlineData("+-1", 3.0)]
    [InlineData("(1+2)*-(3)", -9.0)]
    [InlineData("1e2", 100.0)]
    [InlineData("0.1+0.2", 0.3)]
    [InlineData("", null)]
    [InlineData("2+", null)]
    [InlineData("1/0", null)]
    [InlineData("1/(2-2)", null)]
    [InlineData("(1", null)]
    [InlineData("1)", null)]
    [InlineData("two", null)]
    [InlineData("1.2.3", null)]
    [InlineData("2 3", null)]
    [InlineData("1e999", null)]
    public void ANumberCanBeASumAndGoOnFromTheOneBefore(string text, double? expected)
    {
        var isNumber = NumberChange.TryParse(text, "m", out var change);
        Assert.Equal(expected, isNumber ? Math.Round(change.Of(4.0), 9) : null);
        using var lab = new PanelLab(ui =>
        {
            var value = 4.0;
            if (ui.Number("a", ref value, unit: "m"))
            {
                Assert.Equal(expected, value);
                isNumber = false; // Used up.
            }
        });
        var answer = lab.Ask("panel-set", new { panel = "test.first", control = "a", value = text });
        Assert.Equal(expected != null, answer.Status == CommandStatus.Success);
        Assert.False(isNumber);
        Assert.False(NumberChange.TryParse(new string('(', 5000), null, out _));
    }

    [Fact]
    public void NumbersOfSeveralThingsAreChangedEachFromWhereItIs()
    {
        var (width, height) = (new[] { 1f, 2f }, new[] { 3f, 3f });
        var used = 0;
        using var lab = new PanelLab(ui =>
        {
            var numbers = new[] { width, height }.Select((values, i) => new PanelNumber($"size.{"wh"[i]}", "WH"[i].ToString(), values.Distinct().Count() == 1 ? values[0] : null, i == 0 ? "Width" : "Height")
            {
                Min = 0.5, Unit = "m"
            }).ToArray();
            if (ui.Numbers("size", numbers, "") is var (which, change))
            {
                used++;
                var values = which == 0 ? width : height;
                (values[0], values[1]) = (change.Of(values[0]), change.Of(values[1]));
            }
        });
        lab.Type(PanelLab.Origin + new Vector2(60, 8), "+0.1");
        Assert.Equal([1.1f, 2.1f], width);
        lab.Type(PanelLab.Origin + new Vector2(200, 8), "*2");
        Assert.Equal([6f, 6f], height);
        lab.Type(PanelLab.Origin + new Vector2(200, 8), "0"); // The lowest it can be, as in any other field.
        Assert.Equal([0.5f, 0.5f], height);
        lab.Type(PanelLab.Origin + new Vector2(60, 8), "wide");
        Assert.Equal((3, 1.1f), (used, width[0]));

        // A letter can be dragged when all have the same, and says nothing when they differ.
        Drag(lab, PanelLab.Origin + new Vector2(5, 8), 20);
        Assert.Equal(1.1f, width[0]);
        Drag(lab, PanelLab.Origin + new Vector2(150, 8), 20);
        Assert.Equal([1.5f, 1.5f], height);

        var read = PanelLab.Json(lab.Ask("panel-read", new { panel = "test.first" }));
        Assert.Contains("\"id\":\"size.w\",\"label\":\"Width\",\"min\":0.5", read);
        Assert.Contains("have different ones", read);
        Assert.Equal(CommandStatus.Success, lab.Ask("panel-set", new { panel = "test.first", control = "size.w", value = "2" }).Status);
        Assert.Equal([2f, 2f], width);
        Assert.Contains("below 0.5", lab.Ask("panel-set", new { panel = "test.first", control = "size.w", value = "-1" }).Message);
    }

    [Fact]
    public void ANumberStandsOnADrawing()
    {
        var (value, presses, below) = (2f, 0, 0);
        using var lab = new PanelLab(ui =>
        {
            ui.Canvas("drawing", 120, canvas => presses += canvas.IsHeld ? 1 : 0);
            using (ui.On(new Point(100, 60), 50))
            {
                ui.Number("width", ref value, 0.1f, label: "Width", unit: "m");
            }

            using (ui.On(new Point(5000, 60), 50)) // Kept inside, or the panel would become as wide.
            {
                ui.Number("height", ref value, 0.1f, label: "Height");
            }

            below += ui.Row("below", "Below") == RowAction.Select ? 1 : 0;
        });
        lab.Type(PanelLab.Origin + new Vector2(100, 60), "2+0.5");
        Assert.Equal((2.5f, 0), (value, presses));
        lab.Click(PanelLab.Origin + new Vector2(30, 20));
        Assert.True(presses > 0);
        // What follows is where it would be without them.
        lab.Click(PanelLab.Origin + new Vector2(60, 120 + ImGui.GetStyle().ItemSpacing.Y + 8));
        Assert.Equal(1, below);
        Assert.Equal(CommandStatus.Success, lab.Ask("panel-set", new { panel = "test.first", control = "width", value = "3 m" }).Status);
        Assert.Equal(3, value);

        using var wrong = new PanelLab(ui =>
        {
            ui.Row("a", "A");
            ui.On(default, 10);
        });
        Assert.Contains("does not follow a canvas", wrong.Ask("panel-read", new { panel = "test.first" }).Message + PanelLab.Json(wrong.Ask("panel-read", new { panel = "test.first" })));
    }

    [Fact]
    public void ASmallSearchIsAFieldLikeOthers()
    {
        var (text, keys) = ("", new List<SearchKey>());
        using var lab = new PanelLab(ui =>
        {
            keys.Add(ui.Search("find", ref text, "brick, w>2", small: true));
            ui.Row("a", "A");
        });
        lab.Type(PanelLab.Origin + new Vector2(100, 8), "brick");
        Assert.Equal("brick", text);
        Assert.Contains(SearchKey.Typed, keys);
        Assert.Contains(SearchKey.Enter, keys);
    }

    private static void Drag(PanelLab lab, Vector2 from, params float[] ways)
    {
        var io = ImGui.GetIO();
        io.AddMousePosEvent(from.X, from.Y);
        lab.Frame("test.first");
        lab.Frame("test.first");
        io.AddMouseButtonEvent(0, true);
        lab.Frame("test.first");
        foreach (var way in ways)
        {
            for (var i = 1; i <= 10; i++)
            {
                io.AddMousePosEvent(from.X + way * i / 10, from.Y);
                lab.Frame("test.first");
            }

            from.X += way;
        }

        io.AddMouseButtonEvent(0, false);
        lab.Frame("test.first");
        for (var i = 0; i < 30; i++)
        {
            lab.Frame("test.first"); // So that the next one is not a double click.
        }
    }
}
