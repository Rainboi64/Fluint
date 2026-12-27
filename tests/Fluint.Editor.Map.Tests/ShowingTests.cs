//
// ShowingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Showings;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Editor.Map.Tests;

/// <summary>Every showing that Fluint brings, played from beginning to end in the whole window, with the keys that are bound now. And then the person does the same.</summary>
[Collection("ImGui")]
public sealed class ShowingTests(ITestOutputHelper output) : IDisposable
{
    private readonly ShowingLab _lab = new();

    // What has to be true afterwards. A showing without a line here fails the first test.
    private static readonly Dictionary<string, Action<ShowingLab, LevelDocument>> Results = new()
    {
        ["map.door"] = (_, level) =>
        {
            Assert.Equal(2, level.Objects().Count);
            Assert.Equal(5 * 3 * 0.25 - 1 * 2.25 * 0.25, Volume(level, "wall"), 1e-3);
        },
        ["map.round"] = (_, level) => Assert.True(Faces(level, "table") > 6),
        ["map.row"] = (_, level) => Repeats(level, RepeatKind.Row, 5),
        ["map.circle"] = (_, level) => Repeats(level, RepeatKind.Around, 8),
        ["map.mirror"] = (_, level) => Repeats(level, RepeatKind.Mirror, null),
        ["map.combine"] = (_, level) => Assert.Single(level.Objects()),
        ["map.pull"] = (_, level) => Assert.Equal(1 + 1.5f, level.Bounds()!.Value.Max.X, 3),
        ["map.size"] = (_, level) => Assert.Contains(level.Objects(), entity => Math.Abs(level.BoundsOf(entity)!.Value.Size.Y - 2.35f) < 1e-3),
        ["map.line_up"] = (_, level) =>
        {
            var (first, second) = (level.BoundsOf(level.FindByName("first").Single())!.Value, level.BoundsOf(level.FindByName("second").Single())!.Value);
            Assert.Equal((second.Min.X, second.Max.Z), (first.Max.X, first.Max.Z));
        },
        ["map.material"] = (_, level) => Assert.True(level.TryGetSolid(level.FindByName("wall").Single(), out var solid) && solid.Faces.All(face => face.Material == "oak")),
        ["map.inside"] = (lab, level) =>
        {
            Assert.Equal(3, level.Bounds()!.Value.Max.Y, 3);
            Assert.False(lab.Map.Edit.IsOn);
        },
        ["map.prefab"] = (lab, level) => Assert.Equal((3, false, 0), (level.Objects().Count, lab.Lab.Window.IsAsking, lab.Lab.Project.List("").Count(file => file.Path.Contains("tree")))),
        ["map.top"] = (lab, _) => Assert.Equal(LevelView.Perspective, lab.Workspace.Map.DirectionOf(lab.Workspace.Map.ActiveView)),
        ["map.cut_open"] = (_, _) => { },
        ["map.many"] = (lab, level) => Assert.Equal(3, lab.Workspace.Map.SessionIn(level).Selection.Objects.Length)
    };

    public static TheoryData<string> Ready => [.. Results.Keys];

    public void Dispose()
    {
        _lab.Dispose();
    }

    [Fact]
    public void EachIsTried_AndNoKeyIsWrittenIntoOne()
    {
        var all = _lab.Player.All.Where(showing => !showing.IsBuild).ToList(); // Those have tests of their own, see BuildTests.
        Assert.Equal(Results.Keys.Order(), all.Select(showing => showing.Id).Order());
        Assert.True(all.Count >= 12);
        foreach (var showing in all)
        {
            // In the middle of something a letter would be a key. In a field it is a word.
            Assert.DoesNotContain(showing.Steps, step => step.Types is { Length: 1 } text && char.IsLetter(text[0]));
            Assert.All(showing.Steps, step => Assert.InRange(step.Says.Length, 4, 90));
            Assert.InRange(showing.Answer.Length, 20, 200);
        }
    }

    [Theory]
    [MemberData(nameof(Ready))]
    public void ItPlaysToTheEnd_AndThePersonCanDoTheSame(string id)
    {
        var (mine, map) = (_lab.Workspace.Current!, _lab.Workspace.Map);
        _lab.Lab.Layout.ShowAlone(null);
        _lab.Frame(3);
        var (revision, tool, views, alone) = (mine.Revision, map.Tool, new Dictionary<string, MapViewInfo>(map.Views), _lab.Lab.Layout.Alone);
        var showing = _lab.Player.All.Single(one => one.Id == id);
        _lab.Player.Play(showing);
        var stage = map.Stage!;
        _lab.Watch();
        output.WriteLine(string.Join('\n', _lab.Said));
        output.WriteLine($"{string.Join(", ", stage.Sessions.SelectMany(session => session.History.Undo).Select(step => step.Label))}");
        Assert.Equal(showing.Steps.Select(step => step.Says), _lab.Said);

        Results[id](_lab, stage);

        // Everything is as in the beginning. What it did is in the example that nobody sees any more.
        Assert.Equal(ShowingPhase.Turn, _lab.Player.Now?.Phase);
        Assert.NotSame(stage, map.Stage);
        stage = map.Stage!;
        Assert.Empty(stage.Sessions.SelectMany(session => session.History.Undo));
        _lab.Frame(5);
        Assert.Equal((id, ShowingPhase.Turn, 0), (_lab.Player.Now?.Showing.Id, _lab.Player.Now?.Phase, _lab.Player.Now?.Step));
        output.WriteLine($"Done in {_lab.TakeTurn()} parts.");
        Assert.True(_lab.Player.HasTried);
        Results[id](_lab, stage);
        _lab.Player.End();
        _lab.Frame(3);
        Assert.Equal((mine, revision, tool, alone), (_lab.Map.Document, mine.Revision, map.Tool, _lab.Lab.Layout.Alone));
        Assert.Equal(views.OrderBy(view => view.Key), map.Views.OrderBy(view => view.Key));
        Assert.Null(map.Stage);
        Assert.Null(_lab.Script.Current);
    }

    private static int Faces(LevelDocument level, string name)
    {
        Assert.True(level.TryGetSolid(level.FindByName(name).Single(), out var solid));
        return solid.Faces.Length;
    }

    private static double Volume(LevelDocument level, string name)
    {
        Assert.True(level.TryGetSolid(level.FindByName(name).Single(), out var solid));
        return solid.SignedVolume();
    }

    private static void Repeats(LevelDocument level, RepeatKind kind, int? count)
    {
        Entity only = Assert.Single(level.Objects(), level.Registry.Has<Repeat>);
        Assert.True(level.Registry.TryGet<Repeat>(only, out var numbers));
        Assert.Equal(kind, numbers.Kind);
        if (count != null)
        {
            Assert.Equal(count, numbers.Count);
        }
    }
}
