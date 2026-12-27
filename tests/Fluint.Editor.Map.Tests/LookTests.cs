//
// LookTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Reflection;
using System.Runtime.CompilerServices;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Graphics.API;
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

/// <summary>What the renderer does with looks, with a graphics card that draws nothing. That the pictures are right is checked by the tool Fluint.Editor.Map.Speed.</summary>
public sealed class LookTests : IDisposable
{
    private const string Good = "out_color = vec4(1.0);";

    private readonly List<(string Look, string Problem)> _failed = [];
    private readonly MapDriver _map = new();
    private readonly Palette _palette = new(new ThemeValues());
    private readonly MapRenderer _renderer;
    private List<ViewLookEntry> _looks;
    private StableId _inside;
    private int _shaders;

    public LookTests()
    {
        _looks = [.. ViewLooks.Among(_map.Host.Packet.GetInstances()), new ViewLookEntry(new ViewLookAttribute(ViewLooks.Materials, "Render", 0) { IsFinished = true }, new MaterialsLook())];
        var graphics = Compiler.Around(new ThemeTests.FakeGraphics().Factory, text =>
        {
            _shaders++;
            if (text.Contains("nonsense"))
            {
                throw new InvalidOperationException("line 1: nonsense is not known");
            }
        });
        _renderer = new MapRenderer(graphics, _map.Host.Packet.GetSingleton<IMaterialPalette>(), _palette, null, _map.Host.Packet.GetSingleton<IMaterials>(), _map.Host.Packet.GetSingleton<ILevelLights>())
        {
            Looks = () => _looks, Failed = (look, exception) => _failed.Add((look.Name, exception.Message))
        };
    }

    public void Dispose()
    {
        _renderer.Dispose();
        _map.Dispose();
    }

    private void Update(params StableId[] selection)
    {
        _map.Frame();
        _renderer.Update(_map.Map.Scene, _palette, selection, [], StableId.None, inside: _inside);
    }

    private int Draw(string look, LevelView view = LevelView.Perspective)
    {
        var before = _renderer.Work.Views;
        Assert.NotNull(_renderer.Draw(_map.Map.ViewOf(_map.Of(view))!, new Vector2(1, 1), 1, look));
        return _renderer.Work.Views - before;
    }

    private void Add(string name, Action<IViewFrame> draw)
    {
        _looks = [.. _looks, new ViewLookEntry(new ViewLookAttribute(name, name, 100), new TestLook(draw))];
    }

    [Fact]
    public void AllLooksDrawEverythingThereCanBe()
    {
        Assert.Equal(["sketch", "colours", "solid", "lines", "wireframe", "xray", "blueprint", "materials"], _looks.Select(look => look.Name));
        DrawAll(); // Nothing is in the level.
        _map.Box("a", Vector3.Zero, Vector3.One);
        _map.Box("b", new Vector3(1, 0, 0), new Vector3(2, 1, 1));
        DrawAll();
        var a = _map.Map.Scene.Objects.Single(item => item.Name == "a").Id;
        DrawAll(a);
        var group = _map.Host.Editor.ExecuteJson(_map.Session, """{"op":"group","objects":["a"],"name":"g"}""");
        Assert.True(group.Ok, group.Error?.Message);
        _inside = group.Created.Single(item => item.Kind == LevelObjectKind.Group).Id;
        DrawAll(a);
        Assert.Empty(_failed);
        return;

        void DrawAll(params StableId[] selection)
        {
            Update(selection);
            foreach (var look in _looks)
            {
                foreach (var view in Enum.GetValues<LevelView>())
                {
                    Draw(look.Name, view);
                }
            }
        }
    }

