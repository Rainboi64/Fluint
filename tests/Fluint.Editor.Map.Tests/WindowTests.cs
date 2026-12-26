//
// WindowTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using System.Runtime.InteropServices;
using Fluint.Editor.Map.Panels;
using Fluint.Layer.Approvals;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Xunit;
using V3 = Fluint.Layer.Mathematics.Vector3;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Tests;

/// <summary>The whole window with its panels: who gets the mouse and the keys, and what the panels do to the level.</summary>
[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public sealed class WindowTests : IDisposable
{
    private const string Agent = "claude";

    private readonly ApprovalPromptTests.Questions _approvals = new();
    private readonly WindowLab _lab;

    public WindowTests()
    {
        _lab = new WindowLab(_approvals);
    }

    // The panels at the sides, by their distance from the edge of the window.
    private static Vector2 InObjects => new(120, 0);

    private MapController Map => _lab.Map;

    private LevelSession Session => Map.Session;

    public void Dispose()
    {
        _lab.Dispose();
    }

    [Fact]
    public void AClickOnWhoIsHereFollowsThemOrHidesThem()
    {
        var place = new Vector2(1600 - 30, 15);
        Assert.Equal("Points at 1 2 3: stairs here?.", _lab.Ask("level-point", new { at = (float[])[1, 2, 3], note = "stairs here?" }).Message);
        _lab.Frame(3);
        Assert.Equal("claude", Assert.Single(Map.Others.All).Name);

        _lab.Click(place);
        _lab.Find(place.X - 20, 30, 80, () => ImGui.IsAnyItemHovered());
        _lab.Down();
        _lab.Up();
        Assert.Same(Map.Others.All[0].Work, Map.State.Others.Following);

        _lab.Click(place);
        var first = _lab.Find(place.X - 20, 30, 80, () => ImGui.IsAnyItemHovered());
        _lab.Move(first + new Vector2(0, 26));
        _lab.Down();
        _lab.Up();
        Assert.True(Map.State.Others.AreHidden);
        Assert.Null(Map.State.Others.Following);
    }

    private void Box(string name, V3 min, V3 max)
    {
        var result = Map.Editor.ExecuteJson(Session, LevelJson.Serialize(new { op = "create_box", name, min, max }));
        Assert.True(result.Ok, result.Error?.Message);
        _lab.Frame(2);
    }

    private StableId Find(string name)
    {
        return Map.Scene.Objects.Single(item => item.Name == name).Id;
    }

    private LevelBounds BoundsOfCrate()
    {
        return Map.Document.BoundsOf(Assert.Single(Map.Document.FindByName("crate")))!.Value;
    }

    private void Select(params string[] names)
    {
        Session.Selection = LevelSelection.Of(names.Select(Find));
        _lab.Frame(6);
    }

    private string[] Selected()
    {
        return [.. Session.SelectedObjects().Select(Map.Document.NameOf)];
    }

    private PanelControl Control(string panel, string start)
    {
        return _lab.Panels.Read(panel).Controls.First(control => control.Id?.StartsWith(start, StringComparison.Ordinal) == true);
    }

    private Vector2 Row(string name)
    {
        // Pressing the rows from the top until it is the right one finds it without knowing how high a row is.
        for (var y = 44f; y < 454; y += 8)
        {
            _lab.Click(InObjects with { Y = y });
            if (Selected() is [var only] && only == name)
            {
                return InObjects with { Y = y + 4 };
            }
        }

        throw new InvalidOperationException($"No row {name}.");
    }

    // The letters x, y, z in front of the numbers are what can be dragged. The first one is the x of the position.
    private Vector2 FirstLetter()
    {
        for (var x = 1290f; x < 1400; x += 6)
        {
            for (var y = 110f; y < 600; y += 6)
            {
                ImGui.GetIO().AddMousePosEvent(x, y);
                _lab.Frame(2);
                if (ImGui.GetMouseCursor() == ImGuiMouseCursor.ResizeEW && _lab.Window.Controller.Hovered.IsNone
                                                                        && Map.State.Panes.Values.All(pane => pane.Position.X + pane.Size.X < x - 10))
                {
                    return new Vector2(x + 3, y + 3);
                }
            }
        }

        throw new InvalidOperationException("Nothing in Details can be dragged.");
    }

    [Fact]
    public void TheWorkspacesShowTheirPanels()
    {
        Assert.Equal(["views", "map", "modelling"], _lab.Layout.Workspaces.Select(workspace => workspace.Id));
        Assert.Equal("map", _lab.Layout.Workspace.Id);
        Assert.Equal(4, Map.State.Panes.Count);
        Assert.All(["map.objects", "map.details"], panel => Assert.True(_lab.Layout.IsOpen(panel)));
        Assert.True(Map.State.Panes[LevelView.Top.Id()].Position.X < Map.State.Panes[LevelView.Perspective.Id()].Position.X);
        Assert.True(Map.State.Panes[LevelView.Top.Id()].Position.Y < Map.State.Panes[LevelView.Front.Id()].Position.Y);

        _lab.Layout.Switch("modelling", Agent);
        _lab.Frame(6);
        var (view, place) = Assert.Single(Map.State.Panes);
        Assert.Equal(LevelView.Perspective.Id(), view);
        Assert.True(place.Size.X > 1000 && place.Position.X < 10, place.ToString());

        // The person is told, and one undo brings the four views back.
        Assert.Contains(Agent, Map.Message.Text);
        _lab.Layout.Undo("You");
        _lab.Frame(6);
        Assert.Equal(4, Map.State.Panes.Count);
    }

    [Fact]
    public void AFrameInWhichNothingHappens_AllocatesLittle()
    {
        for (var i = 0; i < 40; i++)
        {
            Box($"b{i}", new V3(i, 0, 0), new V3(i + 1, 1, 1));
        }

        _lab.Frame(200);
        var before = GC.GetAllocatedBytesForCurrentThread();
        _lab.Frame(100);
        var perFrame = (GC.GetAllocatedBytesForCurrentThread() - before) / 100;
        // About 93,000, of which the list of objects, which is as high as the window, has a third. Lists and texts that are made anew for every panel or row add up unnoticed; this is where it shows.
        Assert.True(perFrame < 110_000, $"{perFrame} bytes");
    }

    [Fact]
    public void AClickInAView_SelectsThere_AndAClickInAPanelDoesNot()
    {
        Box("crate", new V3(-1, 0, -1), new V3(1, 1, 1));
        Session.Selection = LevelSelection.Empty;
        _lab.Frame(2);
        _lab.Click(_lab.On(LevelView.Top, new V3(-1, 1, 0)));
        Assert.Equal(["crate"], Selected());

        _lab.Click(new Vector2(1500, 600)); // The free part of Details.
        Assert.Equal(["crate"], Selected());
    }

    [Fact]
    public void ObjectsSelectsAndHides_AndAgentsSeeTheSame()
    {
        Box("one", new V3(0, 0, 0), new V3(1, 1, 1));
        Box("two", new V3(2, 0, 0), new V3(3, 1, 1));
        Box("three", new V3(4, 0, 0), new V3(5, 1, 1));
        Row("two");
        Assert.True(Control("map.objects", $"object.{Find("two")}").IsSelected);

        _lab.Panels.Press("map.objects", $"object.{Find("three")}", RowAction.Add);
        Assert.Equal(["two", "three"], Selected());

        _lab.Panels.Press("map.objects", $"object.{Find("one")}", RowAction.Button);
        _lab.Frame(2);
        Assert.True(Map.Scene.Find(Find("one"))!.IsHidden);

        _lab.Panels.Set("map.objects", "search", "TW");
        Assert.Equal(["two"], _lab.Panels.Read("map.objects").Controls.Where(control => control.Kind == PanelControlKind.Row).Select(row => row.Label));
    }

    [Fact]
    public void AGroupOpens_WhenOneOfItsMembersIsSelectedInAView()
    {
        Box("one", new V3(0, 0, 0), new V3(1, 1, 1));
        Box("two", new V3(2, 0, 0), new V3(3, 1, 1));
        Select("one", "two");
        Map.Actions.Group();
        Session.Selection = LevelSelection.Empty;
        _lab.Frame(4);
        Assert.DoesNotContain(_lab.Panels.Read("map.objects").Controls, control => control.Label == "one");

        Select("one");
        Assert.Contains(_lab.Panels.Read("map.objects").Controls, control => control.Label == "one" && control.IsSelected);
    }

    [Fact]
    public void ADraggedNumberChangesTheLevelAtOnce_AndIsOneStep()
    {
        Box("crate", new V3(0, 0, 0), new V3(1, 1, 1));
        Select("crate");
        var steps = Session.History.Undo.Count;
        var letter = FirstLetter();
        _lab.Move(letter);
        _lab.Down();
        for (var i = 1; i <= 10; i++)
        {
            _lab.Move(letter + new Vector2(i * 5, 0));
        }

        var during = BoundsOfCrate();
        Assert.True(during.Min.X > 0.2f, during.ToString());
        Assert.Equal(new V3(1, 1, 1), during.Size);
        _lab.Up();
        Assert.Equal(steps + 1, Session.History.Undo.Count);

        Map.Actions.Undo();
        Assert.Equal(0, BoundsOfCrate().Min.X);
    }

    [Fact]
    public void ANumberDraggedBack_LeavesNoStep_AndNotOneLess()
    {
        Box("crate", new V3(0, 0, 0), new V3(1, 1, 1));
        Select("crate");
        var steps = Session.History.Undo.Count;
        var letter = FirstLetter();
        _lab.Drag(letter, letter + new Vector2(60, 0), letter, letter + new Vector2(40, 0), letter);
        Assert.Equal(0, BoundsOfCrate().Min.X);
        Assert.Equal(steps, Session.History.Undo.Count);
    }

    [Fact]
    public void EscClosesAMenu_AndTheBlockToolStays()
    {
        Map.State.Tool = "block";
        _lab.Frame(2);
        _lab.Click(new Vector2(24, 15));
        Assert.True(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel));
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.False(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel));
        Assert.Equal("block", Map.State.Tool);

        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.Equal("select", Map.State.Tool);
    }

    [Fact]
    public void KeysTypedIntoAField_DoNotReachTheLevel()
    {
        Box("crate", new V3(0, 0, 0), new V3(1, 1, 1));
        Select("crate");
        _lab.Click(InObjects with { Y = 50 });
        Assert.True(ImGui.GetIO().WantTextInput);
        ImGui.GetIO().AddInputCharactersUTF8("b");
        _lab.Press(Key.B, ImGuiKey.B);
        _lab.Press(Key.Delete, ImGuiKey.Delete);
        Assert.Equal("select", Map.State.Tool);
        Assert.NotEmpty(Map.Document.FindByName("crate"));
    }

    [Fact]
    public void DetailsFollowsABlockThatIsMovedWithAKey_AndCannotBeUsedMeanwhile()
    {
        Map.State.Tool = "block";
        _lab.Frame(2);
        _lab.Drag(_lab.On(LevelView.Top, new V3(0, 0, 0)), _lab.On(LevelView.Top, new V3(2, 0, 2)));
        Assert.Equal("block", Map.State.Tool); // Built, and still adjustable.
        var before = Control("map.details", "position").Value;

        _lab.Move(_lab.On(LevelView.Top, new V3(1, 0, 1)));
        _lab.Press(Key.G, ImGuiKey.G);
        Assert.True(Map.Transform.IsRunning);
        _lab.Move(_lab.On(LevelView.Top, new V3(4, 0, 1)));
        var during = Control("map.details", "position");
        Assert.NotEqual(before, during.Value);
        Assert.False(during.IsEnabled);

        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.Equal(before, Control("map.details", "position").Value);
    }

    // A menu begins where the mouse was. These are the middles of its lines with the font of the tests.
    private void Choose(Vector2 at, int line, int separators)
    {
        _lab.Click(at + new Vector2(30, 8 + 6 + line * 21 + separators * 9));
    }

    private static bool IsAnyOpen()
    {
        return ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup);
    }

    private void Type(string text)
    {
        ImGui.GetIO().AddInputCharactersUTF8(text);
        _lab.Frame(3);
    }

    [Fact]
    public void ARightClickMakesAPrefab_WhichIsOpenedByDoubleClick_AndLeftAgain()
    {
        Box("crate-1", new V3(-1, 0, -1), new V3(1, 1, 1));
        Session.Selection = LevelSelection.Empty;
        var steps = Session.History.Undo.Count;
        var at = _lab.On(LevelView.Top, new V3(-1, 1, 0));
        _lab.RightClick(at);
        Assert.Equal(["crate-1"], Selected());
        Assert.True(IsAnyOpen());

        const int makePrefab = 14;
        Choose(at, makePrefab, 4);
        Assert.True(_lab.Window.IsAsking);
        _lab.Press(Key.Enter, ImGuiKey.Enter);
        _lab.Frame(4);
        Assert.False(IsAnyOpen());
        Assert.Equal(["crate-1"], Selected());
        Assert.Equal("prefabs/crate.prefab", Map.Actions.SelectedPrefab);
        Assert.Equal(steps + 1, Session.History.Undo.Count);

        var level = Map.Document;
        _lab.DoubleClick(at);
        Assert.Equal((true, "prefabs/crate.prefab"), (Map.Document.IsPrefab, Map.Document.Path));
        Assert.Contains(level, _lab.Workspace.Documents);
        Assert.Contains("ring", string.Concat(_lab.Panels.Read("map.details").Controls.Select(control => control.Label)));

        // The way back is in the line at the top, before the name.
        for (var x = 40f; x < 120 && Map.Document != level; x += 10)
        {
            _lab.Click(new Vector2(x, 15));
        }

        Assert.Same(level, Map.Document);
        Assert.Equal(["crate-1"], Selected());
        Map.Actions.Undo();
        Assert.Null(Map.Actions.SelectedPrefab);
        Assert.Equal(steps, Session.History.Undo.Count);
    }

    [Fact]
    public void ATakenNameIsSaid_AndAnotherOneCanBeTyped()
    {
        Box("crate", new V3(-1, 0, -1), new V3(1, 1, 1));
        Select("crate");
        Assert.Null(Map.Actions.MakePrefab("crate"));
        Box("stone", new V3(3, 0, 3), new V3(4, 2, 4));
        Select("stone");
        var file = _lab.Project.Read("prefabs/crate.prefab");
        _lab.Window.Menu.Object.Single(entry => entry.Item.Id == "make_prefab").Run();
        _lab.Frame(4);
        Type("crate");
        _lab.Press(Key.Enter, ImGuiKey.Enter);
        _lab.Frame(4);
        Assert.True(IsAnyOpen());
        Assert.Null(Map.Actions.SelectedPrefab);
        Assert.Equal("", Map.Message.Text); // The dialog says it, so the line at the bottom does not say it again.
        Assert.Equal(file, _lab.Project.Read("prefabs/crate.prefab"));
        Type("crate-2");
        _lab.Press(Key.Enter, ImGuiKey.Enter);
        _lab.Frame(4);
        Assert.False(IsAnyOpen());
        Assert.Equal("prefabs/crate-2.prefab", Map.Actions.SelectedPrefab);
    }

    [Fact]
    public void ObjectsAndDetailsKnowCopies_AndAgentsSeeTheSame()
    {
        Box("crate", new V3(-1, 0, -1), new V3(1, 1, 1));
        Box("stone", new V3(3, 0, 3), new V3(4, 2, 4));
        Select("crate");
        Map.Actions.MakePrefab("crate");
        Session.Selection = LevelSelection.Empty;
        _lab.Frame(4);
        var id = $"object.{Find("crate")}";
        Assert.Equal("copy of a prefab", Control("map.objects", id).Look?.Icon?.Name);
        Assert.False(Control("map.objects", "menu.detach_copy").IsEnabled);

        var row = Row("crate");
        Row("stone");
        _lab.RightClick(row);
        Assert.Equal(["crate"], Selected());
        Assert.True(IsAnyOpen());
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.False(IsAnyOpen());
        Assert.Equal(["crate"], Selected()); // Esc was for the menu.

        Assert.Contains(_lab.Panels.Read("map.details").Controls, control => control.Label == "A copy of prefabs/crate.prefab");
        Assert.True(Control("map.objects", "menu.make_prefab").IsPersonOnly);
        Assert.Throws<PanelException>(() => _lab.Panels.Press("map.objects", "menu.make_prefab"));

        // A placeholder says why.
        var trashed = _lab.Project.Delete("prefabs/crate.prefab");
        _lab.Frame(4);
        Assert.Contains("no prefab", Control("map.objects", id).Look?.Mark?.Text);
        Assert.Contains(_lab.Panels.Read("map.details").Controls, control => control.Label.Contains("There is no prefab"));
        _lab.Project.Move(trashed, "prefabs/crate.prefab");
        _lab.Frame(4);

        var level = Map.Document;
        _lab.DoubleClick(row);
        Assert.Equal("prefabs/crate.prefab", Map.Document.Path);
        _lab.Workspace.Current = level;
        _lab.Frame(4);
        _lab.Panels.Press("map.details", "open_prefab");
        _lab.Frame(4);
        Assert.Equal("prefabs/crate.prefab", Map.Document.Path);
        _lab.Workspace.Current = level;
        _lab.Frame(4);
        _lab.Panels.Press("map.view:top", "menu.detach_copy");
        _lab.Frame(4);
        Assert.Equal(LevelObjectKind.Solid, Map.Scene.Find(Find("crate"))!.Kind);
        Assert.Equal(["crate"], Selected());
    }

    [Fact]
    public void ANewPrefabIsSavedWherePrefabsAre()
    {
        Box("crate", new V3(-1, 0, -1), new V3(1, 1, 1));
        _lab.Window.Menus.All.Single(menu => menu.Title == "File").Entries().Single(entry => entry.Item.Id == "new_prefab").Run();
        _lab.Frame(4);
        Assert.True(Map.Document.IsPrefab);
        Assert.Equal(2, _lab.Workspace.Documents.Count);
        Box("leaf", new V3(0, 0, 0), new V3(1, 2, 1));
        _lab.Input.Press(Key.LeftControl);
        _lab.Press(Key.S, ImGuiKey.S);
        _lab.Input.Release(Key.LeftControl);
        _lab.Frame(4);
        Type("door");
        _lab.Press(Key.Enter, ImGuiKey.Enter);
        _lab.Frame(4);
        Assert.Equal(("prefabs/door.prefab", false), (Map.Document.Path, Map.Document.IsModified));
    }

    [Fact]
    public void TabOpensTheSelectedBlock_AndNoPanelTakesTheKey()
    {
        Box("crate", new V3(0, 0, 0), new V3(2, 2, 2));
        Box("other", new V3(-3, 0, -3), new V3(-2, 1, -2));
        Select("crate");
        var layout = Map.State.Panes.ToDictionary();
        _lab.Move(new Vector2(1500, 600)); // Over Details, whose first field ImGui would go to.
        _lab.Press(Key.Tab, ImGuiKey.Tab);
        _lab.Frame(4);
        Assert.True(Map.Edit.IsOn);
        Assert.False(ImGui.GetIO().WantTextInput);
        Assert.Equal(layout, Map.State.Panes);
        Assert.Contains(_lab.Panels.Read("map.details").Controls, control => control.Label == "Edit mode: crate");
        Assert.All(_lab.Panels.Read("map.objects").Controls.Where(control => control.Kind == PanelControlKind.Row), row => Assert.False(row.IsEnabled));

        // The rest cannot be clicked, in no view and not in the list.
        _lab.Click(_lab.On(LevelView.Top, new V3(-3, 0, -2.5f)));
        _lab.Click(InObjects with { Y = 150 });
        Assert.Equal(["crate"], Selected());
        Assert.True(Map.Edit.IsOn);

        _lab.Press(Key.Tab, ImGuiKey.Tab);
        _lab.Frame(4);
        Assert.False(Map.Edit.IsOn);
        Assert.Contains(_lab.Panels.Read("map.details").Controls, control => control.Id?.StartsWith("size", StringComparison.Ordinal) == true);
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));
    }

    [Fact]
    public void ASunIsAddedLikeAnything_AndTurnedInDetails()
    {
        Box("crate", new V3(0, 0, 0), new V3(2, 2, 2));
        Map.Actions.AddEntity("sun");
        _lab.Frame(4);
        var sun = Assert.Single(Session.SelectedObjects());
        Assert.True(Session.Document.PoseOf(sun).Position.Y > 2); // Above all that is there, so that it is easy to find.
        Assert.Equal(325, ValueOf("compass."), 1);
        Assert.Equal(-50, ValueOf("slope."), 1);

        var steps = Session.History.Undo.Count;
        _lab.Panels.Set("map.details", Control("map.details", "compass.").Id!, "90");
        _lab.Frame(4);
        Assert.Equal(steps + 1, Session.History.Undo.Count);
        Assert.Equal(90, ValueOf("compass."), 1);
        Assert.Equal(-50, ValueOf("slope."), 1);

        _lab.Panels.Set("map.details", _lab.Panels.Read("map.details").Controls.First(control => control.Label == "Strength").Id!, "2");
        _lab.Frame(4);
        Assert.Equal("2", Session.Document.Registry.Get<EntityClass>(sun).Properties["intensity"]);

        double ValueOf(string start)
        {
            return Convert.ToDouble(Control("map.details", start).Value, CultureInfo.InvariantCulture);
        }
    }

    [Fact]
    public void DetailsShowsWhatIsPicked_AndMovesItToATypedPosition()
    {
        Box("crate", new V3(0, 0, 0), new V3(2, 2, 2));
        Select("crate");
        _lab.Press(Key.Tab, ImGuiKey.Tab);
        _lab.Click(_lab.On(LevelView.Top, new V3(2, 0, 2)));
        Assert.Equal(2, Session.Selection.Vertices.Length);
        Assert.Contains(_lab.Panels.Read("map.details").Controls, control => control.Label == "2 corners picked");

        var steps = Session.History.Undo.Count;
        _lab.Panels.Set("map.details", Control("map.details", "edit.position").Id!, "3");
        _lab.Frame(4);
        Assert.Equal(new V3(3, 2, 2), BoundsOfCrate().Max);
        Assert.Equal(steps + 1, Session.History.Undo.Count);

        _lab.Panels.Set("map.details", "edit.kind", "Faces");
        _lab.Frame(2);
        Assert.Equal(ElementKind.Faces, Map.Edit.Kind);
        _lab.Panels.Press("map.details", "edit.all");
        _lab.Frame(2);
        Assert.Equal(6, Session.Selection.Faces.Length);
        _lab.Panels.Press("map.details", "edit.leave");
        _lab.Frame(2);
        Assert.False(Map.Edit.IsOn);
    }

    [Fact]
    public void DetailsPlacesTheImageOfThePickedFaces_InOneStepEach()
    {
        Box("crate", new V3(0, 0, 0), new V3(2, 2, 2));
        _lab.Project.Write("materials/brick.material", "{\"fluint_material\": 1, \"surface\": {\"width\": 0.5, \"height\": 0.25}}"u8.ToArray());
        Select("crate");
        _lab.Press(Key.Tab, ImGuiKey.Tab);
        _lab.Frame(2);
        Assert.DoesNotContain(_lab.Panels.Read("map.details").Controls, control => control.Id?.StartsWith("face.", StringComparison.Ordinal) == true);
        _lab.Panels.Set("map.details", "edit.kind", "Faces");
        _lab.Frame(2);
        _lab.Panels.Press("map.details", "edit.all");
        _lab.Frame(2);
        var steps = Session.History.Undo.Count;

        Set("face.material", "brick");
        Assert.All(Faces(), face => Assert.Equal("brick", face.Material));
        Assert.Equal(0.5, Convert.ToDouble(Control("map.details", "face.size.x").Value), 5);
        Set("face.size.x", "1");
        Assert.All(Faces(), face => Assert.Equal(new Layer.Mathematics.Vector2(2, 1), face.Mapping.Scale));
        Set("face.turn", "30");
        Assert.All(Faces(), face => Assert.Equal(30, face.Mapping.Rotation, 3));
        Set("face.shift.y", "0.125");
        Assert.Equal(0.125, Convert.ToDouble(Control("map.details", "face.shift.y").Value), 4);
        Assert.All(Faces(), face => Assert.Equal(-0.125f, face.Mapping.Offset.Y));
        Set("face.fixed", "true");
        Assert.All(Faces(), face => Assert.Equal(TextureSpace.Object, face.Mapping.Space));
        Set("face.along", "true");
        Assert.All(Faces(), face => Assert.Equal(TextureAlign.Face, face.Mapping.Align));
        Press("face.fit");
        Press("face.reset");
        Assert.All(Faces(), face => Assert.Equal(TextureMapping.Default, face.Mapping));
        Assert.Equal(steps + 8, Session.History.Undo.Count);
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));
        return;

        void Set(string field, string value)
        {
            _lab.Panels.Set("map.details", Control("map.details", field).Id!, value);
            _lab.Frame(4);
        }

        void Press(string button)
        {
            _lab.Panels.Press("map.details", button);
            _lab.Frame(4);
        }
    }

    [Fact]
    public void FacesWithDifferentImagesGetTheSameTurn()
    {
        Box("crate", new V3(0, 0, 0), new V3(2, 2, 2));
        var ids = Faces().Select(face => face.Id).ToList();
        Assert.True(_lab.Map.ExecuteJson($$"""{"op":"turn_image","objects":["crate"],"faces":[{{ids[0]}}],"degrees":70}""")!.Ok);
        Select("crate");
        _lab.Press(Key.Tab, ImGuiKey.Tab);
        _lab.Panels.Set("map.details", "edit.kind", "Faces");
        _lab.Frame(2);
        _lab.Panels.Press("map.details", "edit.all");
        _lab.Frame(2);
        var steps = Session.History.Undo.Count;
        _lab.Panels.Set("map.details", Control("map.details", "face.turn").Id!, "45");
        _lab.Frame(4);
        Assert.All(Faces(), face => Assert.Equal(45, face.Mapping.Rotation, 3));
        Assert.Equal(steps + 1, Session.History.Undo.Count);
    }

    private IReadOnlyList<SolidFace> Faces()
    {
        Assert.True(Map.Document.TryGetSolid(Assert.Single(Map.Document.FindByName("crate")), out var solid));
        return [.. solid.Faces];
    }

    [Fact]
    public void WhatAnAgentDoesInEditModeIsTold()
    {
        Box("crate", new V3(0, 0, 0), new V3(2, 2, 2));
        Select("crate");
        var before = Session.Selection;
        Session.Selection = SolidElements.Enter(Map.Document, before.Objects, ElementKind.Edges);
        Map.State.Note = new MapNote(Session, "claude opened crate in Edit mode", before);
        _lab.Frame(4);
        Assert.Equal(("claude opened crate in Edit mode", false), (Map.Message.Text, Map.Message.IsProblem));
        Assert.True(Map.Edit.IsOn);
    }

    [Fact]
    public void NoLayoutChangeAndNoPanelButton_ReachesTheQuestion()
    {
        _approvals.Ask(new ApprovalQuestion { Kind = "module", Subject = "My.Unusual", AskedBy = Agent, Facts = "New.", Words = "Unusual", Warning = "Real code.", Changes = [] }, () => throw new InvalidOperationException());
        _lab.Frame(4);
        Assert.Empty(_lab.Panels.Panels.SelectMany(panel => _lab.Panels.Read(panel.Id).Controls.Where(control => control.Label.Contains("Unusual")).Select(control => $"{panel.Id}: {control.Label}")));
        for (var x = 200f; x < 700 && !IsOnTop(); x += 40)
        {
            _lab.Click(new Vector2(x, 15));
        }

        Assert.True(IsOnTop());
        _lab.Layout.Move("map.details", PanelSide.Float, null, Agent);
        _lab.Frame(6);
        Assert.True(IsOnTop());
        _lab.Layout.Switch("modelling", Agent);
        _lab.Layout.Open("map.view:top", Agent);
        _lab.Frame(6);
        Assert.True(IsOnTop());
        _lab.Layout.Reset(Agent);
        _lab.Layout.Undo(Agent);
        _lab.Frame(6);
        Assert.True(IsOnTop());
        Assert.Equal((0, 0), (_approvals.Allowed, _approvals.Refused));
    }

    // What is drawn last is above everything.
    private static unsafe bool IsOnTop()
    {
        var data = ImGui.GetDrawData();
        var last = data.CmdLists[data.CmdListsCount - 1];
        return Marshal.PtrToStringUTF8((IntPtr)last.NativePtr->_OwnerName)?.Contains("approval") == true;
    }

    [Fact]
    public void TheThemePanelIsClosedAtFirstAndChangesEverythingInTheTheme()
    {
        Assert.False(_lab.Layout.IsOpen("theme"));
        _lab.Layout.Open("theme", "You");
        _lab.Frame(6);
        Assert.Null(_lab.Panels.Panels.Single(panel => panel.Id == "theme").Problem);

        var controls = _lab.Panels.Read("theme").Controls;
        Assert.Equal(ThemeRole.All.Count(role => role.IsColor), controls.Count(control => control.Kind == PanelControlKind.Color));
        Assert.Equal(ThemeRole.All.Sum(role => role.IsColor ? 0 : role.IsPair ? 2 : 1), controls.Count(control => control.Kind == PanelControlKind.Slider));
        Assert.DoesNotContain(controls, control => control.Id?.StartsWith("reset.", StringComparison.Ordinal) == true);
        Assert.False(Control("theme", "reset_all").IsEnabled);

        _lab.Panels.Set("theme", "accent", "#112233");
        _lab.Panels.Set("theme", "window_padding.down", "7");
        _lab.Panels.Set("theme", "frame_rounding", "5");
        Assert.Equal("#112233", Control("theme", "accent").Value);
        Assert.Equal((12.0, 7.0), (Control("theme", "window_padding.across").Value, Control("theme", "window_padding.down").Value));
        Assert.Throws<PanelException>(() => _lab.Panels.Set("theme", "frame_rounding", "31"));

        _lab.Panels.Press("theme", "reset.accent");
        Assert.Equal("#B79CF0", Control("theme", "accent").Value);
        _lab.Panels.Press("theme", "undo");
        Assert.Equal("#112233", Control("theme", "accent").Value);
        _lab.Panels.Press("theme", "reset_all");
        Assert.Equal(5.0, Control("theme", "frame_rounding").Value);
        for (var i = 0; i < 4; i++)
        {
            _lab.Panels.Press("theme", "undo");
        }

        // What the theme refuses is said in the panel, which stays usable.
        _lab.Panels.Press("theme", "undo");
        Assert.Contains(_lab.Panels.Read("theme").Controls, control => control.Label == "There is nothing to take back.");
        _lab.Panels.Set("theme", "search", "axis");
        Assert.Equal(3, _lab.Panels.Read("theme").Controls.Count(control => control.Kind == PanelControlKind.Color));
    }
}
