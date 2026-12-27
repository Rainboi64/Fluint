//
// SectionTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using System.Text.Json;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Storage;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>The plane that cuts a view open: its numbers, the faces it leaves, what can be clicked, and what is drawn. That the pictures are right is checked by the tool Fluint.Editor.Map.Speed.</summary>
public sealed class SectionTests : IDisposable
{
    private readonly MapDriver _map = new();

    public void Dispose()
    {
        _map.Dispose();
    }

    private static ViewSection Plane(float y)
    {
        return new ViewSection(Vector3.UnitY, y);
    }

    private void Do(string json)
    {
        var result = _map.Host.Editor.ExecuteJson(_map.Session, json);
        Assert.True(result.Ok, result.Error?.Message);
        _map.Frame();
    }

    private void Cut(LevelView view, ViewSection? section)
    {
        var id = _map.Of(view);
        _map.Map.State.Views[id] = _map.Map.State.Views[id] with { Section = section };
        _map.Frame();
    }

    private SceneObject Item(string name)
    {
        return _map.Map.Scene.Shown.Single(item => item.Name == name);
    }

    private static float AreaOf(IEnumerable<CutFace> faces, Vector3 normal)
    {
        var sum = 0f;
        foreach (var face in faces)
        {
            for (var i = 0; i < face.Triangles.Length; i += 3)
            {
                sum += Math.Abs(Vector3.Dot(Vector3.Cross(face.Triangles[i + 1] - face.Triangles[i], face.Triangles[i + 2] - face.Triangles[i]), normal)) / 2;
            }
        }

        return sum;
    }

    // ---------------------------------------------------------------------------------------------------------
    // The plane
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void APlaneKeepsWhatIsBehindIt_AndIsWrittenAndReadAgain()
    {
        var plane = ViewSection.Through(new Vector3(5, 1.3f, 7), new Vector3(0, -3, 0));
        Assert.Equal((LevelAxis.Y, 1.3f), (plane.Axis, plane.Position));
        Assert.True(plane.CutsAway(Vector3.Zero));
        Assert.False(plane.CutsAway(new Vector3(0, 2, 0)));
        Assert.True(plane.CutsAway(new Vector3(0, 1.3f, 0))); // What is in the plane is gone, so that a block that ends there gets a cut face.
        Assert.Equal(2, plane.At(2).Position);
        Assert.False(plane.Flipped.CutsAway(Vector3.Zero));

        var (from, to) = (Vector3.Zero, new Vector3(0, 2.6f, 0));
        Assert.True(plane.Clip(ref from, ref to));
        MapDriver.Near(new Vector3(0, 1.3f, 0), from);
        MapDriver.Near(new Vector3(0, 2.6f, 0), to);

        foreach (var section in new ViewSection?[] { plane, ViewSection.Through(Vector3.One, new Vector3(1, 2, 3)), null })
        {
            var info = new MapViewInfo(LevelView.Front, "lines", section, section != null);
            Assert.Equal(info, MapViews.From(MapViews.StateOf(info)));
        }

        Assert.False(ViewSection.TryParse("1 2 3", out _));
        Assert.False(ViewSection.TryParse("0 0 0 4", out _));
        Assert.False(ViewSection.TryParse("0 1 0 NaN", out _));
        Assert.Null(MapViews.From(JsonSerializer.SerializeToElement(new { view = "top", section = "nonsense" })).Section);
    }

