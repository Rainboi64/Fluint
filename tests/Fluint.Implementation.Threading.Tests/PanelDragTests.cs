#nullable enable

using System.Numerics;
using Fluint.Layer.Commands;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Assert = Xunit.Assert;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>Taking something from one control to another, with the mouse and with a command, and the controls that came with it.</summary>
[Collection("ImGui")]
public sealed class PanelDragTests
{
    private static readonly PanelDrag Brick = new(PanelDrag.File, "textures/brick.png", "brick.png");

    private readonly List<RowAction> _actions = [];
    private readonly List<PanelDrop> _asked = [];
    private readonly List<PanelDrop> _dropped = [];
    private DropAnswer? _answer = new("Put it here");
    private bool _isOff;

    // A row, and in another panel below it a canvas. Both know where they are.
    private Vector2 _row;
    private Vector2 _canvas;

    private PanelLab Lab()
    {
        return new PanelLab(ui =>
        {
            // For an agent the panel is only read. Nothing is on the screen then, and ImGui would crash the whole test run.
            if (CommandContext.Current == null)
            {
                _row = ImGui.GetCursorScreenPos() + new Vector2(60, 8);
            }

            using (ui.Disabled(_isOff))
            {
                _actions.Add(ui.Row("brick", "brick.png"));
                ui.Offer(Brick);
            }
        }, ui =>
        {
            ui.Canvas("view", 200, canvas => _canvas = new Vector2(canvas.Position.X, canvas.Position.Y));
            if (ui.Accept(drop =>
                {
                    _asked.Add(drop);
                    return _answer;
                }) is { } dropped)
            {
                _dropped.Add(dropped);
            }
        });
    }

    private static void Move(PanelLab lab, Vector2 at)
    {
        ImGui.GetIO().AddMousePosEvent(at.X, at.Y);
        Frames(lab);
    }

    private static void Button(PanelLab lab, bool isDown)
    {
        ImGui.GetIO().AddMouseButtonEvent(0, isDown);
        Frames(lab);
    }

    private static void Frames(PanelLab lab, int count = 2)
    {
        for (var i = 0; i < count; i++)
        {
            lab.Frame("test.first", "test.second");
        }
    }

    private void PickUp(PanelLab lab)
    {
        Frames(lab);
        Move(lab, _row);
        Button(lab, true);
        Move(lab, _row + new Vector2(2, 0));
        Assert.Null(lab.Host.Dragged);
        Move(lab, _row + new Vector2(12, 0));
        Assert.Equal(Brick, lab.Host.Dragged);
    }

    [Fact]
    public void ARowIsTakenToACanvasInAnotherPanel()
    {
        using var lab = Lab();
        PickUp(lab);
        Assert.Empty(_asked);
        Move(lab, _canvas + new Vector2(30, 40));
        Assert.Equal(new PanelDrop(Brick, new Fluint.Layer.Mathematics.Vector2(30, 40)), _asked[^1]);
        Assert.Empty(_dropped);

        // The panel it came from may be switched off meanwhile, as it is while a view shows what would be placed.
        _isOff = true;
        Frames(lab);
        Move(lab, _canvas + new Vector2(50, 60));
        Button(lab, false);
        Assert.Equal(new Fluint.Layer.Mathematics.Vector2(50, 60), Assert.Single(_dropped).Position);
        Assert.Null(lab.Host.Dragged);
        Assert.All(_actions, action => Assert.Equal(RowAction.None, action)); // It was no click.

        // And the next click is one again.
        _isOff = false;
        Move(lab, _row);
        Button(lab, true);
        Button(lab, false);
        Assert.Contains(RowAction.Select, _actions);
        Assert.Single(_dropped);
    }