    [Fact]
    public void EveryCopyCountsForACrowd()
    {
        var isCrowded = false;
        Add("asking", frame => isCrowded = frame.IsCrowded);
        _map.Box("a", Vector3.Zero, Vector3.One);
        Update();
        Draw("asking");
        Assert.False(isCrowded);
        Assert.Equal(1, _renderer.Geometry.Pieces);

        _map.Do("""{"op":"repeat","objects":["a"],"kind":"grid","count":100,"count_z":100,"step":[2,0,2],"name":"many"}""");
        _map.Box("b", new Vector3(0, 5, 0), new Vector3(1, 6, 1));
        _map.Do("""{"op":"repeat","objects":["b"],"kind":"grid","count":100,"count_z":100,"step":[2,0,2],"name":"more"}""");
        _map.Box("c", new Vector3(0, 9, 0), new Vector3(1, 10, 1));
        Patient.Until(() => _renderer.Geometry.Pieces == 20_001, () => Update());
        Draw("asking");
        Assert.True(isCrowded);
    }

    [Fact]
    public void AViewThatDoesNotChangeIsNotDrawnAgain_AndItsShadersAreMadeOnce()
    {
        _map.Box("a", Vector3.Zero, Vector3.One);
        Update();
        Draw(ViewLooks.Materials);
        foreach (var look in _looks)
        {
            Update();
            Assert.Equal(1, Draw(look.Name));
            var shaders = _shaders;
            Update();
            Assert.Equal(0, Draw(look.Name));
            Draw(ViewLooks.Materials);
            Draw(look.Name);
            Assert.Equal(shaders, _shaders);
        }
    }

    [Fact]
    public void ShadowsAreDrawnWhenTheLevelChanges_AndNotWhenTheCameraMoves()
    {
        _map.Box("a", Vector3.Zero, Vector3.One);
        Update();
        Draw("solid");
        Assert.Equal(0, _renderer.Light.Drawn); // Nobody has asked for them.
        Draw(ViewLooks.Materials);
        Assert.Equal(1, _renderer.Light.Drawn);
        Look(new Vector3(9, 5, 9));
        Assert.Equal((1, 1), (Draw(ViewLooks.Materials), _renderer.Light.Drawn));
        Draw(ViewLooks.Materials, LevelView.Top);
        Assert.Equal(1, _renderer.Light.Drawn); // One for all views.

        _map.Box("b", new Vector3(3, 0, 0), new Vector3(4, 1, 1));
        Update();
        Draw(ViewLooks.Materials);
        Assert.Equal(2, _renderer.Light.Drawn);

        // A large level has finer ones near the camera, and they go along only when it has come far enough.
        _map.Box("far", new Vector3(300, 0, 0), new Vector3(301, 1, 1));
        Update();
        Draw(ViewLooks.Materials);
        Assert.Equal(4, _renderer.Light.Drawn);
        Look(new Vector3(9.05f, 5, 9));
        Draw(ViewLooks.Materials);
        Assert.Equal(4, _renderer.Light.Drawn);
        Look(new Vector3(69, 5, 9));
        Draw(ViewLooks.Materials);
        Assert.Equal(5, _renderer.Light.Drawn);
        Assert.Empty(_failed);

        void Look(Vector3 from)
        {
            _map.Map.Session.Cameras[LevelView.Perspective.Id()] = new LevelCamera(from, from + new Vector3(-1, -0.5f, -1), 50) { View = LevelView.Perspective };
        }
    }

    [Fact]
    public void ShadowsOfLampsAreDrawnWhenTheLevelOrALampChanges_ForAllOfThem()
    {
        _map.Box("a", Vector3.Zero, Vector3.One);
        Do("lamp", 3);
        Update();
        Draw(ViewLooks.Materials);
        Assert.Equal(2, _renderer.Light.Drawn); // That of the sun and that of the lamp.
        Assert.Equal((0, 0), (Draw(ViewLooks.Materials), _renderer.Light.Drawn - 2));
        Draw(ViewLooks.Materials, LevelView.Top);
        Assert.Equal(2, _renderer.Light.Drawn); // One for all views.

        Assert.True(_map.Host.Editor.ExecuteJson(_map.Session, """{"op":"translate","objects":["lamp"],"by":[0.5,0,0]}""").Ok);
        Update();
        Draw(ViewLooks.Materials);
        Assert.Equal(4, _renderer.Light.Drawn);

        // The strongest ones come first, and moving the camera away from all of them changes nothing.
        for (var i = 0; i < LampPictures.Large + 2; i++)
        {
            Do($"more-{i}", i + 5);
        }

        Update();
        Draw(ViewLooks.Materials);
        Assert.Equal(6, _renderer.Light.Drawn);
        _map.Map.Session.Cameras[LevelView.Perspective.Id()] = new LevelCamera(new Vector3(9, 5, 9), Vector3.Zero, 50) { View = LevelView.Perspective };
        Assert.Equal((1, 6), (Draw(ViewLooks.Materials), _renderer.Light.Drawn));
        Assert.Empty(_failed);

        void Do(string name, float intensity)
        {
            var result = _map.Host.Editor.ExecuteJson(_map.Session, FormattableString.Invariant($$$"""{"op":"create_entity","name":"{{{name}}}","class":"light","position":[3,3,3],"properties":{"intensity":{{{intensity}}}}}"""));
            Assert.True(result.Ok, result.Error?.Message);
        }
    }