    [Fact]
    public void ARayBeginsAtThePlane_OrEndsThere()
    {
        var down = new MapRay(new Vector3(0, 5, 0), -Vector3.UnitY);
        Assert.True(Plane(2).Clip(ref down, out var reach, out var isThrough));
        Assert.Equal((2f, float.PositiveInfinity, true), (down.Origin.Y, reach, isThrough));
        var up = new MapRay(Vector3.Zero, Vector3.UnitY);
        Assert.True(Plane(2).Clip(ref up, out reach, out isThrough));
        Assert.Equal((0f, 2f, false), (up.Origin.Y, reach, isThrough));
        var away = new MapRay(new Vector3(0, 5, 0), Vector3.UnitY);
        Assert.False(Plane(2).Clip(ref away, out _, out _));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Cut faces
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void ACutBlockIsClosed_AtItsTopToo_AndOneThatBeginsThereIsGone()
    {
        _map.Box("a", Vector3.Zero, new Vector3(2, 4, 3));
        foreach (var height in new[] { 0.5f, 2, 4 })
        {
            var face = Assert.Single(SectionCutter.Cut(Item("a"), Plane(height)));
            Assert.Equal(6, AreaOf([face], Vector3.UnitY), 1e-3f);
            Assert.Equal(8, face.Lines.Length);
            Assert.All(face.Triangles, corner => Assert.Equal(height, corner.Y, 1e-3f));
        }

        Assert.Empty(SectionCutter.Cut(Item("a"), Plane(0)));
        Assert.Empty(SectionCutter.Cut(Item("a"), Plane(4.01f)));
        // Askew through the middle: as wide as the block, and as long as the slope.
        var askew = ViewSection.Through(new Vector3(1, 2, 1.5f), new Vector3(1, 1, 0));
        Assert.Equal(3 * 2 * MathF.Sqrt(2), AreaOf(SectionCutter.Cut(Item("a"), askew), askew.Normal), 1e-3f);
    }

    [Fact]
    public void ABlockWithDentsAndHoles_IsFilledOnlyWhereItIsSolid()
    {
        Do("""{"op":"create_prism","name":"l","points":[[0,0,0],[4,0,0],[4,0,2],[2,0,2],[2,0,4],[0,0,4]],"by":[0,3,0]}""");
        Assert.Equal(12, AreaOf(SectionCutter.Cut(Item("l"), Plane(1.5f)), Vector3.UnitY), 1e-3f);
        // Through both arms of it: two pieces.
        var across = ViewSection.Through(new Vector3(3, 0, 1), new Vector3(1, 0, 1));
        Assert.Equal(3 * 2 * 2 * MathF.Sqrt(2), AreaOf(SectionCutter.Cut(Item("l"), across), across.Normal), 0.02f);

        _map.Box("wall", new Vector3(10, 0, 0), new Vector3(14, 3, 1));
        Do("""{"op":"subtract","objects":["wall"],"points":[[11,1,1],[12,1,1],[12,2,1],[11,2,1]],"by":[0,0,-1]}""");
        var pieces = _map.Map.Scene.Shown.Where(item => item.HasGeometry && item.DrawnBounds.Min.X >= 9.9f).ToList();
        var middle = new ViewSection(Vector3.UnitZ, 0.5f);
        Assert.Equal(4 * 3 - 1, pieces.Sum(item => AreaOf(SectionCutter.Cut(item, middle), Vector3.UnitZ)), 1e-2f);
        Assert.Equal(3, pieces.Sum(item => AreaOf(SectionCutter.Cut(item, Plane(1.5f)), Vector3.UnitY)), 1e-2f);
    }

    [Fact]
    public void ManyPlanesThroughManyShapes_AlwaysGiveClosedOutlines()
    {
        Do("""{"op":"create_cylinder","name":"c","min":[-1,-1,-1],"max":[1,1,1],"sides":24}""");
        Do("""{"op":"create_prism","name":"star","points":[[4,0,0],[5,0,1],[6,0,0],[5.5,0,2],[6,0,4],[5,0,3],[4,0,4],[4.5,0,2]],"by":[0,2,0]}""");
        var random = new Random(5);
        foreach (var name in new[] { "c", "star" })
        {
            var item = Item(name);
            for (var i = 0; i < 300; i++)
            {
                var normal = new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f);
                var plane = ViewSection.Through(item.DrawnBounds.Center + new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f), normal);
                var faces = SectionCutter.Cut(item, plane);
                // What the lines enclose, calculated without the triangles.
                var (enclosed, around) = (Vector3.Zero, Vector3.Zero);
                foreach (var face in faces)
                {
                    for (var line = 0; line < face.Lines.Length; line += 2)
                    {
                        enclosed += Vector3.Cross(face.Lines[line], face.Lines[line + 1]) / 2;
                        around += face.Lines[line + 1] - face.Lines[line];
                    }
                }

                Assert.True(around.Length() < 1e-3f, $"{name} is open by {around.Length()} for {plane}.");
                Assert.True(Math.Abs(Math.Abs(Vector3.Dot(enclosed, plane.Normal)) - AreaOf(faces, plane.Normal)) < 5e-3f, $"{name}, {plane}: {Vector3.Dot(enclosed, plane.Normal)} and {AreaOf(faces, plane.Normal)}");
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Clicks
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void WhatIsCutAwayCannotBeClicked_AndACutFaceCan()
    {
        _map.Box("floor", new Vector3(-3, -1, -3), new Vector3(3, 0, 3));
        _map.Box("wall", new Vector3(-3, 0, -3), new Vector3(-2, 3, 3));
        _map.Box("roof", new Vector3(-2, 3, -2), new Vector3(2, 4, 2));
        foreach (var view in new[] { LevelView.Top, LevelView.Perspective })
        {
            Cut(view, null);
            _map.Click(view, new Vector3(1, view == LevelView.Top ? 0 : 4, 1));
            Assert.Equal(["roof"], _map.Selected());
            Cut(view, Plane(1.5f));
            _map.Click(view, new Vector3(1.03f, 0, 1.03f));
            Assert.Equal(["floor"], _map.Selected());
            _map.Click(view, new Vector3(-2.4f, 1.5f, 0.33f));
            Assert.Equal(["wall"], _map.Selected());
        }

        // The cut face looks to where the rest was, and a new block stands on it.
        _map.MoveTo(LevelView.Perspective, new Vector3(-2.4f, 1.5f, 0.33f));
        _map.Frame();
        var hit = _map.Map.PickSurface(_map.Map.Pointer);
        MapDriver.Near(Vector3.UnitY, hit.Direction);
        MapDriver.Near(new Vector3(-2.4f, 1.5f, 0.33f), hit.Point);

        // A frame around everything takes only what is left of it.
        Assert.Equal(2, ScenePicker.Inside(_map.Map.Scene, _map.Map.ViewOf("1")!, Vector2.Zero, new Vector2(398, 298), true).Count);
        Cut(LevelView.Front, Plane(1.5f));
        var front = _map.Map.ViewOf("3")!;
        var (low, high) = (front.ToScreen(new Vector3(-3.1f, 1.6f, 0)), front.ToScreen(new Vector3(-1.9f, -0.1f, 0)));
        Assert.Single(ScenePicker.Inside(_map.Map.Scene, front, low, high, true)); // Only what is left of the wall is in it.
        _map.Click(LevelView.Front, new Vector3(2, 3.5f, 0)); // The edge of the roof.
        Assert.Empty(_map.Selected());
    }

    [Fact]
    public void CornersAndFacesThatAreCutAwayCannotBePicked()
    {
        _map.Box("a", new Vector3(-1, 0, -1), new Vector3(1, 2, 1));
        _map.Click(LevelView.Top, new Vector3(1, 0, 0.3f));
        _map.Press(Key.Tab);
        Cut(LevelView.Perspective, Plane(1));
        var (item, view, picker) = (Item("a"), _map.Map.ViewOf("2")!, new ElementPicker());
        var corners = Enumerable.Range(0, 8).Where(i => picker.IsCornerVisible(item, view, i)).Select(i => item.Points[i]).ToList();
        Assert.NotEmpty(corners);
        Assert.All(corners, corner => Assert.Equal(0, corner.Y));
    }

    // ---------------------------------------------------------------------------------------------------------
    // What is round
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void OnlyTheSidesOfWhatIsRoundHaveEdgesThatAreLeftOut()
    {
        Do("""{"op":"create_cylinder","name":"round","min":[-1,0,-1],"max":[1,2,1],"sides":48}""");
        Do("""{"op":"create_cylinder","name":"six","min":[3,0,-1],"max":[5,2,1],"sides":6}""");
        _map.Box("box", new Vector3(6, 0, 0), new Vector3(7, 1, 1));
        Assert.Null(Item("six").SoftEdges);
        Assert.Null(Item("box").SoftEdges);
        Do("""{"op":"rotate","objects":["round"],"axis":"z","degrees":35}""");
        var round = Item("round");
        var soft = round.SoftEdges!;
        Assert.Equal(48, soft.Count(edge => edge != null)); // Not the two circles.
        for (var i = 0; i < soft.Length; i++)
        {
            if (soft[i] is { } edge)
            {
                Assert.Equal(0, edge.Room); // They are inside of something round, so not even drawings show them.
                var (from, to) = round.Edges[i];
                var beside = round.Faces.Where(face => face.Corners.Contains(from) && face.Corners.Contains(to)).ToList();
                Assert.Contains(beside, face => Vector3.Distance(face.Normal, edge.Left) < 1e-5f);
                Assert.Contains(beside, face => Vector3.Distance(face.Normal, edge.Right) < 1e-5f);

                // On the graphics card both sides are packed.
                var line = new SceneEdge(round.Points[from], round.Points[to], false, edge);
                Assert.True(Vector3.Distance(edge.Left, PackedNormal.Read(line.Sides.X)) < 1e-3f);
                Assert.True(Vector3.Distance(edge.Right, PackedNormal.Read(line.Sides.Y)) < 1e-3f);
                Assert.Equal((SceneEdge.Soft, 0f), (line.From.W, line.To.W));
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void EveryLookIsDrawnCut_AndWithoutAPlaneThereIsNothingOfIt()
    {
        var (shaders, failed) = (new List<string>(), new List<string>());
        IReadOnlyList<ViewLookEntry> looks = [.. ViewLooks.Among(_map.Host.Packet.GetInstances()), new ViewLookEntry(new ViewLookAttribute(ViewLooks.Materials, "Render", 0) { IsFinished = true }, new MaterialsLook())];
        var palette = new Palette(new ThemeValues());
        using var renderer = new MapRenderer(LookTests.Compiler.Around(new ThemeTests.FakeGraphics().Factory, shaders.Add), _map.Host.Packet.GetSingleton<IMaterialPalette>(), palette, null,
            _map.Host.Packet.GetSingleton<IMaterials>(), _map.Host.Packet.GetSingleton<ILevelLights>()) { Looks = () => looks, Failed = (look, exception) => failed.Add($"{look.Name}: {exception.Message}") };
        _map.Box("floor", new Vector3(-3, -1, -3), new Vector3(3, 0, 3));
        _map.Box("part", Vector3.Zero, Vector3.One);
        DrawAll();
        Assert.DoesNotContain(shaders, text => text.Contains(MapShaders.Cut) || text.Contains("SectionConstants"));

        foreach (var view in new[] { LevelView.Top, LevelView.Perspective, LevelView.Front })
        {
            Cut(view, Plane(0.5f));
        }

        DrawAll(Item("part").Id);
        Assert.Contains(shaders, text => text.Contains(MapShaders.Cut));
        Assert.Empty(failed);

        // Nothing is done again while nothing changes, and all of it when the plane moves.
        var (views, compiled) = (renderer.Work.Views, shaders.Count);
        Draw("materials");
        views = renderer.Work.Views;
        Draw("materials");
        Assert.Equal(views, renderer.Work.Views);
        var shadows = renderer.Light.Drawn;
        Cut(LevelView.Perspective, Plane(0.25f));
        Draw("materials");
        Assert.Equal((views + 1, compiled), (renderer.Work.Views, shaders.Count));
        Assert.True(renderer.Light.Drawn > shadows); // More light comes in.
        return;

        void DrawAll(params StableId[] selection)
        {
            renderer.Update(_map.Map.Scene, palette, selection, [], StableId.None);
            foreach (var look in looks)
            {
                foreach (var view in new[] { "1", "2", "3", "4" })
                {
                    renderer.Draw(_map.Map.ViewOf(view)!, Vector2.One, 1, look.Name, true);
                }
            }
        }

        void Draw(string look)
        {
            renderer.Draw(_map.Map.ViewOf("2")!, Vector2.One, 1, look);
        }
    }

    [Fact]
    public void OnlyWhatIsMovedIsCutAgain()
    {
        var palette = new Palette(new ThemeValues());
        var factory = new ThemeTests.FakeGraphics().Factory;
        using var renderer = new MapRenderer(factory, _map.Host.Packet.GetSingleton<IMaterialPalette>(), palette);
        using var batch = new SectionBatch(factory);
        for (var i = 0; i < 20; i++)
        {
            _map.Box($"still {i}", new Vector3(-30 + i, 0, 5), new Vector3(-29.5f + i, 1, 6));
        }

        _map.Box("part", Vector3.Zero, Vector3.One);
        Update();
        Assert.Equal((21, 42), (batch.Cuts, batch.Triangles));
        Do("""{"op":"translate","objects":["part"],"by":[0.5,0,0]}""");
        Update();
        Assert.Equal((22, 42), (batch.Cuts, batch.Triangles));
        Update();
        Assert.Equal(22, batch.Cuts);
        return;

        void Update()
        {
            _map.Frame();
            renderer.Update(_map.Map.Scene, palette, [], [], StableId.None);
            batch.Update(_map.Map.Scene, renderer.Geometry, palette, Plane(0.5f), new SectionStyle(Vector4.Zero, Vector4.One), SectionMarks.None);
        }
    }
}

/// <summary>Cutting views open in the whole window.</summary>
[Collection("ImGui")]
public sealed class SectionWindowTests : IDisposable
{
    private readonly WindowLab _lab = new();

    public SectionWindowTests()
    {
        Assert.True(_lab.Map.Editor.ExecuteJson(_lab.Map.Session, """{"op":"create_box","name":"crate","min":[-2,0,-2],"max":[2,4,2]}""").Ok);
        _lab.Frame(6);
    }

    public void Dispose()
    {
        _lab.Dispose();
    }

    private ViewSection? Of(string view)
    {
        return _lab.Map.State.Views[view].Section;
    }

    private static System.Numerics.Vector2 Over(MapPane pane, float x, float y)
    {
        return new System.Numerics.Vector2(pane.Position.X + x, pane.Position.Y + y);
    }

    [Fact]
    public void TheKeyCutsTheViewUnderTheMouse_AndMakesItWholeAgain()
    {
        _lab.Move(Over(_lab.Map.State.Panes["1"], 150, 150));
        _lab.Press(Key.C, ImGuiNET.ImGuiKey.C);
        Assert.Equal(new ViewSection(Vector3.UnitY, 2), Of("1")); // From above, through the middle.
        Assert.All(new[] { "2", "3", "4" }, view => Assert.Null(Of(view)));
        _lab.Map.Section!.Set("1", Of("1")!.Value.At(1));
        _lab.Press(Key.C, ImGuiNET.ImGuiKey.C);
        Assert.Null(Of("1"));
        _lab.Press(Key.C, ImGuiNET.ImGuiKey.C);
        Assert.Equal(1, Of("1")!.Value.Position); // Where it was.
        _lab.Frame(3);
        Assert.Equal(Of("1"), MapViews.From(_lab.Layout.StateOf(MapViews.PanelOf("1"))).Section);
    }

    [Fact]
    public void AViewThatIsNotShownStaysWhole()
    {
        _lab.Map.State.Panes.Clear(); // As when a panel with a script fills the window.
        _lab.Map.Section!.Toggle("1");
        Assert.Null(Of("1"));
    }

    [Fact]
    public void DraggingMovesThePlaneOnTheGrid_AndIsOneChangeOfTheLayout()
    {
        _lab.Map.Session.Grid = _lab.Map.Session.Grid with { Size = 0.5f, Snap = true };
        _lab.Map.Section!.Set("3", new ViewSection(Vector3.UnitY, 2));
        _lab.Frame(4);
        var changes = _lab.Layout.Version;
        // The ends of the line are a little outside of the level.
        var end = new Vector3(-2.13f, 2, 0);
        var (from, to) = (_lab.On("3", end), _lab.On("3", end + new Vector3(0, 0.9f, 0)));
        _lab.Drag(from, to);
        _lab.Frame(2);
        Assert.Equal(3, Of("3")!.Value.Position);
        Assert.Equal(changes + 1, _lab.Layout.Version);
        Assert.Empty(_lab.Map.Session.Selection.Objects);
        Assert.Equal(4, _lab.Map.Document.BoundsOf(_lab.Map.Document.FindByName("crate").Single())!.Value.Max.Y);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    public void ThePlaneCannotBeDraggedOutOfTheLevel_ButOneThatIsThereCanComeBack(float y, float x)
    {
        _lab.Map.Session.Grid = _lab.Map.Session.Grid with { Size = 0.5f, Snap = true };
        var plane = ViewSection.Through(new Vector3(0, 2, 0), new Vector3(x, y, 0));
        _lab.Map.Section!.Set("1", plane);
        _lab.Frame(4);
        var pane = _lab.Map.State.Panes["1"];
        var highest = Vector3.Dot(new Vector3(2 * x, 4, 0), plane.Normal);
        var lowest = Vector3.Dot(new Vector3(-2 * x, 0, 0), plane.Normal);
        Drag(400);
        Assert.Equal(highest, Of("1")!.Value.Distance, 1e-3f);
        Drag(-8000);
        Assert.Equal(lowest, Of("1")!.Value.Distance, 1e-3f);

        // Somebody has put it there with numbers.
        _lab.Map.Section!.Set("1", plane with { Distance = highest + 5 });
        _lab.Frame(4);
        Drag(8000);
        Assert.Equal(highest + 5, Of("1")!.Value.Distance, 1e-3f);
        Drag(-8000);
        Assert.Equal(lowest, Of("1")!.Value.Distance, 1e-3f);

        void Drag(float by)
        {
            var at = Over(pane, _lab.Map.Corner!.WidthIn("1") + 20, 14);
            _lab.Drag(at, at + new System.Numerics.Vector2(by, 0));
            _lab.Frame(2);
        }
    }

    [Fact]
    public void InAViewStraightFromTheFront_ThePlateMovesIt_AndAClickOpensTheMenu()
    {
        _lab.Map.Session.Grid = _lab.Map.Session.Grid with { Size = 0.5f, Snap = true };
        _lab.Map.Section!.Set("1", new ViewSection(Vector3.UnitY, 2));
        _lab.Frame(4);
        var pane = _lab.Map.State.Panes["1"];
        var at = Over(pane, _lab.Map.Corner!.WidthIn("1") + 20, 14);
        _lab.Drag(at, at + new System.Numerics.Vector2(20, 0));
        _lab.Frame(2);
        Assert.Equal(3, Of("1")!.Value.Position);
        _lab.Click(at);
        Assert.Equal(3, Of("1")!.Value.Position);
        Assert.Empty(_lab.Map.Session.Selection.Objects);
    }

    [Fact]
    public void AnAgentSeesAndUsesTheMenu()
    {
        var panel = MapViews.PanelOf("2");
        _lab.Panels.Press(panel, "look.section.y");
        _lab.Frame(2);
        Assert.Equal((LevelAxis.Y, 2f), (Of("2")!.Value.Axis, Of("2")!.Value.Position));
        Assert.Equal(true, _lab.Panels.Read(panel).Controls.Single(control => control.Id == "look.section").Value);
        _lab.Panels.Press(panel, "look.section.flip");
        Assert.Equal(-1, Of("2")!.Value.Normal.Y);
        _lab.Panels.Press(panel, "look.hidden_lines");
        Assert.True(_lab.Map.State.Views["2"].ShowsHidden);
        Assert.DoesNotContain(_lab.Panels.Read(panel).Controls, control => control.Id.StartsWith("look.quality", StringComparison.Ordinal)); // Sketch is always the same.
        _lab.Panels.Press(panel, "look.materials");
        _lab.Frame(2);
        _lab.Panels.Press(panel, "look.quality.quick");
        Assert.Equal(PictureQuality.Quick, _lab.Map.State.Views["2"].Quality);
        _lab.Panels.Press(panel, "look.exposure.more");
        _lab.Panels.Press(panel, "look.exposure.more");
        Assert.Equal(1f, _lab.Map.State.Views["2"].Exposure);
        _lab.Panels.Press(panel, "look.exposure.usual");
        Assert.Null(_lab.Map.State.Views["2"].Exposure);
        _lab.Panels.Press(panel, "look.section");
        Assert.Null(Of("2"));
        Assert.Equal(CommandStatus.Success, _lab.Ask("map-cut", new { view = "2", across = "z", at = 1 }).Status);
        _lab.Frame(2);
        Assert.Equal((LevelAxis.Z, 1f), (Of("2")!.Value.Axis, Of("2")!.Value.Position));
    }

    [Fact]
    public void APlaneGoesAlongAPickedFace()
    {
        var map = _lab.Map;
        var crate = map.Document.IdOf(map.Document.FindByName("crate").Single());
        _lab.Frame();
        var top = map.Scene.Find(crate)!.Faces.First(face => face.Normal.Y > 0.9f);
        map.Session.Selection = new LevelSelection([crate], [ElementPicker.FaceOf(map.Scene.Find(crate)!, Array.IndexOf(map.Scene.Find(crate)!.Faces, top)).A], [], []) { Editing = ElementKind.Faces };
        _lab.Frame(2);
        _lab.Panels.Press(MapViews.PanelOf("2"), "look.section.face");
        Assert.Equal(new ViewSection(Vector3.UnitY, 4), Of("2"));
    }
}