    // A view moves something with the same drag, so it only is in the hand once somebody wants it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatIsOfferedQuietly_IsPickedUpWhereItIsTaken(bool isWanted)
    {
        _answer = isWanted ? _answer : null;
        var (view, isHeld) = (Vector2.Zero, false);
        using var lab = new PanelLab(ui =>
        {
            ui.Canvas("from", 60, canvas => view = new Vector2(canvas.Position.X, canvas.Position.Y));
            isHeld |= ui.Offer(Brick, true); // Once it is taken the view lets go of it, and the panels are there again.
        }, ui =>
        {
            using (ui.Disabled(!isHeld)) // As the panels are while a view moves something.
            {
                ui.Canvas("view", 200, canvas => _canvas = new Vector2(canvas.Position.X, canvas.Position.Y));
                if (ui.Accept(_ => _answer) is { } dropped)
                {
                    _dropped.Add(dropped);
                }
            }
        });
        Frames(lab);
        Move(lab, view + new Vector2(20, 20));
        Button(lab, true);
        Move(lab, view + new Vector2(50, 30));
        Assert.Null(lab.Host.Dragged);
        Move(lab, _canvas + new Vector2(30, 40));
        Frames(lab);
        Assert.Equal(isWanted, lab.Host.Dragged != null);
        Assert.Equal(isWanted, isHeld);
        Button(lab, false);
        Assert.Equal(isWanted ? 1 : 0, _dropped.Count);
    }