    [Fact]
    public void WhenPicturesTakeTooLongTheyGetSimplerByThemselves_ButNotWhenSomebodyHasChosen()
    {
        var (seen, pause) = (PictureQuality.Automatic, 0);
        _looks = [.. _looks, new ViewLookEntry(new ViewLookAttribute("slow", "Slow", 100) { IsFinished = true }, new TestLook(frame =>
        {
            seen = frame.Quality;
            Thread.Sleep(pause);
            frame.DrawFaces(new FacePass { Shader = Good });
        }))];
        _map.Box("a", Vector3.Zero, Vector3.One);
        Update();
        Move(PictureQuality.Automatic);
        Assert.Equal(PictureQuality.Balanced, seen);

        pause = 35;
        Move(PictureQuality.Best);
        Assert.Equal(PictureQuality.Best, seen);
        Move(PictureQuality.Automatic);
        Assert.Equal(PictureQuality.Quick, seen);

        // Going back would make it slow again at once.
        pause = 0;
        Move(PictureQuality.Automatic);
        Assert.Equal(PictureQuality.Quick, seen);

        void Move(PictureQuality quality)
        {
            for (var i = 0; i < 60; i++)
            {
                _map.Map.Session.Cameras[LevelView.Perspective.Id()] = new LevelCamera(new Vector3(9 + i * 0.01f, 5, 9), Vector3.Zero, 50) { View = LevelView.Perspective };
                _renderer.Draw(_map.Map.ViewOf(LevelView.Perspective.Id())!, new Vector2(1, 1), 1, "slow", quality: quality);
            }
        }
    }

    [Fact]
    public void AStillViewIsRefinedUntilItIsDone_AndPointingAtSomethingDoesNotBeginAgain()
    {
        var rounds = new List<int>();
        Add("asking", frame =>
        {
            rounds.Add(frame.Round);
            frame.Refine(4);
            frame.DrawFaces(new FacePass { Shader = Good });
        });
        _map.Box("a", Vector3.Zero, Vector3.One);
        Update();
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(i == 0 ? 1 : 0, Draw("asking")); // It counts as one picture.
            Assert.Equal(i < 3, _renderer.IsRefining(LevelView.Perspective.Id()));
        }

        Assert.Equal([0, 1, 2, 3], rounds);
        Update(_map.Map.Scene.Objects.Single(item => item.Name == "a").Id);
        Draw("asking");
        Draw("asking");
        Assert.Equal([0, 1, 2, 3, 3], rounds);

