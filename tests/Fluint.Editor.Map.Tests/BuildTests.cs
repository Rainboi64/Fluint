//
// BuildTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Start;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Showings;
using Fluint.Showings;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Editor.Map.Tests;

/// <summary>A showing that the person builds in their own level: the small house, from the start screen to the last step.</summary>
[Collection("ImGui")]
public sealed class BuildTests : IDisposable
{
    private readonly string _copies = Directory.CreateTempSubdirectory("fluint-builds-").FullName;
    private readonly ShowingLab _lab = new();
    private readonly ITestOutputHelper _output;

    public BuildTests(ITestOutputHelper output)
    {
        _output = output;
        ((FolderDoor)_lab.Lab.Window.Start.Door).Copies = _copies;
    }

    private Player Player => _lab.Player;

    private LevelDocument Level => _lab.Workspace.Current!;

    private int Step => Player.Now is { Phase: ShowingPhase.Building } now ? now.Step : Player.Now?.Phase == ShowingPhase.Done ? 7 : -1;

    public void Dispose()
    {
        _lab.Dispose();
        Directory.Delete(_copies, true);
    }

    private void Begin()
    {
        _lab.Lab.Window.Start.Show();
        _lab.Frame(3);
        _lab.PressIn("start", "build.house");
        _lab.Frame(8);
        Assert.Equal((0, "levels/small-house.level"), (Step, Level.Path));
    }

    private void DoIt()
    {
        var step = Step;
        Player.DoIt();
        Rest();
        _output.WriteLine($"{step}: {string.Join(", ", _lab.Map.Session.History.Undo.Select(one => one.Label))}  {_lab.Text("showings.line")}");
        Assert.True(Step > step, $"Step {step} was done, and nobody noticed: {_lab.Text("showings.line")} {_lab.Map.Message}");
    }

    private IReadOnlyList<string> Problems()
    {
        var problems = new LevelProblems(Level);
        problems.Notice([.. Level.Objects().Select(Level.IdOf)]);
        while (_lab.Lab.Packet.GetSingleton<ILevelChecker>().Look(problems))
        {
        }

        return [.. problems.Findings.Select(finding => finding.Message)];
    }

    private void Rest()
    {
        for (var i = 0; Player.Hand != null; i++)
        {
            Assert.True(i < 6000, "It goes on and on.");
            _lab.Frame();
        }

        _lab.Frame(3);
        Assert.Null(Player.Problem);
    }

    private void Edit(string operations)
    {
        var answer = _lab.Lab.Ask("level-edit", new { operations = System.Text.Json.JsonDocument.Parse(operations).RootElement });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        _lab.Frame(4);
    }

    [Fact]
    public void TheHandBuildsAllOfIt()
    {
        Begin();
        for (var i = 0; i < 7; i++)
        {
            Assert.Equal(i, Step);
            DoIt();
            // Neither in the middle nor in the end is there anything that somebody new would wonder about.
            Assert.Empty(Problems());
        }

        Assert.Equal(ShowingPhase.Done, Player.Now?.Phase);
        Assert.Equal(ViewLooks.Materials, _lab.Workspace.Map.LookOf(_lab.Workspace.Map.ActiveView));
        Assert.Contains("Keep building", _lab.Text("showings.line"));
        Edit("""{"op":"create_box","name":"through the wall","min":[2,0.5,1],"max":[3,1,4]}""");
        Assert.NotEmpty(Problems()); // They are really looked for.
    }

