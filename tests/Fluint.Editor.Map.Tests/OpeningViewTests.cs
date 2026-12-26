//
// OpeningViewTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>A level that brings its own view opens with it, and a level without one where the person was.</summary>
[Collection("ImGui")]
public sealed class OpeningViewTests : IDisposable
{
    private const string View = "2";

    private static readonly LevelCamera Its = new(new Vector3(9, 6, 7), new Vector3(1, 1, 0), 45) { View = LevelView.Perspective };

    private readonly WindowLab _lab = new(commander: true);

    public void Dispose()
    {
        _lab.Dispose();
    }

    private LevelCamera Camera => _lab.Map.Session.Cameras[View];

    private string Look => _lab.Map.State.LookOf(View);

    [Fact]
    public void ALevelOpensWithItsCameraAndItsLook_AndTheOtherViewsStay()
    {
        Save("plain", false);
        Save("seen", true);
        Open("plain");
        var others = _lab.Map.State.Views.Keys.Where(view => view != View).ToDictionary(view => view, _lab.Map.State.LookOf);
        Assert.NotEmpty(others);
        var usual = Look;
        Assert.NotEqual(ViewLooks.Materials, usual);

        Open("seen");
        Assert.Equal(Its, Camera);
        Assert.Equal(ViewLooks.Materials, Look);
        Assert.All(others, other => Assert.Equal(other.Value, _lab.Map.State.LookOf(other.Key)));

        // The look belongs to the level, so the next one has the look of the person again.
        Open("plain");
        Assert.Equal(usual, Look);
    }

    [Fact]
    public void WhoChoosesALookHasThatOne_AndTheNextTimeItOpensAsBefore()
    {
        Save("seen", true);
        Open("seen");
        _lab.Map.Looks!.Choose(View, ViewLooks.Spatial);
        _lab.Map.Session.Cameras[View] = Its with { Position = new Vector3(20, 6, 7) };
        _lab.Frame(3);
        Assert.Equal(ViewLooks.Spatial, Look);

        // Another editor while the program runs is no second time.
        _lab.Reopen();
        Assert.Equal(ViewLooks.Spatial, Look);
        Assert.Equal(20, Camera.Position.X);

        Close();
        Open("seen");
        Assert.Equal(ViewLooks.Materials, Look);
        Assert.Equal(Its, Camera);
    }

    [Fact]
    public void TheLookThatAnAgentSetsCountsToo()
    {
        Save("seen", true);
        Open("seen");
        var set = _lab.Ask("map-look", new { view = "3d", look = ViewLooks.Spatial });
        Assert.True(set.Status == CommandStatus.Success, set.Message);
        _lab.Frame(2);
        Assert.Equal(ViewLooks.Spatial, Look);
    }

    [Fact]
    public void TheMenuTakesTheViewOfNowAndGivesItUpAgain()
    {
        _lab.Map.Session.Cameras[View] = Its;
        _lab.Frame(2);
        var choice = new OpeningChoice(_lab.Map);
        Assert.True(choice.IsPossible);
        Assert.False(choice.IsThis);
        choice.Toggle();
        Assert.Empty(_lab.Map.Message.Text);
        Assert.Equal(new OpeningView(Its.Position, Its.Target, Its.Zoom, Look), _lab.Map.Document.OpeningView);
        Assert.True(choice.IsThis);

        _lab.Map.Session.Cameras[View] = Its with { Zoom = 50 };
        Assert.False(choice.IsThis);
        choice.Toggle();
        Assert.Equal(50, _lab.Map.Document.OpeningView!.Value.Angle);
        choice.Toggle();
        Assert.Null(_lab.Map.Document.OpeningView);
    }

    private void Save(string name, bool hasView)
    {
        Show(_lab.Documents.Create());
        Do(new { op = "create_box", min = new[] { 0, 0, 0 }, max = new[] { 1, 1, 1 } });
        if (hasView)
        {
            Do(new { op = "set_opening_view", position = Its.Position, target = Its.Target, angle = Its.Zoom, look = ViewLooks.Materials });
        }

        Assert.True(_lab.Window.Files.SaveAs(name));
        _lab.Frame(2);
        Close();
    }

    private void Do(object request)
    {
        Assert.NotNull(_lab.Map.ExecuteJson(LevelJson.Serialize(request)));
        Assert.False(_lab.Map.Message.IsProblem, _lab.Map.Message.Text);
    }

    private void Open(string name)
    {
        Show(_lab.Documents.Open($"levels/{name}.level"));
    }

    private void Close()
    {
        _lab.Workspace.Documents.Remove(_lab.Workspace.Current!);
        _lab.Workspace.Current = null;
    }

    private void Show(LevelDocument level)
    {
        _lab.Workspace.Documents.Add(level);
        _lab.Workspace.Current = level;
        _lab.Frame(3);
    }
}
