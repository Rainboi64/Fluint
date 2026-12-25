//
// DraftTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Others;
using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>What the views show of a level-edit that an agent is still writing.</summary>
public sealed class DraftTests : IDisposable
{
    private readonly CommandDraft _draft = new(CommandCaller.Agent("claude", "1"), "level-edit");
    private readonly MapDriver _map = new();
    private readonly ICommandPreview _preview;

    public DraftTests()
    {
        _preview = _map.Host.Packet.GetInstances<ICommandPreview>().Single(preview => preview.Command == "level-edit");
        _draft.Input.Write("{\"operations\":[");
        _map.Box("wall", new Vector3(0, 0, 0), new Vector3(2, 2, 1));
        _map.Box("floor", new Vector3(4, 0, 0), new Vector3(6, 1, 1));
        _map.Frame();
    }

    public void Dispose()
    {
        _map.Dispose();
    }

    private (string, GhostLook)[] Ghosts => [.. _map.Map.Drafts.Ghosts.Select(ghost => (ghost.Item.Name.Length > 0 ? ghost.Item.Name : "new", ghost.Look))];

    private void Write(string operation)
    {
        _draft.Input.Write(operation + ",");
        while (_preview.Show(_draft))
        {
        }

        _map.Frame();
    }

    [Fact]
    public void SomethingNewIsThereInTheColourOfTheAgent_WithItsCursor_AndTheLevelIsNotCopiedAgain()
    {
        using var renderer = new MapRenderer(new ThemeTests.FakeGraphics().Factory, _map.Host.Packet.GetSingleton<IMaterialPalette>(), new Palette(new ThemeValues()));
        var palette = new Palette(new ThemeValues());
        void Show()
        {
            renderer.Update(_map.Map.Scene, palette, [], [], StableId.None);
            renderer.Show(_map.Map.Drafts.Ghosts, _map.Map.Drafts.Version);
        }

        Show();
        var (scene, uploads, revision, camera) = (_map.Map.Scene.Version, renderer.Geometry.Uploads, _map.Document.Revision, _map.Session.Cameras["2"]);
        Write("""{"op":"create_box","min":[0,2,0],"max":[2,3,1]}""");
        Show();
        var ghost = Assert.Single(_map.Map.Drafts.Ghosts);
        var agent = Assert.Single(_map.Map.Others.All);
        Assert.Equal((agent.Rgb, GhostLook.Coming), (ghost.Color, ghost.Look));
        MapDriver.Near(new LevelBounds(new Vector3(0, 2, 0), new Vector3(2, 3, 1)), ghost.Item.Bounds);
        MapDriver.Near(new Vector3(1, 2.5f, 0.5f), agent.Pointer!.Position);
        Assert.Equal((scene, uploads, revision, camera), (_map.Map.Scene.Version, renderer.Geometry.Uploads, _map.Document.Revision, _map.Session.Cameras["2"]));

        // Without news there is nothing to do.
        var version = _map.Map.Drafts.Version;
        _map.Frame(3);
        Assert.Equal(version, _map.Map.Drafts.Version);

        _preview.End(_draft);
        _map.Frame();
        Assert.Empty(_map.Map.Drafts.Ghosts);
        Assert.NotEqual(version, _map.Map.Drafts.Version);
    }

    [Fact]
    public void WhatIsMovedIsSeenAtBothPlaces_AndWhatIsDeletedHasOnlyALine()
    {
        Write("""{"op":"translate","objects":["wall"],"by":[0,0,3]}""");
        Assert.Equal([("wall", GhostLook.Leaving), ("new", GhostLook.Coming)], Ghosts.OrderByDescending(ghost => ghost.Item2));
        Write("""{"op":"delete","objects":["wall"]}""");
        Assert.Equal([("wall", GhostLook.Leaving)], Ghosts);
        Write("""{"op":"set_material","objects":["floor"],"material":"wood"}""");
        Assert.Equal([("wall", GhostLook.Leaving), ("new", GhostLook.Coming)], Ghosts);
        Assert.Equal(["floor", "wall"], _map.Document.Objects().Select(_map.Document.NameOf).Order());
    }

