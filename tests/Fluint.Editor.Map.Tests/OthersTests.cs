//
// OthersTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Others;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>What the person sees of the agents that work in the same level.</summary>
public sealed class OthersTests : IDisposable
{
    private readonly MapDriver _map = new();

    private OthersHere Others => _map.Map.Others;

    public void Dispose()
    {
        _map.Dispose();
    }

    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    private LevelSession Agent(string user = "claude (4f2a)")
    {
        var agent = _map.Document.OpenSession(user, LevelUserKind.Agent);
        _map.Frame();
        return agent;
    }

    private void Later(int milliseconds, double seconds = 1 / 60.0)
    {
        Others.Update(LevelWork.Now + milliseconds, seconds);
    }

    private Paper Draw(LevelView view)
    {
        var paper = new Paper(_map.Map.ViewOf(_map.Of(view))!);
        Others.Draw(paper);
        return paper;
    }

    [Fact]
    public void WhoeverBuildsHasACursorInTheMiddleOfItInEveryView()
    {
        var agent = Agent();
        Assert.Empty(Draw(LevelView.Top).Texts); // It has done nothing yet.

        _map.Box("a", V(1, 0, 1), V(3, 2, 3), agent);
        MapDriver.Near(V(2, 1, 2), agent.Work.Pointer!.Position);
        foreach (var view in Enum.GetValues<LevelView>())
        {
            var paper = Draw(view);
            Assert.Equal(["claude"], paper.Texts);
            Assert.Equal(10, paper.Triangles); // An arrow in 3D too, and the star of an agent.
            Assert.DoesNotContain(paper.Fills, fill => fill.To.X - fill.From.X < 20); // Small squares are the person's own.
        }
    }

    [Fact]
    public void TheCursorGlidesToTheNewestPlaceAndNeverJumps()
    {
        var agent = Agent();
        agent.Work.PointAt(V(0, 0, 0));
        _map.Frame();
        var start = LevelWork.Now;
        for (var i = 1; i <= 50; i++)
        {
            agent.Work.PointAt(V(i % 2 * 5, 0, 0)); // Many edits in one frame.
        }

        agent.Work.PointAt(V(4, 0, 0));
        Others.Update(start, 0);
        var other = Assert.Single(Others.All);
        MapDriver.Near(V(0, 0, 0), other.PlaceAt(start)!.Value);
        var half = other.PlaceAt(start + 100)!.Value.X;
        Assert.InRange(half, 0.5f, 3.9f);

        // Somewhere else before it has arrived: it goes on from where it is.
        agent.Work.PointAt(V(0, 0, 4));
        Others.Update(start + 100, 0);
        MapDriver.Near(V(half, 0, 0), other.PlaceAt(start + 100)!.Value);
        MapDriver.Near(V(0, 0, 4), other.PlaceAt(start + 100 + OthersHere.Glide)!.Value);
    }

    [Fact]
    public void TheCursorFadesWithoutWorkAndTheAgentStaysInTheListForAWhile()
    {
        var agent = Agent();
        agent.Work.PointAt(V(0, 0, 0), "stairs\nhere?");
        _map.Frame();
        Assert.Equal(["stairs here?", "claude"], Draw(LevelView.Top).Texts);

        Later(OthersHere.Rest - 1000);
        Assert.NotEmpty(Draw(LevelView.Top).Texts);
        Later(OthersHere.Rest + OthersHere.Fade + 100);
        Assert.Empty(Draw(LevelView.Top).Texts);
        Assert.Single(Others.All);
        Later(OthersHere.Gone + 100);
        Assert.Empty(Others.All);

        // It was only thinking.
        agent.Work.PointAt(V(1, 0, 0));
        _map.Frame();
        Assert.NotEmpty(Draw(LevelView.Top).Texts);
    }

    [Fact]
    public void WhatAnAgentChangedGlowsForAMomentAndWhatThePersonChangedDoesNot()
    {
        var agent = Agent();
        _map.Box("mine", V(-3, 0, -3), V(-2, 1, -2));
        Assert.Equal(0, Draw(LevelView.Top).Lines);

        _map.Box("theirs", V(1, 0, 1), V(2, 1, 2), agent);
        Assert.Equal(24, Draw(LevelView.Perspective).Lines); // 12 edges, each wide and faint and once more thin.
        Later(OthersHere.Glow + 100);
        Assert.Equal(0, Draw(LevelView.Perspective).Lines);
    }