    /// <summary>None of these does what the sentence says: walls one by one, other sizes, other places, other tools, one block with a hole in it.</summary>
    public static TheoryData<string, string[]> OtherWays => new()
    {
        {
            "four walls and holes",
            [
                """{"op":"create_box","name":"slab","min":[-6,0,-4],"max":[2,1,4]}""",
                """
                [{"op":"create_box","name":"n","min":[-5,1,-3],"max":[1,4,-2.75]},{"op":"create_box","name":"s","min":[-5,1,2.75],"max":[1,4,3]},
                 {"op":"create_box","name":"w","min":[-5,1,-2.75],"max":[-4.75,4,2.75]},{"op":"create_box","name":"e","min":[0.75,1,-2.75],"max":[1,4,2.75]}]
                """,
                """{"op":"set_material","objects":["n","s","w","e"],"material":"brick"}""",
                """{"op":"subtract","objects":["w"],"min":[-5.1,1,-0.5],"max":[-4.6,3.5,0.75]}""",
                """[{"op":"subtract","objects":["n"],"min":[-4,2,-3.1],"max":[-3,3,-2.6]},{"op":"subtract","objects":["e"],"min":[0.6,2,-1],"max":[1.1,3,1]}]""",
                """{"op":"create_box","name":"lid","min":[-5.5,4,-3.5],"max":[1.5,4.25,3.5],"material":"planks"}"""
            ]
        },
        {
            "one block that is cut out",
            [
                """{"op":"create_cylinder","name":"disc","min":[-4,0,-4],"max":[4,0.5,4]}""",
                """[{"op":"create_box","name":"all","min":[-2.5,0.5,-2.5],"max":[2.5,3.5,2.5]},{"op":"subtract","objects":["all"],"min":[-2.25,0.75,-2.25],"max":[2.25,4,2.25]}]""",
                """{"op":"set_material","objects":["all"],"material":"planks"}""",
                """{"op":"subtract","objects":["all"],"min":[-0.5,0.75,2],"max":[0.5,2.75,3]}""",
                """[{"op":"subtract","objects":["all"],"min":[-1,1.75,-3],"max":[0,2.75,-2]},{"op":"subtract","objects":["all"],"min":[-3,1.75,-1],"max":[-2,2.75,0]}]""",
                """{"op":"create_wedge","name":"shed","min":[-3,3.5,-3],"max":[3,4.5,3],"material":"planks"}"""
            ]
        },
        {
            "a round tower",
            [
                """{"op":"create_box","name":"base","min":[-3,0,-3],"max":[3,0.25,3]}""",
                """[{"op":"create_cylinder","name":"tower","min":[-2.5,0.25,-2.5],"max":[2.5,4.25,2.5],"sides":24},{"op":"subtract","objects":["tower"],"points":[[-2.25,4.25,-2.25],[-2.25,4.25,2.25],[2.25,4.25,2.25],[2.25,4.25,-2.25]],"by":[0,-3.75,0],"corners":24}]""",
                """{"op":"set_material","objects":["tower"],"material":"brick"}""",
                """{"op":"subtract","objects":["tower"],"min":[-0.5,0.5,2],"max":[0.5,2.5,3]}""",
                """[{"op":"subtract","objects":["tower"],"min":[-0.4,2,-3],"max":[0.4,3,-2]},{"op":"subtract","objects":["tower"],"min":[2,2,-0.4],"max":[3,3,0.4]}]""",
                """{"op":"create_cylinder","name":"hat","min":[-3,4.25,-3],"max":[3,4.5,3],"material":"roof tiles"}"""
            ]
        }
    };

    [Theory]
    [MemberData(nameof(OtherWays))]
    public void EachStepIsNoticedHoweverItWasDone(string way, string[] operations)
    {
        _output.WriteLine(way);
        Begin();
        for (var i = 0; i < operations.Length; i++)
        {
            Assert.Equal(i, Step);
            Edit(operations[i]);
            Assert.Equal(i + 1, Step);
        }

        var answer = _lab.Lab.Ask("map-look", new { look = ViewLooks.Materials });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        _lab.Frame(3);
        Assert.Equal(ShowingPhase.Done, Player.Now?.Phase);
    }

    [Theory]
    [MemberData(nameof(OtherWays))]
    public void TheHandGoesOnWithWhateverIsThere(string way, string[] operations)
    {
        if (way == "a round tower")
        {
            return; // Doors need a flat wall. There one cuts with the block tool.
        }

        _output.WriteLine(way);
        Begin();
        Edit(operations[0]);
        Edit(operations[1]);
        while (Player.Now?.Phase == ShowingPhase.Building)
        {
            DoIt();
        }

        Assert.Equal(ShowingPhase.Done, Player.Now?.Phase);
    }