    [Fact]
    public void ACopyOfAPrefabIsSeenToo()
    {
        Assert.True(_map.Host.Editor.ExecuteJson(_map.Session, """{"op":"make_prefab","objects":["wall"],"prefab":"wall"}""").Ok);
        _map.Frame();
        Write("""{"op":"place_copy","prefab":"wall","position":[5,0,5]}""");
        Assert.NotNull(Assert.Single(_map.Map.Drafts.Ghosts).Item.Shape);
    }

    [Fact]
    public void AllOfARepeatAreSeen_AlsoWhenItsFirstChanges()
    {
        int Others() => _map.Map.Drafts.Ghosts.Count(ghost => ghost.Item.Kind == LevelObjectKind.Repeat && ghost.Item.HasGeometry);
        Write("""{"op":"repeat","objects":["wall"],"count":4,"step":[0,0,3],"name":"walls"}""");
        _map.Frame(10);
        Assert.Equal(3, Others());
        Write("""{"op":"translate","objects":["wall"],"by":[0,1,0]}""");
        _map.Frame(10);
        Assert.Equal(3, Others());
    }

    [Fact]
    public void WhoHidesTheOthers_DoesNotSeeWhatTheyWrite_AndACallThatIsOverIsNeverShown()
    {
        Write("""{"op":"create_box","min":[0,2,0],"max":[2,3,1]}""");
        _map.Map.State.Others.AreHidden = true;
        _map.Frame();
        Assert.Empty(Ghosts);
        _map.Map.State.Others.AreHidden = false;
        _map.Frame();
        Assert.Single(Ghosts);

        // The module that would have taken it away is gone.
        _draft.IsOver = true;
        _map.Frame();
        Assert.Empty(Ghosts);
    }

    [Theory]
    [InlineData(100, 0, 1, 0)]
    [InlineData(-100, 0, -1, 0)]
    [InlineData(0, 100, 0, 1)]
    public void WhoWorksOutOfSight_IsHintedAtTheBorder(float x, float z, int right, int down)
    {
        var agent = _map.Document.OpenSession("claude (2)", LevelUserKind.Agent);
        agent.Work.PointAt(new Vector3(x, 0, z));
        _map.Frame();
        var paper = new OthersTests.Paper(_map.Map.ViewOf(_map.Of(LevelView.Top))!);
        _map.Map.Others.Draw(paper);
        Assert.Empty(paper.Texts);
        Assert.Equal(2, paper.Corners.Count / 3);
        var middle = paper.Corners.Aggregate(Vector2.Zero, (sum, corner) => sum + corner) / paper.Corners.Count - paper.Size / 2;
        Assert.Equal((right, down), (Math.Abs(middle.X) < 1 ? 0 : Math.Sign(middle.X), Math.Abs(middle.Y) < 1 ? 0 : Math.Sign(middle.Y)));
        Assert.All(paper.Corners, corner => Assert.True(corner.X >= 0 && corner.Y >= 0 && corner.X <= paper.Size.X && corner.Y <= paper.Size.Y));
    }

    [Fact]
    public void WhatIsBehindTheCameraIsHintedAtTheSide()
    {
        var agent = _map.Document.OpenSession("claude (2)", LevelUserKind.Agent);
        var view = _map.Map.ViewOf(_map.Of(LevelView.Perspective))!;
        agent.Work.PointAt(view.Camera.Position - view.Forward * 5 + view.Right);
        _map.Frame();
        var paper = new OthersTests.Paper(view);
        _map.Map.Others.Draw(paper);
        Assert.NotEmpty(paper.Corners);
        Assert.All(paper.Corners, corner => Assert.InRange(corner.X, view.Size.X - 30, view.Size.X));
    }
}