    [Fact]
    public void ManyObjectsAtOnceGlowAsOneBox()
    {
        var agent = Agent();
        var boxes = Enumerable.Range(0, 200).Select(i => new { op = "create_box", name = $"b{i}", min = V(i, 0, 0), max = V(i + 0.5f, 1, 1) });
        Assert.True(_map.Host.Editor.ExecuteJson(agent, LevelJson.Serialize(boxes)).Ok);
        _map.Frame();
        Assert.Equal(24, Draw(LevelView.Perspective).Lines);
    }

    [Fact]
    public void AgentsWithTheSameNameHaveAnotherNumberAndColourAndKeepThem()
    {
        var agents = new[] { "claude (4f2a)", "Claude (9c1b)", "codex (77aa)" }.Select(Agent).ToList();
        Assert.Equal(["claude", "Claude 2", "codex"], agents.Select(Others.NameOf));
        Assert.Equal(3, Others.All.Select(other => other.Color).Distinct().Count());
        Assert.Equal(new ThemeValues()[ThemeColor.Other], Others.All[0].Rgb);

        var second = Others.All[1].Color;
        _map.Document.CloseSession(agents[0]);
        _map.Frame();
        Assert.Equal(("Claude 2", second), (Others.All[0].Name, Others.All[0].Color));
        Assert.Equal("claude", Others.NameOf(Agent("claude (new)")));
    }

    [Fact]
    public void ThePersonHasNoStar()
    {
        _map.Document.OpenSession("Ann", LevelUserKind.Person).Work.PointAt(V(0, 0, 0));
        _map.Frame();
        Assert.Equal(6, Draw(LevelView.Top).Triangles);
    }