        _map.Map.Session.Cameras[LevelView.Perspective.Id()] = new LevelCamera(new Vector3(9, 5, 9), Vector3.Zero, 50) { View = LevelView.Perspective };
        Draw("asking");
        Assert.Equal([0, 1, 2, 3, 3, 0], rounds);
    }

    [Fact]
    public void TheSkyIsCalculatedWhenTheSunOrTheAirChanges_AndLooksAtTheLevelWhenThatChanges()
    {
        _map.Box("a", Vector3.Zero, Vector3.One);
        Do("""{"op":"create_entity","name":"sun","class":"sun","position":[0,9,0],"rotation":[-50,35,0]}""");
        Do("""{"op":"create_entity","name":"sky","class":"sky","position":[2,9,0]}""");
        Draw(ViewLooks.Materials);
        Assert.Equal((1, 2), (_renderer.Light.Skies, _renderer.Light.Drawn)); // One picture for the sun, and one for all that the sky sees.
        Assert.Empty(_failed);

        Do("""{"op":"create_box","name":"b","min":[3,0,0],"max":[4,1,1]}""");
        Draw(ViewLooks.Materials);
        Assert.Equal((1, 4), (_renderer.Light.Skies, _renderer.Light.Drawn));

        // Only the height of the sun counts. The picture is turned to it.
        Do("""{"op":"rotate","objects":["sun"],"axis":"y","degrees":40}""");
        Draw(ViewLooks.Materials);
        Assert.Equal(1, _renderer.Light.Skies);
        Do("""{"op":"create_entity","name":"mist","class":"mist","position":[0,0,0]}""");
        Do("""{"op":"set_entity","objects":["sky"],"set":{"haze":4}}""");
        foreach (var view in Enum.GetValues<LevelView>())
        {
            Draw(ViewLooks.Materials, view);
        }

        Assert.Equal(2, _renderer.Light.Skies);
        Assert.Empty(_failed);

        void Do(string operation)
        {
            var result = _map.Host.Editor.ExecuteJson(_map.Session, operation);
            Assert.True(result.Ok, result.Error?.Message);
            Update();
        }
    }

    [Fact]
    public void ViewsThatSeeOtherLampsDoNotTakeTheShadowsFromEachOther()
    {
        _map.Box("a", Vector3.Zero, Vector3.One);
        for (var i = 0; i < LookShaders.MostLamps + 8; i++)
        {
            var result = _map.Host.Editor.ExecuteJson(_map.Session, FormattableString.Invariant($$$"""{"op":"create_entity","name":"lamp-{{{i}}}","class":"light","position":[{{{i * 10}}},3,3]}"""));
            Assert.True(result.Ok, result.Error?.Message);
        }

        Update();
        Look(0);
        Look(230);
        var drawn = _renderer.Light.Drawn;
        Look(0);
        Look(230);
        Assert.Equal(drawn, _renderer.Light.Drawn);
        Assert.Empty(_failed);

        void Look(float x)
        {
            _map.Map.Session.Cameras[LevelView.Top.Id()] = new LevelCamera(new Vector3(x, 0, 0), new Vector3(x, 0, 0), 0.05f) { View = LevelView.Top };
            Assert.Equal(1, Draw(ViewLooks.Materials, LevelView.Top));
        }
    }

    [Fact]
    public void AFinishedPictureShowsTheSelection_AndHasNoAreasForTheGame()
    {
        var forms = _map.Host.Packet.GetInstances().OfType<IEntityCatalog>().SelectMany(catalog => catalog.Forms).ToList();
        _map.Map.FormOf = name => forms.Find(form => form.ClassName == name);
        _map.Box("a", Vector3.Zero, Vector3.One);
        _map.Box("area", new Vector3(5, 0, 0), new Vector3(6, 1, 1));
        Update();
        var a = _map.Map.Scene.Objects.Single(item => item.Name == "a").Id;
        Assert.Equal((1, 1), (Draw(ViewLooks.Materials), Draw("solid", LevelView.Front)));
        Update(a);
        Assert.Equal((1, 1), (Draw(ViewLooks.Materials), Draw("solid", LevelView.Front)));
        Assert.Equal((0, 0), (Draw(ViewLooks.Materials), Draw("solid", LevelView.Front)));

        Assert.Equal(6, _renderer.Geometry.SolidBounds!.Value.Max.X);
        Assert.True(_map.Host.Editor.ExecuteJson(_map.Session, """{"op":"set_entity","objects":["area"],"class":"trigger"}""").Ok);
        Update(a);
        Assert.Equal(1, _renderer.Geometry.SolidBounds!.Value.Max.X); // It throws no shadow either.
        Assert.Equal(1, Draw(ViewLooks.Materials));
    }

    [Fact]
    public void GlassIsDrawnByItself_AndNeedsNothingWhenThereIsNone()
    {
        Assert.Equal([LookFaces.Solid, LookFaces.SeeThrough], MaterialsLook.Faces.Select(pass => pass.Which));
        _map.Host.Project.Write("materials/glass.material", """{"fluint_material": 1, "surface": {"transparency": 0.8}}"""u8.ToArray());
        _map.Box("a", Vector3.Zero, Vector3.One);
        Update();
        Assert.False(_renderer.Geometry.HasSeeThrough);
        Assert.True(_map.Host.Editor.ExecuteJson(_map.Session, """{"op":"set_material","objects":["a"],"material":"glass"}""").Ok);
        Update();
        Assert.True(_renderer.Geometry.HasSeeThrough);
        Assert.Equal(1, Draw(ViewLooks.Materials));
    }

    [Fact]
    public void ALookThatAsksForTheTimeIsDrawnAlways()
    {
        Add("moving", frame => frame.DrawScreen(new ScreenPass { Name = "time", Shader = Good, Values = [new Vector4(frame.Time)] }));
        Update();
        Assert.Equal((1, 1), (Draw("moving"), Draw("moving")));
    }

    [Fact]
    public void ALookThatFailsOrDoesNotCompile_ShowsThePlainOne_AndIsReportedOnce()
    {
        Add("failing", _ => throw new InvalidOperationException("no"));
        Add("wrong", frame => frame.DrawFaces(new FacePass { Name = "faces", Shader = "nonsense" }));
        _map.Box("a", Vector3.Zero, Vector3.One);
        Update();
        foreach (var name in (string[])["failing", "wrong"])
        {
            Assert.Equal(1, Draw(name));
            Assert.Equal(0, Draw(name));
            Assert.Equal(0, Draw(ViewLooks.Plain)); // It is that picture already.
            Assert.True(_renderer.IsCovering(LevelView.Perspective.Id()));
            Draw("wireframe");
        }

        Update();
        Draw("failing");
        Assert.Equal(["failing", "wrong"], _failed.Select(failed => failed.Look));
        Assert.Contains("nonsense is not known", _failed[1].Problem);
    }

    [Fact]
    public void ALookCanGoAwayWhileItIsShown_AndComeBack()
    {
        Update();
        Assert.Equal(1, Draw("solid"));
        var solid = _looks.Single(look => look.Name == "solid");
        _looks = [.. _looks.Where(look => look != solid)];
        Update();
        Assert.Equal((1, 0), (Draw("solid"), Draw("solid")));
        _looks = [.. _looks, solid];
        Update();
        Assert.Equal(1, Draw("solid"));
        Assert.Empty(_failed);
    }

    [Fact]
    public void ANewVersionOfABrokenLookIsTriedAgain_AndTheOldOneIsNotKept()
    {
        var old = AddBroken();
        Update();
        Draw("mine");
        Assert.Single(_failed);

        Repair();
        Update();
        Assert.Equal(1, Draw("mine"));
        Assert.Single(_failed);
        for (var i = 0; i < 10 && old.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(old.IsAlive);
    }

    // On its own, so that no hidden local variable of the test holds the look.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference AddBroken()
    {
        Add("mine", _ => throw new InvalidOperationException("no"));
        return new WeakReference(_looks[^1].Look);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Repair()
    {
        _looks = [.. _looks.Where(look => look.Name != "mine")];
        Add("mine", frame => frame.DrawFaces(new FacePass { Name = "faces", Shader = Good }));
    }

    [Fact]
    public void EvenTheMaterialsCanBeReplacedByALookThatFails()
    {
        _looks = [.. _looks.SkipLast(1)];
        Add(ViewLooks.Materials, _ => throw new InvalidOperationException("no"));
        Update();
        Assert.Equal((1, 0), (Draw(ViewLooks.Materials), Draw(ViewLooks.Materials)));
        Assert.Single(_failed);
    }

    [Fact]
    public void EveryViewHasItsOwnLook()
    {
        Update();
        Assert.Equal((1, 1), (Draw("solid", LevelView.Top), Draw("wireframe", LevelView.Front)));
        Assert.Equal((0, 0), (Draw("solid", LevelView.Top), Draw("wireframe", LevelView.Front)));
        Assert.Equal((true, false), (_renderer.IsCovering(LevelView.Top.Id()), _renderer.IsCovering(LevelView.Front.Id())));
    }

    [Fact]
    public void AClickOnTheSameSpotSelectsWhatIsBehind()
    {
        _map.Box("front", new Vector3(0, 0, 2), new Vector3(2, 2, 3));
        _map.Box("behind", new Vector3(0, 0, 0), new Vector3(2, 2, 1));
        foreach (var look in (string[])["xray", "wireframe", "blueprint"])
        {
            _map.Map.State.Views["3"] = new MapViewInfo(LevelView.Front, look);
            _map.Session.Selection = LevelSelection.Empty;
            _map.Frame(40);
            _map.Click(LevelView.Front, new Vector3(1.3f, 1.3f, 0));
            Assert.Equal(["front"], _map.Selected());
            _map.Frame(40);
            _map.Click(LevelView.Front, new Vector3(1.3f, 1.3f, 0));
            Assert.Equal(["behind"], _map.Selected());
        }
    }

    [Fact]
    public void WithoutTheModuleOfTheLooks_AllViewsCanStillBeWorkedIn()
    {
        _looks = [_looks[^1]];
        var choice = new LookChoice(_map.Map, () => _looks);
        Assert.Equal((ViewLooks.Plain, false), (choice.ShownIn(LevelView.Top.Id()), choice.IsFinished(LevelView.Top.Id())));
        choice.Next(LevelView.Top.Id());
        Update();
        Assert.Equal(1, Draw("lines", LevelView.Top));
        Assert.Empty(_failed);
    }

    [Fact]
    public void AReportedLookIsNamedInTheState_UntilANewVersionComes()
    {
        Add("mine", _ => { });
        var choice = new LookChoice(_map.Map, () => _looks);
        choice.Choose(LevelView.Top.Id(), "mine");
        choice.Report(_looks[^1], new InvalidOperationException("no"));
        choice.Follow();
        Assert.Equal((ViewLooks.Plain, "no"), (choice.ShownIn(LevelView.Top.Id()), _map.Map.State.LookProblems["mine"]));
        Assert.Contains("no", _map.Map.Message.Text);
        Assert.True(_map.Map.Message.IsProblem);

        _looks = [.. _looks.SkipLast(1)];
        Add("mine", _ => { });
        choice.Follow();
        Assert.Equal("mine", choice.ShownIn(LevelView.Top.Id()));
        Assert.Empty(_map.Map.State.LookProblems);
    }

    private sealed class TestLook(Action<IViewFrame> draw) : IViewLook
    {
        public void Draw(IViewFrame frame)
        {
            draw(frame);
        }
    }

    /// <summary>A graphics card that reads the shaders it is given.</summary>
    internal class Compiler : DispatchProxy
    {
        private IGraphicsFactory _inner = null!;
        private Action<string> _read = null!;

        public static IGraphicsFactory Around(IGraphicsFactory inner, Action<string> read)
        {
            var factory = Create<IGraphicsFactory, Compiler>();
            ((Compiler)(object)factory)._inner = inner;
            ((Compiler)(object)factory)._read = read;
            return factory;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IGraphicsFactory.CreateShader))
            {
                _read(args!.OfType<string>().First());
            }

            return method.Invoke(_inner, args);
        }
    }
}