    [Fact]
    public void LettingGoOverTheRowItselfIsNoClick()
    {
        using var lab = Lab();
        PickUp(lab);
        Button(lab, false);
        Assert.All(_actions, action => Assert.Equal(RowAction.None, action));
        Assert.Null(lab.Host.Dragged);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatIsRefusedOrNotWantedIsNotDropped(bool isRefused)
    {
        _answer = isRefused ? new DropAnswer("Nothing can place this yet", true) : null;
        using var lab = Lab();
        PickUp(lab);
        Move(lab, _canvas + new Vector2(30, 40));
        Button(lab, false);
        Assert.NotEmpty(_asked);
        Assert.Empty(_dropped);
        Assert.Null(lab.Host.Dragged);

        var refusal = lab.Ask("panel-drop", new { panel = "test.first", control = "brick", to_panel = "test.second", to_control = "view" });
        Assert.Equal(CommandStatus.Failure, refusal.Status);
        Assert.Contains(isRefused ? "Nothing can place this yet" : "does not take \"brick.png\"", refusal.Message);
    }

    [Fact]
    public void EscPutsItBack_AndTheMouseCanBeLetGoAnywhere()
    {
        using var lab = Lab();
        PickUp(lab);
        Move(lab, _canvas + new Vector2(30, 40));
        ImGui.GetIO().AddKeyEvent(ImGuiKey.Escape, true);
        Frames(lab);
        ImGui.GetIO().AddKeyEvent(ImGuiKey.Escape, false);
        Assert.Null(lab.Host.Dragged);
        var count = _asked.Count;
        Move(lab, _canvas + new Vector2(60, 40));
        Move(lab, _row);
        Assert.Null(lab.Host.Dragged); // Not picked up again by the same press.
        Button(lab, false);
        Assert.Equal(count, _asked.Count);
        Assert.Empty(_dropped);
        Assert.All(_actions, action => Assert.Equal(RowAction.None, action));
    }

    [Fact]
    public void AnAgentDoesTheSameWithACommand()
    {
        using var lab = Lab();
        Assert.Contains("\"offers\":\"file textures/brick.png\"", PanelLab.Json(lab.Ask("panel-read", new { panel = "test.first" })));
        Assert.Contains("\"takes_drops\":true", PanelLab.Json(lab.Ask("panel-read", new { panel = "test.second" })));

        var answer = lab.Ask("panel-drop", new { panel = "test.first", control = "brick", to_panel = "test.second", to_control = "view", x = 7, y = 9.5 });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        Assert.Equal(new PanelDrop(Brick, new Fluint.Layer.Mathematics.Vector2(7, 9.5f)), Assert.Single(_dropped));
        lab.Ask("panel-drop", new { panel = "test.first", control = "brick", to_panel = "test.second", to_control = "view" });
        Assert.Null(_dropped[^1].Position);
        Assert.All(_actions, action => Assert.Equal(RowAction.None, action));

        Assert.Contains("both", lab.Ask("panel-drop", new { panel = "test.first", control = "brick", to_panel = "test.second", to_control = "view", x = 7 }).Message);
        Assert.Contains("nothing to pick up", lab.Ask("panel-drop", new { panel = "test.second", control = "view", to_control = "view" }).Message);
        Assert.Contains("Nothing can be dropped", lab.Ask("panel-drop", new { panel = "test.first", control = "brick", to_control = "brick" }).Message);
        Assert.Contains("no control \"no\"", lab.Ask("panel-drop", new { panel = "test.first", control = "no", to_control = "brick" }).Message);
        Assert.Contains("no control \"no\"", lab.Ask("panel-drop", new { panel = "test.first", control = "brick", to_control = "no" }).Message);
        _isOff = true;
        Assert.Contains("disabled", lab.Ask("panel-drop", new { panel = "test.first", control = "brick", to_panel = "test.second", to_control = "view" }).Message);
        Assert.Equal(2, _dropped.Count);
    }

    [Fact]
    public void WhatIsForAPersonIsNotForAnAgentOnEitherEnd()
    {
        var count = 0;
        using var lab = new PanelLab(ui =>
        {
            using (ui.PersonOnly())
            {
                ui.Row("mine", "Mine");
                ui.Offer(Brick);
                count += ui.Accept(_ => new DropAnswer("Yes")) == null ? 0 : 1;
            }

            ui.Row("free", "Free");
            ui.Offer(Brick);
            count += ui.Accept(_ => new DropAnswer("Yes")) == null ? 0 : 1;
        });
        Assert.Contains("Only the person", lab.Ask("panel-drop", new { panel = "test.first", control = "mine", to_control = "free" }).Message);
        Assert.Contains("Only the person", lab.Ask("panel-drop", new { panel = "test.first", control = "free", to_control = "mine" }).Message);
        Assert.Equal(0, count);
        Assert.Equal(CommandStatus.Success, lab.Ask("panel-drop", new { panel = "test.first", control = "free", to_control = "free" }).Status);
        Assert.Equal(1, count);
    }

    [Fact]
    public void ARowIsAskedBeforeTheListAroundIt()
    {
        var (onRow, onList) = (0, 0);
        DropAnswer? answer = new("Into the folder");
        using var lab = new PanelLab(ui =>
        {
            using (ui.Columns(1, 2))
            {
                ui.List("folders", 2, i =>
                {
                    ui.Row($"folder.{i}", $"Folder {i}");
                    ui.Offer(Brick);
                });
                ui.List("files", 3, i =>
                {
                    ui.Row($"file.{i}", $"File {i}");
                    onRow += ui.Accept(_ => i == 1 ? answer : null) == null ? 0 : 1;
                });
                onList += ui.Accept(_ => new DropAnswer("Here")) == null ? 0 : 1;
            }
        });
        Drag(new Vector2(20, 9), new Vector2(200, 27));
        Assert.Equal((1, 0), (onRow, onList));
        Drag(new Vector2(20, 9), new Vector2(200, 9)); // This row does not want it.
        Assert.Equal((1, 1), (onRow, onList));
        Drag(new Vector2(20, 9), new Vector2(200, 300));
        Assert.Equal((1, 2), (onRow, onList));
        answer = new DropAnswer("It is there already", true);
        Drag(new Vector2(20, 9), new Vector2(200, 27)); // Refused, so it does not fall through to the list.
        Assert.Equal((1, 2), (onRow, onList));

        void Drag(Vector2 from, Vector2 to)
        {
            var io = ImGui.GetIO();
            foreach (var step in new Action[]
                     {
                         () => io.AddMousePosEvent(PanelLab.Origin.X + from.X, PanelLab.Origin.Y + from.Y), () => io.AddMouseButtonEvent(0, true),
                         () => io.AddMousePosEvent(PanelLab.Origin.X + to.X, PanelLab.Origin.Y + to.Y), () => io.AddMouseButtonEvent(0, false)
                     })
            {
                step();
                lab.Frame("test.first");
                lab.Frame("test.first");
            }
        }
    }

    [Fact]
    public void OfferAndAcceptFollowAControlThatCanDoIt()
    {
        using var lab = new PanelLab(ui =>
        {
            var on = true;
            ui.Checkbox("on", ref on);
            ui.Offer(Brick);
        }, ui =>
        {
            ui.Heading("None");
            ui.Accept(_ => null);
        });
        Assert.Contains("does not follow", lab.Host.Read("test.first").Panel.Problem);
        Assert.Contains("does not follow", lab.Host.Read("test.second").Panel.Problem);
    }

    [Fact]
    public void AListOfTilesAsksOnlyForThoseThatCanBeSeen()
    {
        var asked = new List<int>();
        var clicked = -1;
        using var lab = new PanelLab(ui => ui.List("all", 5000, i =>
        {
            asked.Add(i);
            if (ui.Row($"tile.{i}", $"a rather long name of a file {i}.png", look: new RowLook(new PanelIcon("file", []))) == RowAction.Select)
            {
                clicked = i;
            }
        }, tile: 80));
        lab.Frame("test.first");
        asked.Clear();
        lab.Frame("test.first");
        Assert.Equal(0, asked[0]);
        Assert.InRange(asked.Count, 15, 60);
        lab.Click(PanelLab.Origin + new Vector2(100, 100)); // The second of the second line: three are side by side.
        Assert.Equal(4, clicked);
        Assert.Equal(5001, lab.Host.Read("test.first").Controls.Count);
    }

    [Fact]
    public void ALineTakesWhatFitsAndGoesOn()
    {
        var places = new List<Vector2>();
        var text = "";
        using var lab = new PanelLab(ui =>
        {
            places.Clear();
            using (ui.Line())
            {
                foreach (var name in new[] { "one", "two", "three", "four" })
                {
                    ui.Button(name, $"Press {name}");
                    var min = ImGui.GetItemRectMin();
                    places.Add(min);
                }

                ui.TextField("search", ref text, "");
                places.Add(ImGui.GetItemRectMin());
            }

            ui.Button("after", "After");
            places.Add(ImGui.GetItemRectMin());
        });
        lab.Frame("test.first");
        lab.Frame("test.first");
        Assert.Equal(places[0].Y, places[1].Y);
        Assert.Equal(places[0].Y, places[2].Y);
        Assert.True(places[3].Y > places[0].Y && places[3].X == places[0].X, string.Join(' ', places));
        Assert.Equal(places[3].Y, places[4].Y);
        Assert.True(places[5].Y > places[4].Y && places[5].X == places[0].X);
    }

    [Fact]
    public void AFieldCanBeGivenTheKeyboard()
    {
        var (name, had, focus, done) = ("door", false, true, 0);
        using var lab = new PanelLab(ui =>
        {
            done += ui.TextField("name", ref name, focus: focus) ? 1 : 0;
            (had, focus) = (ui.HasKeyboard, false);
        });
        for (var i = 0; i < 4; i++)
        {
            lab.Frame("test.first");
        }

        Assert.True(had);
        // All of it is selected, so typing replaces it.
        ImGui.GetIO().AddInputCharactersUTF8("gate");
        lab.Frame("test.first");
        ImGui.GetIO().AddKeyEvent(ImGuiKey.Enter, true);
        lab.Frame("test.first");
        lab.Frame("test.first");
        Assert.Equal(("gate", 1, false), (name, done, had));
    }
}