    [Theory]
    [InlineData]
    [InlineData("Accent", "#F2B155")] // The colour that others have by default.
    [InlineData("Accent", "#6FB7FF", "Pending", "#FF8A5C")]
    [InlineData("Accent", "#B9A5F5", "AccentHover", "#CDBDFA", "AccentPressed", "#9A84E0")] // Lavender.
    [InlineData("Accent", "#2F6FE0", "Pending", "#1F8A8A", "Pane", "#F4F4F4", "Hovered", "#101010", "Text", "#202020", "Backdrop", "#FFFFFF")]
    public void NobodyHasAColourLikeThePersonsOwnOrLikeAnother(params string[] changes)
    {
        foreach (var user in Enumerable.Range(1, 6))
        {
            Agent($"claude ({user})");
        }

        var theme = new ThemeValues().With(changes.Chunk(2).Select(pair =>
            KeyValuePair.Create(ThemeRole.All.Single(role => role.IsColor && role.Name == pair[0]), pair[1])), 1);
        Others.Theme = theme;
        var colors = Others.All.Select(other => other.Rgb).ToList();
        for (var i = 0; i < colors.Count; i++)
        {
            Assert.All(Colors.Own, own => Assert.True(Colors.Between(colors[i], theme[own]) >= Colors.FromOwn, $"#{colors[i]:X6} looks like {own}."));
            Assert.All(colors.Take(i), other => Assert.True(Colors.Between(colors[i], other) >= Colors.FromOthers, $"#{colors[i]:X6} looks like #{other:X6}."));
            Assert.True(Colors.Between(colors[i], theme[Others.All[i].Ink]) > 0.3f);
        }
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Perspective)]
    public void TheTagMakesRoomForThePersonsOwnPointerAndForOtherTags(LevelView view)
    {
        foreach (var user in Enumerable.Range(1, 3))
        {
            Agent($"claude ({user})").Work.PointAt(V(1, 0, 1));
        }

        _map.MoveTo(view, V(1, 0, 1));
        _map.Frame();
        var tags = Draw(view).Fills;
        var own = _map.Map.Pointer;
        Assert.Equal(3, tags.Count);
        Assert.All(tags, tag => Assert.False(tag.From.X < own.X + 10 && own.X - 10 < tag.To.X && tag.From.Y < own.Y + 10 && own.Y - 10 < tag.To.Y));
        Assert.Equal(3, tags.Select(tag => tag.From).Distinct().Count());
    }

    [Fact]
    public void OneSwitchHidesThemAll()
    {
        var agent = Agent();
        _map.Box("a", V(1, 0, 1), V(2, 1, 2), agent);
        _map.Map.State.Others.AreHidden = true;
        var paper = Draw(LevelView.Top);
        Assert.Equal((0, 0), (paper.Lines, paper.Texts.Count));
        Assert.Single(Others.All);
    }

    [Fact]
    public void The3DViewFollowsOnlyWhenAskedAndUntilThePersonMovesTheCamera()
    {
        var agent = Agent();
        var before = _map.Session.Cameras[LevelView.Perspective.Id()];
        agent.Work.PointAt(V(80, 0, 0));
        _map.Frame(5);
        Assert.Equal(before, _map.Session.Cameras[LevelView.Perspective.Id()]);

        _map.Map.State.Others.Following = agent;
        _map.Frame(3);
        var way = _map.Session.Cameras[LevelView.Perspective.Id()].Target.X;
        Assert.InRange(way, 1, 60); // It glides as well.
        _map.Frame(300);
        MapDriver.Near(V(80, 0, 0), _map.Session.Cameras[LevelView.Perspective.Id()].Target);
        Assert.Equal(before.Zoom, _map.Session.Cameras[LevelView.Perspective.Id()].Zoom);

        // Nearby, the camera has no reason to move.
        var there = _map.Session.Cameras[LevelView.Perspective.Id()];
        agent.Work.PointAt(V(80.5f, 0, 0));
        _map.Frame(5);
        Assert.Equal(there, _map.Session.Cameras[LevelView.Perspective.Id()]);

        // Turning the wheel in a flat view is not moving this camera. Turning it here is.
        _map.MoveTo(LevelView.Top, V(0, 0, 0));
        _map.Wheel(1);
        _map.Frame();
        Assert.Same(agent, _map.Map.State.Others.Following);
        _map.Input.MouseLocation = _map.Map.State.Panes[LevelView.Perspective.Id()].Position + new Vector2(200, 150);
        _map.Frame();
        _map.Wheel(1);
        _map.Frame();
        Assert.Null(_map.Map.State.Others.Following);
        Assert.Contains("does not follow claude", _map.Map.Message.Text);
        var own = _map.Session.Cameras[LevelView.Perspective.Id()];
        agent.Work.PointAt(V(-80, 0, 0));
        _map.Frame(10);
        Assert.Equal(own, _map.Session.Cameras[LevelView.Perspective.Id()]);
    }

    [Fact]
    public void ThePersonPointsWithTheMouse()
    {
        _map.Box("a", V(-1, 0, -1), V(1, 1, 1));
        var revision = _map.Document.Revision;
        var undo = _map.Session.History.Undo.Count;
        Thread.Sleep(110); // It is not looked up in every frame.
        _map.MoveTo(LevelView.Top, V(2, 0, 3));
        _map.Frame();
        var flat = _map.Session.Work.Pointer!;
        Assert.Equal(LevelView.Top, flat.View);
        Assert.Equal((2, 3), (MathF.Round(flat.Position.X, 2), MathF.Round(flat.Position.Z, 2)));

        Thread.Sleep(110);
        _map.MoveTo(LevelView.Perspective, V(0, 1, 0));
        _map.Frame();
        var spatial = _map.Session.Work.Pointer!;
        Assert.Equal(LevelView.Perspective, spatial.View);
        Assert.Equal(_map.Document.IdOf(_map.Document.FindByName("a").Single()), spatial.Object);
        Assert.True(Vector3.Distance(V(0, 1, 0), spatial.Position) < 0.02f);

        Assert.Equal((revision, undo), (_map.Document.Revision, _map.Session.History.Undo.Count));
    }

    /// <summary>Counts what is drawn.</summary>
    private sealed class Paper(MapView view) : IMapPainter
    {
        public int Lines { get; private set; }

        public int Triangles { get; private set; }

        public List<string> Texts { get; } = [];

        public List<(Vector2 From, Vector2 To)> Fills { get; } = [];

        public MapView View => view;

        public Vector2 Size => view.Size;

        public Vector2? Pointer => null;

        public bool IsHeld => false;

        public Vector2 Position => Vector2.Zero;

        public Vector2 Scale => Vector2.One;

        public void Line(Vector3 from, Vector3 to, CanvasColor color, float width = 1.5f) => Lines++;

        public void Line(Vector2 from, Vector2 to, CanvasColor color, float width = 1.5f) => Lines++;

        public void Rectangle(Vector2 from, Vector2 to, CanvasColor color, bool dashed = false)
        {
        }

        public void Triangle(Vector2 a, Vector2 b, Vector2 c, CanvasColor color) => Triangles++;

        public void Handle(Vector2 center, CanvasColor color, bool isHot, bool round = false)
        {
        }

        public void Label(Vector2 center, string text, CanvasColor color) => Texts.Add(text);

        public void Fill(Vector2 from, Vector2 to, CanvasColor color, float opacity = 1, float rounding = 0) => Fills.Add((from, to));

        public void Text(Vector2 at, string text, CanvasColor color, float size = 13) => Texts.Add(text);

        public float WidthOf(string text, float size = 13) => text.Length * 7;

        public void Image(TextureView picture, Vector2 from, Vector2 to)
        {
        }
    }
}
