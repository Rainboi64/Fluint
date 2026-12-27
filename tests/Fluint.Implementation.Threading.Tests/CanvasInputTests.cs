//
// CanvasInputTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Input;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Assert = Xunit.Assert;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>A canvas with everything a person can do on it: for graphs, curves and maps in a panel.</summary>
[Collection("ImGui")]
public class CanvasInputTests
{
    private readonly List<CanvasInput> _seen = [];
    private bool _button;
    private string _text = "";

    [Fact]
    public void EveryButtonIsPressedHeldAndLetGoAlsoOutside()
    {
        using var lab = new PanelLab(Draw);
        var io = ImGui.GetIO();
        foreach (var (button, native) in new[] { (MouseButton.Left, 0), (MouseButton.Right, 1), (MouseButton.Middle, 2) })
        {
            io.AddMousePosEvent(60, 60);
            Frames(lab, 3);
            _seen.Clear();
            io.AddMouseButtonEvent(native, true);
            Frames(lab, 2);
            io.AddMousePosEvent(600, 60);
            Frames(lab, 2);
            io.AddMouseButtonEvent(native, false);
            Frames(lab, 2);
            Assert.Equal(button, Assert.Single(_seen, one => one.Pressed != null).Pressed);
            Assert.Equal(button, Assert.Single(_seen, one => one.Released != null).Released);
            Assert.True(_seen.Count(one => one.Held == button) >= 4);
            Frames(lab, 30); // So that two clicks are not a double click.
        }
    }

    [Fact]
    public void TheWheelAndTheFingersReachOnlyTheCanvasUnderTheMouse()
    {
        using var lab = new PanelLab(Draw);
        var io = ImGui.GetIO();
        io.AddMousePosEvent(60, 60);
        Frames(lab, 2);
        _seen.Clear();
        io.AddMouseWheelEvent(0, 2);
        Frames(lab, 1);
        Assert.Equal(2, _seen[^1].Wheel);
        io.AddMouseWheelEvent(0, 2);
        Frames(lab, 1, new GestureSnapshot { IsTouchpadScroll = true, PanDelta = new(3, 4), MagnificationDelta = 0.1f });
        Assert.Equal((0f, new Fluint.Layer.Mathematics.Vector2(3, 4), 0.1f), (_seen[^1].Wheel, _seen[^1].Pan, _seen[^1].Zoom));
        io.AddMousePosEvent(60, 500);
        Frames(lab, 2, new GestureSnapshot { PanDelta = new(3, 4) });
        Assert.Equal(default, _seen[^1].Pan);
    }

    [Fact]
    public void AClickIntoThePanelGivesItTheKeyboardUntilTheNextOneElsewhere()
    {
        using var lab = new PanelLab(Draw, ui => ui.Button("other", "Other"));
        var io = ImGui.GetIO();
        Key(ImGuiKey.A);
        Assert.Null(lab.Host.Keyboard);
        Assert.DoesNotContain(_seen, one => one.Keys.Count > 0);

        lab.Click(new Vector2(60, 60));
        Assert.Equal("test.first", lab.Host.Keyboard);
        Key(ImGuiKey.Delete);
        Key(ImGuiKey.Z);
        Assert.Equal([Layer.Input.Key.Delete, Layer.Input.Key.Z], _seen.SelectMany(one => one.Keys));

        // A button of the same panel does not take it away, and a field only as long as somebody types.
        lab.Click(new Vector2(60, 142));
        Assert.True(_button);
        Assert.Equal("test.first", lab.Host.Keyboard);
        _seen.Clear();
        lab.Type(new Vector2(250, 166), "xy");
        Assert.Equal("xy", _text);
        Assert.DoesNotContain(_seen, one => one.Keys.Contains(Layer.Input.Key.X));

        lab.Click(new Vector2(390, 650)); // Outside of every panel.
        Assert.Null(lab.Host.Keyboard);

        // And a panel that is not shown any more does not keep it.
        lab.Click(new Vector2(60, 60));
        lab.Frame("test.second");
        lab.Frame("test.second");
        lab.Frame("test.second");
        Assert.Null(lab.Host.Keyboard);
        return;

        void Key(ImGuiKey key)
        {
            io.AddKeyEvent(key, true);
            Frames(lab, 2);
            io.AddKeyEvent(key, false);
            Frames(lab, 2);
        }
    }

    [Fact]
    public void ACanvasThatOnlyLooksAtTheMouseLeavesTheKeyboardAlone()
    {
        using var lab = new PanelLab(ui => ui.Canvas("wheel", 100, canvas => canvas.Curve(default, new(10, 0), new(20, 30), new(40, 40), ThemeColor.Accent)));
        lab.Click(new Vector2(60, 60));
        Assert.Null(lab.Host.Keyboard);
    }