/// <summary>Choosing looks in the whole window.</summary>
[Collection("ImGui")]
public sealed class LookWindowTests : IDisposable
{
    private readonly WindowLab _lab = new();

    public void Dispose()
    {
        _lab.Dispose();
    }

    private static System.Numerics.Vector2 Over(MapPane pane, float x, float y)
    {
        return new System.Numerics.Vector2(pane.Position.X + x, pane.Position.Y + y);
    }

    [Fact]
    public void TheArrowInTheCornerOpensTheMenu_AndDoesNothingElse()
    {
        Assert.True(_lab.Map.Editor.ExecuteJson(_lab.Map.Session, """{"op":"create_box","name":"crate","min":[0,0,0],"max":[1,1,1]}""").Ok);
        _lab.Map.Session.Selection = LevelSelection.Of(_lab.Map.Document.FindByName("crate").Select(_lab.Map.Document.IdOf));
        _lab.Frame(6);
        var pane = _lab.Map.State.Panes["1"];
        var arrow = _lab.Map.Corner!.WidthIn("1") - 6;
        _lab.Click(Over(pane, arrow, 14));
        Assert.Single(_lab.Map.Session.Selection.Objects); // A click into the empty view would have ended it.
        Assert.All(_lab.Map.State.Views.Values, view => Assert.Null(view.Look));

        // The menu is below the mouse: the seven directions, then the looks behind one line.
        var line = 26 + 8 + 7 * (ImGuiNET.ImGui.GetTextLineHeight() + 8) + 9 + 6;
        _lab.Click(Over(pane, arrow + 20, line));
        _lab.Click(Over(pane, arrow + 280, line));
        Assert.Equal(ViewLooks.Materials, _lab.Map.State.LookOf(LevelView.Top.Id()));
        Assert.Equal(ViewLooks.Lines, _lab.Map.State.LookOf(LevelView.Front.Id()));
        Assert.Single(_lab.Map.Session.Selection.Objects);
    }