    [Fact]
    public void AllAtOnceIsFineToo_AndWhatIsDoneAlreadyIsSkipped()
    {
        Begin();
        Edit("""
             [{"op":"create_room","name":"house","min":[-3,0,-2.5],"max":[3,3,2.5],"material":"brick"},{"op":"create_window","wall":"house.south","at":[1,1,2.5]},
              {"op":"create_window","wall":"house.north","at":[1,1,-2.5]},{"op":"create_gable_roof","over":"house"}]
             """);
        Assert.Equal(3, Step);
        Edit("""{"op":"create_door","wall":"house.south","at":[-1.5,1,2.5]}""");
        Assert.Equal(6, Step);
    }

    [Fact]
    public void UndoGoesBackAStep_AndRedoForward()
    {
        Begin();
        DoIt();
        DoIt();
        DoIt();
        Assert.Equal(3, Step);
        Undo();
        Assert.Equal(2, Step);
        Undo();
        Undo();
        Assert.Equal(0, Step);
        _lab.Map.Editor.Redo(_lab.Map.Session);
        _lab.Frame(3);
        Assert.Equal(1, Step);
        Edit("""{"op":"delete","objects":["box-1"]}""");
        Assert.Equal(0, Step);

        void Undo()
        {
            _lab.Map.Editor.Undo(_lab.Map.Session);
            _lab.Frame(3);
        }
    }

