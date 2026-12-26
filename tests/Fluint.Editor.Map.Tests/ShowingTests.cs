//
// ShowingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Showings;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Editor.Map.Tests;

/// <summary>Every showing that Fluint brings, played from beginning to end in the whole window, with the keys that are bound now.</summary>
[Collection("ImGui")]
public sealed class ShowingTests(ITestOutputHelper output) : IDisposable
{
    private readonly ShowingLab _lab = new();

    public void Dispose()
    {
        _lab.Dispose();
    }

    [Fact]
    public void ADoorIsCutIntoTheWall()
    {
        var wall = 0;
        Play("map.door", level => wall = Faces(level, "wall"), level =>
        {
            Assert.Equal(2, level.Objects().Count);
            Assert.True(Faces(level, "wall") > wall);
        });
    }

    private void Play(string id, Action<LevelDocument> before, Action<LevelDocument> after)
    {
        var mine = _lab.Workspace.Current!;
        var (revision, tool) = (mine.Revision, _lab.Workspace.Map.Tool);
        var showing = _lab.Player.All.Single(one => one.Id == id);
        _lab.Player.Play(showing);
        before(_lab.Workspace.Map.Stage!);
        var stage = _lab.Workspace.Map.Stage!;
        _lab.Watch();
        output.WriteLine(string.Join('\n', _lab.Said));
        output.WriteLine($"{string.Join(", ", stage.Sessions.SelectMany(session => session.History.Undo).Select(step => step.Label))}");
        Assert.Equal(showing.Steps.Select(step => step.Says), _lab.Said);
        after(stage);

        // The person's turn, in the example as it was, with the same keys.
        Assert.Equal(ShowingPhase.Turn, _lab.Player.Now?.Phase);
        Assert.NotSame(stage, _lab.Workspace.Map.Stage);
        stage = _lab.Workspace.Map.Stage!;
        before(stage);
        var times = _lab.TakeTurn();
        output.WriteLine($"Done in {times} parts.");
        after(stage);
        Assert.True(_lab.Player.HasTried);
        _lab.Player.End();
        _lab.Frame(3);
        Assert.Equal((mine, revision, tool), (_lab.Map.Document, mine.Revision, _lab.Workspace.Map.Tool));
        Assert.Null(_lab.Workspace.Map.Stage);
    }

    private static int Faces(LevelDocument level, string name)
    {
        Assert.True(level.TryGetSolid(level.FindByName(name).Single(), out var solid));
        return solid.Faces.Length;
    }
}