    [Theory]
    [InlineData(80, 80, 190, 200)]
    [InlineData(100, 284, 284, 284)] // The panel is narrower than three times that, so one is below the other.
    public void TwoPartsStandSideBySideOrOneBelowTheOtherAndAnAgentSeesBoth(float width, float expected, float least, float most)
    {
        var (main, side) = (0f, 0f);
        using var lab = new PanelLab(ui => ui.Side("parts", width, () => ui.Canvas("graph", 0, canvas => main = canvas.Size.X),
            () => ui.Canvas("rest", 50, canvas => side = canvas.Size.X)));
        lab.Frame("test.first");
        lab.Frame("test.first");
        Assert.Equal(expected, side);
        Assert.InRange(main, least, most);
        Assert.Equal(["graph", "rest"], lab.Host.Read("test.first").Controls.Select(control => control.Id));
    }

    [Fact]
    public void TheNarrowPartCanComeFirst()
    {
        var (main, side, isDrawn) = (Vector2.Zero, Vector2.Zero, true);
        using var lab = new PanelLab(ui => ui.Side("parts", 80, () => Part(ui, "graph", ref main), () => Part(ui, "rest", ref side), true));
        lab.Frame("test.first");
        lab.Frame("test.first");
        isDrawn = false;
        Assert.True(side.X < main.X, $"{side} {main}");
        Assert.Equal(side.Y, main.Y);
        Assert.Equal(["rest", "graph"], lab.Host.Read("test.first").Controls.Select(control => control.Id));
        return;

        void Part(IPanelUi ui, string id, ref Vector2 at)
        {
            at = isDrawn ? ImGui.GetCursorScreenPos() : at;
            ui.Button(id, id);
        }
    }

    [Fact]
    public void ALongMenuIsSearchedByTyping()
    {
        string? chosen = null;
        var opens = false;
        using var lab = new PanelLab(ui =>
        {
            opens |= ui.Button("open", "Open");
            chosen = ui.Menu("boxes", opens, () => [new PanelMenuItem("a", "Alpha") { Hint = "The first" }, new PanelMenuItem("b", "Beta"), new PanelMenuItem("g", "Gamma") { Hint = "Not a beta" }], "Search") ?? chosen;
            opens = false;
        });
        foreach (var (typed, expected) in new[] { ("BET", "b"), ("not", "g"), ("", "a"), ("zebra", null) })
        {
            chosen = null;
            opens = true;
            lab.Frame("test.first");
            lab.Frame("test.first");
            ImGui.GetIO().AddInputCharactersUTF8(typed);
            lab.Frame("test.first");
            lab.Frame("test.first");
            ImGui.GetIO().AddKeyEvent(ImGuiKey.Enter, true);
            lab.Frame("test.first");
            ImGui.GetIO().AddKeyEvent(ImGuiKey.Enter, false);
            lab.Frame("test.first");
            lab.Frame("test.first");
            Assert.Equal(expected, chosen);
        }

        // An agent does not have to search.
        Assert.Equal(["open", "boxes.a", "boxes.b", "boxes.g"], lab.Host.Read("test.first").Controls.Select(control => control.Id));
        lab.Host.Press("test.first", "boxes.g");
        Assert.Equal("g", chosen);
    }

    [Fact]
    public void EveryKindOfValueHasItsControl()
    {
        var values = Layer.Values.DescribedValues.Of(typeof(Everything));
        var json = values.Values.ToDictionary(info => info.Name, _ => (string?)null);
        using var lab = new PanelLab(ui =>
        {
            foreach (var info in values.Values)
            {
                var value = json[info.Name];
                if (ui.Value(info.Name, info, ref value))
                {
                    json[info.Name] = value;
                }
            }
        });
        Assert.Equal([PanelControlKind.Number, PanelControlKind.Number, PanelControlKind.Checkbox, PanelControlKind.Choice, PanelControlKind.TextField, PanelControlKind.TextField],
            lab.Host.Read("test.first").Controls.Select(control => control.Kind));
        foreach (var (name, typed, expected) in new[] { ("heat", "2.5", "2.5"), ("count", "7", "7"), ("on", "true", "true"), ("side", "Right", "\"right\""), ("title", "a \"b\"", "\"a \\\"b\\\"\""), ("limit", "$most", "\"$most\""), ("limit", "", null), ("limit", "3,5", "3.5") })
        {
            lab.Host.Set("test.first", name, name == "side" ? "right" : typed);
            Assert.Equal(expected, json[name]);
        }

        json["heat"] = "\"$height\""; // Refers to something else, so it is a text now.
        Assert.Equal("$height", lab.Host.Read("test.first").Controls[0].Value);
        lab.Frame("test.first");
    }

    private enum Side
    {
        Left,
        Right
    }

    private sealed record Everything([Layer.Values.Value("How hot.", Min = 0, Max = 10)] double Heat = 1, [Layer.Values.Value("How many.")] int Count = 3, [Layer.Values.Value("Whether.")] bool On = false,
        [Layer.Values.Value("Where.")] Side Side = Side.Left, [Layer.Values.Value("What.")] string Title = "x", [Layer.Values.Value("At most.")] double? Limit = null);

    private void Draw(IPanelUi ui)
    {
        ui.Canvas("graph", 120, canvas => _seen.Add(canvas.Input));
        _button |= ui.Button("press", "Press");
        ui.TextField("text", ref _text);
    }

    private static void Frames(PanelLab lab, int count, GestureSnapshot fingers = default)
    {
        for (var i = 0; i < count; i++)
        {
            lab.Frame(fingers, "test.first");
        }
    }
}