    [Fact]
    public void AStepThatIsDoneStaysDone()
    {
        Begin();
        Edit("""{"op":"create_box","name":"slab","min":[-4,0,-3],"max":[4,0.25,3]}""");
        Edit("""{"op":"create_room","name":"r","min":[-3,0.25,-2],"max":[3,3,2],"material":"brick"}""");
        Edit("""{"op":"subtract","objects":["r.south"],"min":[-1,0.25,1],"max":[0,2.5,3]}""");
        Assert.Equal(4, Step);
        // Something in the door, more on the floor, another tool: nothing of that takes anything back.
        Edit("""[{"op":"create_box","name":"leaf","min":[-1,0.45,1.8],"max":[0,2.5,2]},{"op":"create_box","name":"table","min":[1,0.45,0],"max":[2,1.25,1]}]""");
        _lab.Workspace.Map.Tool = "brush";
        _lab.Frame(5);
        Assert.Equal(4, Step);
        DoIt();
        Assert.Equal(5, Step);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void OneCanLeaveInEveryStep_AndWhatWasBuiltStays(int steps)
    {
        Begin();
        for (var i = 0; i < steps; i++)
        {
            DoIt();
        }

        var (level, revision) = (Level, Level.Revision);
        Assert.Contains(steps == 7 ? "Keep building" : "Leave", _lab.Text("showings.line"));
        Player.Leave();
        _lab.Frame(5);
        Assert.Null(Player.Now);
        Assert.False(_lab.Workspace.Map.IsGuided);
        Assert.Equal((level, revision, null), (Level, Level.Revision, _lab.Workspace.Map.Stage));
        // It is an ordinary level of theirs, and nothing comes back by itself.
        Assert.True(_lab.Lab.Window.Files.Save());
        Edit("""{"op":"create_box","min":[-9,0,-9],"max":[-5,1,-5]}""");
        Assert.Null(Player.Now);
        Assert.False(_lab.Lab.Window.Start.IsOpen);
    }

    [Fact]
    public void ShowMeChangesNothing()
    {
        Begin();
        for (var i = 0; i < 7; i++)
        {
            var (revision, look, camera) = (Level.Revision, _lab.Workspace.Map.LookOf(_lab.Workspace.Map.ActiveView), _lab.Map.Session.Cameras[_lab.Workspace.Map.ActiveView]);
            Player.ShowStep();
            _lab.Frame(5);
            Assert.NotNull(_lab.Workspace.Map.Stage);
            Rest();
            Assert.Equal((i, revision, look, camera, null),
                (Step, Level.Revision, _lab.Workspace.Map.LookOf(_lab.Workspace.Map.ActiveView), _lab.Map.Session.Cameras[_lab.Workspace.Map.ActiveView], _lab.Workspace.Map.Stage));
            DoIt();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AKeyStopsTheHand_AndTheBuildGoesOn(bool isShown)
    {
        Begin();
        DoIt();
        (isShown ? (Action)Player.ShowStep : Player.DoIt)();
        _lab.Frame(90);
        Assert.NotNull(Player.Hand);
        Assert.False(_lab.Script.TryRelease());
        _lab.Frame(20);
        Assert.Null(Player.Hand);
        Assert.Equal((1, null), (Step, _lab.Workspace.Map.Stage));
        DoIt();
        Assert.Equal(2, Step);
    }

    [Fact]
    public void AnotherShowingInBetweenBreaksNothing_AndNeitherDoesAnotherLevel()
    {
        Begin();
        DoIt();
        Player.Play(Player.All.Single(showing => showing.Id == "map.door"));
        _lab.Watch();
        Assert.Equal(ShowingPhase.Turn, Player.Now?.Phase);
        Player.End();
        _lab.Frame(3);
        Assert.Equal(1, Step);

        var mine = Level;
        var other = _lab.Map.Documents.Create();
        _lab.Workspace.Documents.Add(other);
        _lab.Workspace.Current = other;
        _lab.Frame(3);
        Assert.Equal((null, false), (Player.Now, _lab.Workspace.Map.IsGuided));
        _lab.Workspace.Current = mine;
        _lab.Frame(3);
        Assert.Equal(1, Step);
        DoIt();
    }

    [Fact]
    public void ItBeginsAgainInANewCopy_AlsoWhenTheOldOneIsNotSaved()
    {
        Begin();
        DoIt();
        var (first, folder) = (Level, _lab.Workspace.ProjectFolder);
        Player.Leave();
        Assert.True(_lab.Lab.Window.Files.Save());
        Begin();
        Assert.NotSame(first, Level);
        Assert.NotEqual(folder, _lab.Workspace.ProjectFolder);
    }

    [Fact]
    public void AnotherShapeFromTheWheelIsForTheNextBlock_AndLeavesTheLastOneAlone()
    {
        Begin();
        DoIt();
        DoIt();
        Assert.Equal(("block", 1), (_lab.Workspace.Map.Tool, Level.FindByName("room-1").Count));
        var ways = _lab.Lab.Panels.WheelOf(Layer.Levels.Map.MapViews.PanelOf(_lab.Workspace.Map.ActiveView)).Ways();
        ways.Select(way => way.Slice).Single(slice => slice.Id == "create_box").Run!();
        _lab.Frame(3);
        Assert.Equal(("create_box", 1), (_lab.Workspace.Map.Shape, Level.FindByName("room-1").Count));
    }

    [Fact]
    public void ADoorBelongsOnAWall()
    {
        Begin();
        DoIt();
        var revision = Level.Revision;
        var on = new Vector3(0, 0.25f, 0);
        Player.Play(new Showing("x", "a", "b", [new ShowingStep("On the floor.") { Goal = new ShowingGoal(ShowingSign.Thing) { Least = new Vector3(50) }, Parts =
        [
            new ShowingStep("Take it.") { Does = "create_door" }, new ShowingStep("Draw it.") { At = on, Hand = ShowingHand.Drag, To = on + new Vector3(1, 0, 1) }
        ] }]));
        _lab.Frame(3);
        Player.DoIt();
        Rest();
        Assert.Equal(revision, Level.Revision);
        Assert.Equal("Draw it on a wall.", _lab.Map.Message.Text);
        // The plate is guided, but what goes wrong is still said.
        Assert.Contains("Draw it on a wall.", _lab.Text("map.line"));
    }

    [Fact]
    public void WhatIsNotSavedIsAskedAboutFirst_AndNothingBeginsByItselfLater()
    {
        _lab.Frame(3);
        Edit("""{"op":"create_box","name":"mine","min":[0,0,0],"max":[1,1,1]}""");
        var mine = Level;
        Player.Play(Player.All.Single(showing => showing.Id == "build.house"));
        _lab.Frame(5);
        Assert.True(_lab.Lab.Window.IsAsking);
        Assert.Equal((mine, null), (Level, Player.Now));

        // They go on with their own instead.
        Edit("""{"op":"create_box","name":"more","min":[2,0,0],"max":[3,1,1]}""");
        Assert.Equal((mine, null), (Level, Player.Now));
        Assert.Single(mine.FindByName("mine"));
    }

    [Fact]
    public void ThePlateSaysOnlyWhatComesNext()
    {
        Begin();
        Assert.True(_lab.Workspace.Map.IsGuided);
        Assert.Equal("[Q B] Drag 0.25 Enter", Plate());
        // With something else selected those keys mean something else, so that is put away first.
        _lab.Map.Session.Selection = LevelSelection.Of(Level.IdOf(Level.FindByName("lawn").Single()));
        _lab.Frame(3);
        Assert.Equal("[Esc Q B] Drag 0.25 Enter", Plate());
        _lab.Map.Session.Selection = LevelSelection.Empty;
        _lab.Workspace.Map.Tool = "block";
        _lab.Frame(3);
        Assert.Equal("Q B [Drag] 0.25 Enter", Plate());
        DoIt();
        DoIt();
        Assert.Equal("[Esc Click] Q A T", Plate()); // With the tool in the hand a click would draw.
        _lab.Workspace.Map.Tool = "select";
        _lab.Frame(3);
        Assert.Equal("Click [Q A T]", Plate()); // The room is still selected.
        _lab.Map.Session.Selection = LevelSelection.Empty;
        _lab.Frame(3);
        Assert.Equal("[Click] Q A T", Plate());
        _lab.Map.Session.Selection = LevelSelection.Of(Level.IdOf(Level.FindByName("room-1").Single()));
        _lab.Frame(3);
        Assert.Equal("Click [Q A T]", Plate());

        // Then the room is still selected, and Q R would turn it.
        Player.DoIt();
        Rest();
        _lab.Map.Session.Selection = LevelSelection.Of(Level.IdOf(Level.FindByName("room-1").Single()));
        _lab.Frame(3);
        Assert.Equal("[Esc Q R D] Drag", Plate());

        string Plate()
        {
            var bright = Player.Keys.Where(key => key.Look == Layer.UI.Panels.KeyLook.Now).ToList();
            return string.Join(' ', Player.Keys.Select(key => $"{(key == bright[0] ? "[" : "")}{key.Name}{(ReferenceEquals(key, bright[^1]) ? "]" : "")}"));
        }
    }

    [Theory]
    [InlineData("""{"title":"a","answer":"b","steps":[{"says":"c","goal":{"sign":"thing"}},{"says":"d"}]}""", "goal")]
    [InlineData("""{"title":"a","answer":"b","steps":[{"says":"c","goal":{"sign":"cover"}}]}""", "of")]
    [InlineData("""{"title":"a","answer":"b","steps":[{"says":"c","goal":{"sign":"cover","of":"house"}}]}""", "house")]
    public void WhatIsWrongWithOneIsSaidAtOnce(string showing, string says)
    {
        _lab.Frame(3);
        var answer = _lab.Lab.Ask("show", new { showing = System.Text.Json.JsonDocument.Parse(showing).RootElement });
        Assert.NotEqual(CommandStatus.Success, answer.Status);
        Assert.Contains(says, answer.Message);
    }

    [Fact]
    public void AnAgentCanWriteOne_InTheLevelThatIsOpen()
    {
        _lab.Frame(3);
        var article = File.ReadAllText(Path.Combine(Root(), "docs/articles/show-me-how.md"));
        var sample = article.Split("```json\n")[2].Split("```")[0];
        var answer = _lab.Lab.Ask("show", new { showing = System.Text.Json.JsonDocument.Parse(sample).RootElement });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        var mine = Level;
        Player.Accept();
        _lab.Frame(5);
        while (Player.Now?.Phase == ShowingPhase.Building)
        {
            DoIt();
        }

        Assert.Equal((ShowingPhase.Done, mine), (Player.Now?.Phase, Level));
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
}
