//
// BuildTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Start;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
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
        Assert.True(Step > step, $"Step {step} was done, and nobody noticed: {_lab.Text("showings.line")}");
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
        }

        Assert.Equal(ShowingPhase.Done, Player.Now?.Phase);
        Assert.Equal(ViewLooks.Materials, _lab.Workspace.Map.LookOf(_lab.Workspace.Map.ActiveView));
        Assert.Contains("Keep building", _lab.Text("showings.line"));
    }
}