    [Fact]
    public void TheKeyGivesTheViewUnderTheMouseTheNextLook()
    {
        var names = ViewLooksOf();
        var pane = _lab.Map.State.Panes["4"];
        _lab.Move(Over(pane, 100, 100));
        for (var i = 1; i <= names.Length; i++)
        {
            _lab.Press(Layer.Input.Key.L, ImGuiNET.ImGuiKey.L);
            Assert.Equal(names[(Array.IndexOf(names, ViewLooks.Lines) + i) % names.Length], _lab.Map.State.LookOf(LevelView.Left.Id()));
        }

        Assert.Equal("4", Assert.Single(_lab.Map.State.Views, view => view.Value.Look != null).Key);
    }

    [Fact]
    public void AnAgentSeesAndUsesTheMenu()
    {
        var panel = MapViews.PanelOf("2");
        Assert.Equal(true, _lab.Panels.Read(panel).Controls.Single(control => control.Id == "look.sketch").Value);
        Assert.Null(_lab.Panels.Read(panel).Controls.Single(control => control.Id == "look.xray").Value);
        _lab.Panels.Press(panel, "look.xray");
        Assert.Equal("xray", _lab.Map.State.LookOf(LevelView.Perspective.Id()));
    }

    [Fact]
    public void TwoViewsOfOneDirectionHaveTheirOwnLooks_WhichBelongToTheLayout()
    {
        var states = new AreaWindowTests.Kept();
        using (var lab = new WindowLab(states: states))
        {
            lab.Window.Looks.Choose("2", "xray");
            lab.Layout.Split("map.view#2", PanelSide.Right, null, "You");
            lab.Frame(6);
            Assert.Equal("xray", lab.Map.State.LookOf("5")); // It begins like the other half.
            lab.Window.Looks.Choose("5", "sketch");
            lab.Frame(2);
            Assert.Equal(("xray", "sketch"), (lab.Map.State.LookOf("2"), lab.Map.State.LookOf("5")));

            // Turned, it keeps what was chosen. One without a choice has the usual one of its direction.
            lab.Layout.Show("map.view#5", "map.view:back", "You");
            lab.Layout.Show("map.view#1", "map.view:3d", "You");
            lab.Frame(2);
            Assert.Equal(("sketch", ViewLooks.Spatial), (lab.Map.State.LookOf("5"), lab.Map.State.LookOf("1")));
            Assert.Equal(CommandStatus.Success, lab.Ask("map-look", new { view = "front", look = "wireframe" }).Status);
            Assert.Contains("claude", lab.Layout.LastChange!.Text);
        }

        using var next = new WindowLab(states: states);
        Assert.Equal(["sketch", "xray", "wireframe", "lines", "sketch"], new[] { "1", "2", "3", "4", "5" }.Select(next.Map.State.LookOf));
    }

    private string[] ViewLooksOf()
    {
        return [.. _lab.Window.Looks.All.Select(look => look.Name)];
    }
}
