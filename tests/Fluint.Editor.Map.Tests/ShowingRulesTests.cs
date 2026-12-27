//
// ShowingRulesTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.Finding;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Showings;
using Fluint.Layer.UI.Panels;
using Fluint.Showings;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>What holds for every showing: the level of the person is theirs, they can stop at any moment, and questions find their answer.</summary>
[Collection("ImGui")]
public sealed class ShowingRulesTests : IDisposable
{
    private const string Own = """
                               {"title":"Make a step","answer":"Draw it.","stage":{"operations":{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1]}},
                                "steps":[{"says":"Click it.","at":[0.5,1,0.5],"hand":"click"}]}
                               """;

    private readonly ShowingLab _lab = new();

    private Player Player => _lab.Player;

    private LevelDocument Mine => _lab.Workspace.Current!;

    public void Dispose()
    {
        KeyNames.Learn(_ => null);
        _lab.Dispose();
    }

    private void Play(string id = "map.door", int frames = 60)
    {
        _lab.Frame(3);
        Player.Play(Player.All.Single(showing => showing.Id == id));
        _lab.Frame(frames);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(40)]
    [InlineData(90)]
    [InlineData(150)]
    [InlineData(120)]
    public void AKeyOfThePersonEndsItAtAnyMoment_AndDoesNothingElse(int frames)
    {
        _lab.Map.Editor.ExecuteJson(_lab.Map.Session, """{"op":"create_box","name":"crate","min":[0,0,0],"max":[1,1,1]}""");
        var (revision, id) = (Mine.Revision, Mine.IdOf(Mine.FindByName("crate").Single()));
        _lab.Map.Session.Selection = LevelSelection.Of(id);
        _lab.Workspace.Map.Tool = "brush";
        Play(frames: frames);
        Assert.Equal(ShowingPhase.Playing, Player.Now?.Phase);
        Assert.NotSame(Mine, _lab.Map.Document);
        Assert.True(_lab.Script.IsAgentPlaying);

        Assert.False(_lab.Script.TryRelease());
        Assert.Null(Player.Now);
        // The key that ended it is still down. Until it is up nobody hears of it.
        Assert.Empty(_lab.Script.Current!.Keys);
        Assert.Empty(_lab.Script.Current.Buttons);
        Assert.False(_lab.Script.TryRelease());
        _lab.Frame(20);
        Assert.Null(_lab.Script.Current);
        Assert.True(_lab.Script.TryRelease());

        Assert.Same(Mine, _lab.Map.Document);
        Assert.Equal((revision, "brush"), (Mine.Revision, _lab.Workspace.Map.Tool));
        Assert.Equal(id, Assert.Single(_lab.Map.Session.Selection.Objects));
        Assert.Null(_lab.Map.Session.History.Transaction);
    }

    [Fact]
    public void OthersGoOnInTheLevelOfThePerson()
    {
        Play();
        var answer = _lab.Lab.Ask("level-edit", new { operations = Json("""{"op":"create_box","name":"by-agent","min":[0,0,0],"max":[1,1,1]}""") });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        Assert.Single(Mine.FindByName("by-agent"));
        Assert.Empty(_lab.Map.Document.FindByName("by-agent"));
        Player.End();
        _lab.Frame(3);
        Assert.Single(_lab.Map.Document.FindByName("by-agent"));
    }

    [Theory]
    [InlineData("usual", "Q B", "Enter", new[] { Key.Q, Key.B, Key.Minus, Key.D1, Key.Enter })]
    [InlineData("other letters", "W T", "P", new[] { Key.W, Key.T, Key.Minus, Key.D1, Key.P })]
    [InlineData("another keyboard", "A B", "Enter", new[] { Key.Q, Key.B, Key.Minus, Key.D1, Key.Enter })]
    [InlineData("no wheel", "U", "Enter", new[] { Key.U, Key.Minus, Key.D1, Key.Enter })]
    public void ItShowsAndPressesTheKeysOfThePerson(string keys, string first, string last, Key[] pressed)
    {
        using var lab = new ShowingLab(keys switch
        {
            "usual" or "another keyboard" => [],
            "other letters" => [Bound(MapKeys.Wheel, Key.W), Bound("wheel.create_box", Key.T), Bound(MapKeys.Build, Key.P)],
            _ => [Bound(MapKeys.Wheel), Bound(MapKeys.ToolAction("block"), Key.U)]
        });
        lab.Frame(3);
        var door = lab.Player.All.Single(showing => showing.Id == "map.door");
        // What is printed on a key says nothing about its place: both are Q in the code.
        KeyNames.Learn(key => keys == "another keyboard" && key == Key.Q ? "a" : null);
        lab.Player.Play(door);
        var stage = lab.Workspace.Map.Stage!;
        lab.Watch();
        Assert.Equal([first, "Drag", "-1", last], door.Steps.Select(step => lab.Shown[step.Says]));
        Assert.Equal(pressed, lab.Pressed);
        // They were the right ones: the door is there. And the person is told the same.
        Assert.True(stage.TryGetSolid(stage.FindByName("wall").Single(), out var wall));
        Assert.Equal(5 * 3 * 0.25 - 1 * 2.25 * 0.25, wall.SignedVolume(), 1e-3);
        Assert.Equal(first, string.Join(' ', lab.Player.TurnKeys));

        static Binding Bound(string action, params Key[] keys)
        {
            return new Binding { Tag = action, MainCombination = keys, SecondaryCombination = [] };
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AskedFromTheStartScreenItPlays_AndTheStartScreenIsThereAgain(bool isStopped)
    {
        _lab.Frame(3);
        var (start, map) = (_lab.Lab.Window.Start, _lab.Workspace.Map);
        start.Show();
        _lab.Frame(3);
        Assert.True(start.IsOpen);
        var mine = (Mine, Mine.Revision);
        // There is nothing of the person to begin with.
        Assert.Equal(["show"], Find("how do I cut a door into a wall?")[0].Ways.Select(way => way.Id));

        Player.Play(Player.All.Single(showing => showing.Id == "map.door"));
        _lab.Frame(30);
        Assert.False(start.IsOpen);
        Assert.False(_lab.Lab.Packet.GetSingleton<IPanelOverlays>().HasKeyboard);
        if (isStopped)
        {
            Assert.False(_lab.Script.TryRelease());
        }
        else
        {
            _lab.Watch();
            Assert.Equal(ShowingPhase.Turn, Player.Now?.Phase);
            Assert.False(start.IsOpen);
            Assert.Contains("| Back", _lab.Text("showings.line"));
            Assert.DoesNotContain("my level", _lab.Text("showings.line"));
            Player.End();
        }

        _lab.Frame(30);
        Assert.True(start.IsOpen);
        Assert.Equal((null, mine), (map.Stage, (Mine, Mine.Revision)));
    }

    [Fact]
    public void ALevelThatIsOpenedMeanwhileEndsIt_AndTheStartScreenStaysAway()
    {
        _lab.Frame(3);
        _lab.Lab.Window.Start.Show();
        Play();
        var next = _lab.Map.Documents.Create();
        _lab.Workspace.Documents.Add(next);
        _lab.Workspace.Current = next;
        _lab.Frame(5);
        Assert.Equal((null, false), (Player.Now, _lab.Lab.Window.Start.IsOpen));
        Assert.Same(next, _lab.Map.Document);
    }

    [Fact]
    public void WhileNothingIsShownItCostsNothing()
    {
        _lab.Frame(3);
        IPanelOverlay[] mine = [.. _lab.Lab.Packet.GetInstances().OfType<IPanelOverlay>().Where(overlay => overlay is Line or Marks)];
        Assert.Equal(2, mine.Length);
        Assert.Equal(0, Measured.Bytes(() =>
        {
            foreach (var overlay in mine)
            {
                Assert.False(overlay.IsOpen);
            }
        }));
    }

    [Fact]
    public void ItEndsWhenAnotherLevelIsOpened()
    {
        Play();
        var next = _lab.Map.Documents.Create();
        _lab.Workspace.Documents.Add(next);
        _lab.Workspace.Current = next;
        _lab.Frame(3);
        Assert.Null(Player.Now);
        Assert.Same(next, _lab.Map.Document);
    }

    [Fact]
    public void NothingIsShownInTheMiddleOfSomething()
    {
        _lab.Frame(3);
        _lab.Map.Editor.Begin(_lab.Map.Session, "drag");
        Assert.NotNull(Player.WhyNot());
        Assert.Throws<LevelEditException>(() => Player.Play(Player.All[0]));
        Assert.Null(_lab.Workspace.Map.Stage);
        _lab.Map.Editor.Rollback(_lab.Map.Session);
        Assert.Null(Player.WhyNot());
    }

    [Theory]
    [InlineData("how do I cut a door into a wall?", "map.door")]
    [InlineData("how can i make a hole in the wall", "map.door")]
    [InlineData("windows?", "map.door")]
    [InlineData("How do I round the corners of my table?", "map.round")]
    [InlineData("bevel an edge?", "map.round")]
    [InlineData("how to repeat something along a line", "map.row")]
    [InlineData("how do I make many copies in a circle?", "map.circle")]
    [InlineData("can I mirror this?", "map.mirror")]
    [InlineData("how do i join two blocks", "map.combine")]
    [InlineData("how do I extrude a face?", "map.pull")]
    [InlineData("how do I type an exact width?", "map.size")]
    [InlineData("how do I align two things?", "map.line_up")]
    [InlineData("how do I paint this?", "map.material")]
    [InlineData("how do I edit only one block?", "map.inside")]
    [InlineData("how do I make a linked prefab?", "map.prefab")]
    [InlineData("how can I look from above?", "map.top")]
    [InlineData("how do I see inside the house?", "map.cut_open")]
    [InlineData("how do I select all lamps?", "map.many")]
    [InlineData("how do I build a house?", "build.house")]
    [InlineData("where can I learn this?", "build.house")]
    public void AQuestionFindsItsAnswerFirst(string question, string id)
    {
        var found = Find(question);
        Assert.Equal(id, found.FirstOrDefault()?.Id);
        Assert.True(found[0].Score > 60, $"{found[0].Score}");
        Assert.NotEmpty(found[0].Answer!);
    }

    [Theory]
    [InlineData("how do I bake bread?")]
    [InlineData("how do I")]
    [InlineData("crate")]
    [InlineData("what is the weather today?")]
    public void WhatNobodyCanShowFindsNothing(string question)
    {
        Assert.Empty(Find(question));
    }

    [Fact]
    public void InTheSearchEnterShowsIt()
    {
        _lab.Frame(3);
        _lab.Lab.Packet.GetSingleton<IPanelOverlays>().Toggle(IPanelOverlays.Commander);
        _lab.Frame(3);
        ImGuiNET.ImGui.GetIO().AddInputCharactersUTF8("how do I mirror this?");
        var finder = _lab.Lab.Packet.GetSingleton<IFinder>();
        Patient.Until(() => finder.Find("how do I mirror this?").IsDone, () => _lab.Frame(), what: "the question is searched");
        _lab.Frame(3);

        _lab.Lab.Press(Key.Enter, ImGuiNET.ImGuiKey.Enter);
        _lab.Frame(2);
        Assert.Equal(("map.mirror", ShowingPhase.Playing), (Player.Now?.Showing.Id, Player.Now?.Phase));
    }

    [Fact]
    public void JustDoItBeginsInTheLevelOfThePerson_AndIsOnlyOfferedWhenThatIsPossible()
    {
        _lab.Frame(3);
        var mirror = Player.All.Single(showing => showing.Id == "map.mirror");
        Assert.False(Player.CanBegin(mirror));
        Assert.Equal(["show"], Find("how do I mirror this?")[0].Ways.Select(way => way.Id));
        _lab.Map.Editor.ExecuteJson(_lab.Map.Session, """{"op":"create_box","name":"crate","min":[1,0,0],"max":[2,1,1]}""");
        _lab.Map.Session.Selection = LevelSelection.Of(Mine.IdOf(Mine.FindByName("crate").Single()));
        _lab.Frame(3);
        Assert.Equal(["show", "begin"], Find("how do I mirror this?")[0].Ways.Select(way => way.Id));
        Player.Begin(mirror);
        _lab.Frame(3);
        Assert.Equal(("repeat", null), (_lab.Workspace.Map.Tool, _lab.Workspace.Map.Stage));
        Assert.Contains(mirror.Then!, _lab.Text("showings.line"));
    }

    [Fact]
    public void AnAgentCanOfferOneOfItsOwn_AndThePersonDecides()
    {
        _lab.Frame(3);
        var answer = _lab.Lab.Ask("show", new { showing = Json(Own) });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        _lab.Frame(5);
        Assert.Equal((ShowingPhase.Offered, null), (Player.Now?.Phase, _lab.Workspace.Map.Stage));
        Assert.Contains("claude can show you: Make a step", _lab.Text("showings.line"));

        // It cannot say yes itself, neither with a click nor in the search.
        Assert.NotEqual(CommandStatus.Success, _lab.Lab.Ask("panel-press", new { panel = "showings.line", control = "yes" }).Status);
        var source = _lab.Lab.Packet.GetInstances().OfType<HowSource>().Single();
        var outcome = source.Choose(Find("how do I mirror this?")[0], new FoundChoice(CommandCaller.Agent("claude", "1"), new Dictionary<string, string>()) { Way = "show" });
        Assert.True(outcome.Result.IsProblem);
        Assert.Equal(ShowingPhase.Offered, Player.Now?.Phase);

        Player.Accept();
        _lab.Watch();
        Assert.Equal(ShowingPhase.Turn, Player.Now?.Phase);
        Assert.Equal("claude", Player.Name);
    }

    [Fact]
    public void TheOneInTheArticlePlays()
    {
        var article = File.ReadAllText(Path.Combine(Root(), "docs/articles/show-me-how.md"));
        var sample = article.Split("```json\n")[1].Split("```")[0];
        _lab.Frame(3);
        var answer = _lab.Lab.Ask("show", new { showing = Json(sample) });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        Player.Accept();
        var stage = _lab.Workspace.Map.Stage!;
        _lab.Watch();
        Assert.Contains(stage.Objects(), entity => Math.Abs(stage.BoundsOf(entity)!.Value.Size.Y - 0.2f) < 1e-3);
        Assert.Equal(ShowingPhase.Turn, Player.Now?.Phase);
    }

    [Theory]
    [InlineData("""{"title":"a","answer":"b","steps":[]}""", "at least one step")]
    [InlineData("""{"title":"a","answer":"b","steps":[{"says":"c","presses":"Ctrl+S"}]}""", "Ctrl+S")]
    [InlineData("""{"title":"a","answer":"b","steps":[{"says":"c","presses":"X"}]}""", "\"X\"")]
    [InlineData("""{"title":"a","answer":"b","steps":[{"says":"c","hand":"click"}]}""", "where")]
    [InlineData("""{"title":"a","answer":"b","stage":{"operations":[{"op":"nothing"}]},"steps":[{"says":"c"}]}""", "example")]
    [InlineData("""{"title":"a","answer":"b","keys":"Q","steps":[{"says":"c"}]}""", "keys")]
    public void WhatIsWrongWithOneIsSaidAtOnce(string showing, string says)
    {
        _lab.Frame(3);
        var answer = _lab.Lab.Ask("show", new { showing = Json(showing) });
        Assert.NotEqual(CommandStatus.Success, answer.Status);
        Assert.Contains(says, answer.Message);
        Assert.Null(Player.Now);
    }

    [Theory]
    [InlineData("save")]
    [InlineData("map.file.new")]
    [InlineData("no.such.thing")]
    public void AFileOfThePersonIsNeverPartOfOne(string does)
    {
        _lab.Frame(3);
        Player.Play(new Showing("x", "a", "b", [new ShowingStep("c") { At = Vector3.Zero, Does = does }]));
        for (var i = 0; i < 300 && Player.Now != null; i++)
        {
            _lab.Frame();
        }

        Assert.Null(Player.Now);
        Assert.NotNull(Player.Problem);
        Assert.Same(Mine, _lab.Workspace.Current);
        Assert.Contains(Player.Problem, _lab.Text("showings.line"));
    }

    private static string Root()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Fluint.sln")))
        {
            folder = Path.GetDirectoryName(folder)!;
        }

        return folder;
    }

    private static System.Text.Json.JsonElement Json(string text)
    {
        return System.Text.Json.JsonDocument.Parse(text).RootElement;
    }

    private IReadOnlyList<Found> Find(string words)
    {
        return _lab.Lab.Packet.GetInstances().OfType<HowSource>().Single().Look()(new FindRequest(new FindWords(words), 5, []));
    }
}
