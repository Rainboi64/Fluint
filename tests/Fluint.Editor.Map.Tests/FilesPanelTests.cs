//
// FilesPanelTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Text.Json;
using Fluint.Editor.Map.Panels;
using Fluint.Graphics.API.Common;
using Fluint.Layer.Commands;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Xunit;
using V3 = Fluint.Layer.Mathematics.Vector3;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Tests;

/// <summary>The files of the project in the window, and dragging them into the views.</summary>
[Collection("ImGui")]
public sealed class FilesPanelTests : IDisposable
{
    private const string Files = "map.files";

    // One red pixel.
    private static readonly byte[] Picture = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");

    private readonly WindowLab _lab = new();

    public FilesPanelTests()
    {
        Write("textures/brick.png", Picture);
        Write("textures/walls/stone.png", Picture);
        Write("notes.txt", "hello"u8);
        Box("crate", new V3(0, 0, 0), new V3(1, 1, 1));
        Map.Session.Selection = LevelSelection.Of(Map.Document.IdOf(Map.Document.FindByName("crate")[0]));
        Map.Actions.MakePrefab("crate");
        Map.Session.Selection = LevelSelection.Empty;
        Map.Session.Cameras[MapView.NameOf(LevelView.Top)] = new LevelCamera(V3.Zero, V3.Zero, 0.04f);
        Set("kind", "Folders");
        Until(() => Ids("file.").Contains("file.prefabs"));
    }

    private MapController Map => _lab.Map;

    private string Folder => _lab.Workspace.ProjectFolder;

    private int Copies => Map.Document.Objects().Count(entity => Map.Document.KindOf(entity) == LevelObjectKind.Copy);

    public void Dispose()
    {
        _lab.Dispose();
    }

    private void Write(string path, ReadOnlySpan<byte> content)
    {
        _lab.Project.Write(path, content.ToArray());
    }

    private void Box(string name, V3 min, V3 max)
    {
        Assert.True(Map.Editor.ExecuteJson(Map.Session, LevelJson.Serialize(new { op = "create_box", name, min, max })).Ok);
        _lab.Frame(2);
    }

    // Files are looked up on another thread.
    private void Until(Func<bool> isTrue)
    {
        for (var clock = Stopwatch.StartNew(); !isTrue();)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"Waited too long. There is: {string.Join(", ", Ids("fi"))}");
            Thread.Sleep(5);
            _lab.Frame();
        }

        _lab.Frame(2);
    }

    private IReadOnlyList<PanelControl> Read()
    {
        using var _ = Agent();
        return _lab.Panels.Read(Files).Controls;
    }

    private void Press(string control, RowAction action = RowAction.Select)
    {
        using var _ = Agent();
        _lab.Panels.Press(Files, control, action);
    }

    private void Set(string control, string value)
    {
        using var _ = Agent();
        _lab.Panels.Set(Files, control, value);
    }

    // As inside of a command, which is how the panel knows that it is not on the screen.
    private IDisposable Agent()
    {
        return _lab.As(CommandCaller.Console);
    }

    private string[] Ids(string start)
    {
        return [.. Read().Select(control => control.Id ?? "").Where(id => id.StartsWith(start, StringComparison.Ordinal))];
    }

    private bool IsThere(string id)
    {
        return Ids(id).Contains(id);
    }

    private PanelControl? Control(string id)
    {
        return Read().FirstOrDefault(control => control.Id == id);
    }

    private string Texts()
    {
        return string.Join('\n', Read().Where(control => control.Kind == PanelControlKind.Text).Select(control => control.Label));
    }

    private void GoTo(string folder)
    {
        Set("kind", "Folders");
        Press("path.");
        var path = "";
        foreach (var part in folder.Split('/'))
        {
            path = path == "" ? part : $"{path}/{part}";
            Until(() => IsThere($"file.{path}"));
            Press($"file.{path}", RowAction.Activate);
            Until(() => IsThere($"path.{path}"));
        }

        Until(() => Ids("file.").All(id => id.StartsWith($"file.{folder}/", StringComparison.Ordinal)));
    }

    /// <summary>Where a tile is: clicking from the top until it is selected finds it without knowing how high the lines above are.</summary>
    private Vector2 Tile(string path)
    {
        var index = Array.IndexOf(Ids("file."), $"file.{path}");
        Assert.True(index >= 0, $"There is no {path}.");
        for (var x = 330f + index * 90; x < 1270; x += 40)
        {
            for (var y = 730f; y < 860; y += 20)
            {
                _lab.Click(new Vector2(x, y));
                if (Control($"file.{path}")?.IsSelected == true)
                {
                    return new Vector2(x, y);
                }
            }
        }

        throw new InvalidOperationException($"No tile {path}.");
    }

    private void Carry(Vector2 from, Vector2 to)
    {
        for (var i = 1; i <= 6; i++)
        {
            _lab.Move(Vector2.Lerp(from, to, i / 6f));
        }
    }

    [Fact]
    public void ItIsAlongTheBottomOfBothWorkspaces()
    {
        foreach (var workspace in new[] { "map", "modelling" })
        {
            _lab.Layout.Switch(workspace, "test");
            _lab.Frame(10);
            Assert.True(_lab.Layout.IsOpen(Files));
            Assert.All(Map.State.Panes.Values, pane => Assert.InRange(pane.Position.Y + pane.Size.Y, 100, 680));
        }
    }

    [Fact]
    public void FoldersArePlacesToGo_AndTheWayBackIsAboveThem()
    {
        Assert.Equal(["file.prefabs", "file.textures", "file.notes.txt"], Ids("file."));

        GoTo("textures/walls");
        Assert.Equal(["file.textures/walls/stone.png"], Ids("file."));
        Assert.Equal(["path.", "path.textures", "path.textures/walls"], Ids("path."));
        Press("path.textures");
        Until(() => IsThere("file.textures/brick.png"));
        Assert.Equal(["file.textures/walls", "file.textures/brick.png"], Ids("file."));

        _lab.DoubleClick(Tile("textures/walls"));
        Until(() => IsThere("file.textures/walls/stone.png"));
    }

    [Fact]
    public void WhatAnotherProgramDoesAppearsByItself()
    {
        File.WriteAllText(Path.Combine(Folder, "from-git.txt"), "");
        // Read without waiting, as the person sees it.
        Until(() => _lab.Panels.Read(Files).Controls.Any(control => control.Id == "file.from-git.txt"));
        GoTo("textures/walls");
        Directory.Delete(Path.Combine(Folder, "textures"), true);
        Until(() => IsThere("file.notes.txt")); // The nearest folder that is still there.
        Assert.Equal(["path."], Ids("path."));
    }

    [Fact]
    public void TheSearchGoesThroughTheWholeProject()
    {
        Set("search", "STONE");
        Until(() => Ids("file.") is ["file.textures/walls/stone.png"]);
        Assert.Equal("textures/walls/stone.png", Control("file.textures/walls/stone.png")!.Hint);
        Set("search", "");
        Until(() => IsThere("file.notes.txt"));
    }

    [Fact]
    public void AModuleOpensFilesThatTheEditorDoesNotKnow()
    {
        Write("cat.drawing", "{}"u8);
        Write("broken.drawing", "{}"u8);
        Until(() => IsThere("file.cat.drawing"));
        _lab.DoubleClick(Tile("cat.drawing"));
        Until(() => IsThere("file.opened.txt"));
        Assert.Equal("You opened cat.drawing", File.ReadAllText(Path.Combine(Folder, "opened.txt")));

        Press("file.broken.drawing", RowAction.Activate);
        Assert.Contains("This drawing is broken.", Texts());
    }

    [Fact]
    public void AnOldLevelIsMarked()
    {
        Write("house.fluint", "{}"u8);
        Until(() => IsThere("file.house.fluint"));
        Assert.Equal("house.fluint (old)", Control("file.house.fluint")!.Label);
        Assert.Contains("older version", Control("file.house.fluint")!.Hint);
    }

    [Fact]
    public void APrefabIsDraggedIntoAView()
    {
        GoTo("prefabs");
        var tile = Tile("prefabs/crate.prefab");
        var (steps, copies) = (Map.Session.History.Undo.Count, Copies);
        var place = _lab.On(LevelView.Top, new V3(5.02f, 0, 3.97f));

        _lab.Move(tile);
        _lab.Down();
        Carry(tile, place);
        Assert.True(Map.IsDragging);
        Assert.Equal(copies + 1, Copies); // It is there already.

        // Not over a view it is not there, and it comes back with the mouse.
        Carry(place, new Vector2(120, 300));
        Assert.False(Map.IsDragging);
        Assert.Equal(copies, Copies);
        Carry(new Vector2(120, 300), place);
        Assert.Equal(copies + 1, Copies);
        _lab.Up();

        Assert.False(Map.IsDragging);
        Assert.Equal(copies + 1, Copies);
        Assert.Equal(steps + 1, Map.Session.History.Undo.Count);
        var made = Assert.Single(Map.Session.SelectedObjects());
        Assert.Equal("prefabs/crate.prefab", Map.Document.Registry.Get<PrefabLink>(made).Path);
        Assert.Equal(new V3(5, 0, 4), Map.Document.Registry.Get<Pose>(made).Position); // On the grid.

        Map.Actions.Undo();
        _lab.Frame(2);
        Assert.Equal((copies, steps), (Copies, Map.Session.History.Undo.Count));
        Assert.Equal("file.prefabs/crate.prefab", Assert.Single(Ids("file."))); // Nothing happened to the file.
    }

    [Fact]
    public void WithCmdItIsNotOnTheGrid()
    {
        GoTo("prefabs");
        var tile = Tile("prefabs/crate.prefab");
        _lab.Move(tile);
        _lab.Down();
        _lab.Input.Press(Key.LeftSuper);
        _lab.Input.Press(Key.LeftControl);
        var at = _lab.On(LevelView.Top, new V3(5.07f, 0, 3.93f));
        Carry(tile, at);
        _lab.Up();
        var position = Map.Document.Registry.Get<Pose>(Assert.Single(Map.Session.SelectedObjects())).Position;
        Assert.InRange(position.X, 5.02f, 5.12f);
        Assert.InRange(position.Z, 3.88f, 3.98f);
    }

    [Fact]
    public void EscPutsItBack_AndMeansNothingElse()
    {
        GoTo("prefabs");
        var tile = Tile("prefabs/crate.prefab");
        var (steps, copies) = (Map.Session.History.Undo.Count, Copies);
        Map.State.Tool = "block";
        _lab.Frame(2);
        _lab.Move(tile);
        _lab.Down();
        Carry(tile, _lab.On(LevelView.Top, new V3(5, 0, 4)));
        Assert.Equal(copies + 1, Copies);
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.Equal((copies, false), (Copies, Map.IsDragging));
        _lab.Move(_lab.On(LevelView.Top, new V3(6, 0, 4)));
        _lab.Up();
        Assert.Equal((copies, steps, "block"), (Copies, Map.Session.History.Undo.Count, Map.State.Tool));
    }

    [Fact]
    public void InTheSpatialViewItStandsOnWhatIsThere()
    {
        var grid = Map.Session.Grid;
        Map.Session.Grid = grid with { Snap = false };
        Box("table", new V3(-3, 0, -3), new V3(3, 0.33f, 3)); // A height that is not on the grid.
        Map.Session.Grid = grid;
        Map.Actions.Frame();
        _lab.Frame(4);
        var view = Map.State.Panes[LevelView.Perspective];
        Assert.True(Map.ViewOf(LevelView.Perspective)!.TryToScreen(new V3(-1.5f, 0.33f, -1.5f), out var at));
        var answer = _lab.Ask("panel-drop", new { panel = Files, control = "file.prefabs/crate.prefab", to_panel = "map.3d", to_control = "view", x = at.X, y = at.Y });
        Assert.Contains("no control", answer.Message); // It is in another folder than the one that is shown.
        GoTo("prefabs");
        answer = _lab.Ask("panel-drop", new { panel = Files, control = "file.prefabs/crate.prefab", to_panel = "map.3d", to_control = "view", x = at.X, y = at.Y });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        var position = Map.Document.Registry.Get<Pose>(Assert.Single(Map.Session.SelectedObjects())).Position;
        Assert.Equal(0.33f, position.Y, 3);
        Assert.InRange(position.X, -1.8f, -1.2f);
        Assert.False(Map.IsDragging);
        Assert.True(view.Size.X > 0);
    }

    [Fact]
    public void WhatNothingCanPlaceSaysSo()
    {
        var before = Map.Session.History.Undo.Count;
        GoTo("textures");
        var answer = _lab.Ask("panel-drop", new { panel = Files, control = "file.textures/brick.png", to_panel = "map.top", to_control = "view" });
        Assert.Contains("Nothing can place this kind of file", answer.Message);

        // The same with the mouse, which leaves nothing behind.
        var tile = Tile("textures/brick.png");
        _lab.Move(tile);
        _lab.Down();
        Carry(tile, _lab.On(LevelView.Top, new V3(5, 0, 4)));
        _lab.Up();
        Assert.Equal(before, Map.Session.History.Undo.Count);
        Assert.False(Map.IsDragging);

        // A prefab cannot be placed in itself.
        Map.OpenFile!("prefabs/crate.prefab");
        _lab.Frame(6);
        GoTo("prefabs");
        answer = _lab.Ask("panel-drop", new { panel = Files, control = "file.prefabs/crate.prefab", to_panel = "map.top", to_control = "view" });
        Assert.Equal(CommandStatus.Failure, answer.Status);
        _lab.Frame(2);
        Assert.False(Map.IsDragging);
        Assert.Equal(0, Copies);
    }

    [Fact]
    public void AnAgentPlacesAFileInItsOwnSession()
    {
        var before = Map.Session.History.Undo.Count;
        var answer = _lab.Ask("file-place", new { file = "prefabs/crate.prefab", position = new[] { 2, 0, 2 } });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        Assert.Equal(before, Map.Session.History.Undo.Count);
        Assert.Single(Map.Document.Sessions.Single(session => session.Kind == LevelUserKind.Agent).History.Undo);
        Assert.Contains("Nothing can place", _lab.Ask("file-place", new { file = "textures/brick.png", position = new[] { 2, 0, 2 } }).Message);
        Assert.Contains("no \"nothing.prefab\"", _lab.Ask("file-place", new { file = "nothing.prefab", position = new[] { 2, 0, 2 } }).Message);
    }

    [Fact]
    public void AFileIsMovedByDraggingItOntoAFolder()
    {
        var note = Tile("notes.txt");
        var folder = Tile("textures");
        _lab.Drag(note, folder);
        Until(() => !IsThere("file.notes.txt"));
        Assert.True(File.Exists(Path.Combine(Folder, "textures", "notes.txt")));

        GoTo("textures");
        Assert.Equal(CommandStatus.Success, _lab.Ask("panel-drop", new { panel = Files, control = "file.textures/notes.txt", to_control = "path." }).Status);
        Assert.True(File.Exists(Path.Combine(Folder, "notes.txt")));
        Assert.Contains("already", _lab.Ask("panel-drop", new { panel = Files, control = "file.textures/brick.png", to_control = "files" }).Message);
        Assert.Contains("into itself", _lab.Ask("panel-drop", new { panel = Files, control = "file.textures/walls", to_control = "file.textures/walls" }).Message);

        // Whoever is in a folder that is moved goes with it.
        Assert.Equal(CommandStatus.Success, _lab.Ask("file-move", new { from = "textures/walls", to = "walls" }).Status);
        GoTo("textures");
        _lab.Project.CreateFolder("old");
        _lab.Project.Move("textures", "old/textures");
        Until(() => IsThere("file.old"));
        Assert.Equal(["path.", "path.old", "path.old/textures"], Ids("path."));
    }

    [Fact]
    public void APrefabWithCopiesStaysWhereItIs_AndThePanelSaysWhy()
    {
        GoTo("prefabs");
        _lab.Ask("panel-drop", new { panel = Files, control = "file.prefabs/crate.prefab", to_control = "path." });
        Assert.True(File.Exists(Path.Combine(Folder, "prefabs", "crate.prefab")));
        Assert.Contains("There are copies of \"prefabs/crate.prefab\"", Texts());
        Assert.Contains("cannot change the links", Texts());
        Assert.DoesNotContain("break_links", Texts());
        Assert.True(Map.Message.IsProblem);
        Press("path.");
        Assert.DoesNotContain("There are copies", Texts());
    }

    [Fact]
    public void ANewFolderIsMadeAndNamedAtOnce()
    {
        Press("new_folder");
        Assert.True(Directory.Exists(Path.Combine(Folder, "New folder")));
        _lab.Frame(6);
        Assert.True(ImGui.GetIO().WantTextInput);
        ImGui.GetIO().AddInputCharactersUTF8("sounds");
        _lab.Frame(2);
        _lab.Press(Key.Enter, ImGuiKey.Enter);
        Until(() => IsThere("file.sounds"));
        Assert.False(Directory.Exists(Path.Combine(Folder, "New folder")));
        Assert.Empty(Ids("name."));
        Assert.True(Control("file.sounds")!.IsSelected);

        // Esc keeps the name.
        Press("menu.rename");
        _lab.Frame(6);
        ImGui.GetIO().AddInputCharactersUTF8("other");
        _lab.Frame(2);
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        _lab.Frame(4);
        Assert.Empty(Ids("name."));
        Assert.True(Directory.Exists(Path.Combine(Folder, "sounds")));
    }

    [Fact]
    public void AFileKeepsItsEndingAndStaysInItsFolder()
    {
        Press("file.notes.txt");
        Press("menu.rename");
        Assert.Equal("notes", Control("name.notes.txt")!.Value);
        Set("name.notes.txt", "../out");
        Assert.Contains("/", Texts());
        Assert.True(File.Exists(Path.Combine(Folder, "notes.txt")));
        Press("menu.rename");
        Set("name.notes.txt", "ideas");
        Assert.True(File.Exists(Path.Combine(Folder, "ideas.txt")));

        // The rules of the project hold here too.
        Until(() => IsThere("file.ideas.txt"));
        Press("menu.rename");
        Set("name.ideas.txt", "what?");
        Assert.Contains("Windows", Texts());
    }

    [Fact]
    public void OneKindOfFileIsShownFromTheWholeProject()
    {
        Write("levels/old/barn.level", System.Text.Encoding.UTF8.GetBytes("{}"));
        Write("materials/oak.material", System.Text.Encoding.UTF8.GetBytes("{}"));
        Set("kind", "Prefabs");
        Until(() => Ids("file.") is ["file.prefabs/crate.prefab"]);
        Assert.Equal("crate", Control("file.prefabs/crate.prefab")!.Label);
        Set("kind", "Levels");
        Until(() => Ids("file.") is ["file.levels/old/barn.level"]);
        Assert.Equal("levels/old/barn.level", Control("file.levels/old/barn.level")!.Hint);
        Set("search", "house");
        Until(() => Ids("file.").Length == 0);

        // Going to a folder shows everything in it again.
        Set("search", "brick");
        Until(() => Ids("file.").Length == 0);
        Set("kind", "All");
        Until(() => IsThere("file.textures/brick.png"));
        Press("file.textures/brick.png", RowAction.Menu);
        Press("menu.show_in_folder");
        Until(() => Ids("file.") is ["file.textures/walls", "file.textures/brick.png"]);
        Assert.Equal(("Folders", ""), (Control("kind")!.Value, Control("search")!.Value));
        Assert.True(Control("file.textures/brick.png")!.IsSelected);
    }

    [Fact]
    public void ItBeginsWithEverythingTheProjectIsMadeOf_AndWithoutFolders()
    {
        Write("levels/old/barn.level", System.Text.Encoding.UTF8.GetBytes("{}"));
        Write("materials/oak.material", System.Text.Encoding.UTF8.GetBytes("{}"));
        using var other = new WindowLab();
        using var _ = other.As(CommandCaller.Console);
        Assert.Equal("All", other.Panels.Read(Files).Controls.Single(control => control.Id == "kind").Value);
        Set("kind", "All");
        Until(() => Ids("file.") is ["file.levels/old/barn.level", "file.prefabs/crate.prefab", "file.materials/oak.material"]);
        Assert.Empty(Ids("path."));
        Assert.Empty(Ids("new_folder"));
    }

    [Fact]
    public void ALevelAndAPrefabAreDrawnSmall_AndABrokenOneIsNot()
    {
        Write("levels/broken.level", "no level"u8);
        var services = _lab.Packet;
        var pictures = new LevelPictures(services.GetSingleton<ILevelDocuments>(), services.GetSingleton<IPrefabs>(), services.GetSingleton<Fluint.Layer.Levels.Geometry.ISolidTriangulator>());
        ObjectDrawing? Drawn(string path)
        {
            var file = _lab.Project.Find(path)!;
            for (var i = 0; i < 5; i++)
            {
                pictures.Begin();
                pictures.Of(file);
            }

            return pictures.Of(file);
        }

        var first = Drawn("prefabs/crate.prefab");
        Assert.NotNull(first);
        Assert.Same(first, Drawn("prefabs/crate.prefab")); // Not again while the file is the same.
        Assert.Null(Drawn("levels/broken.level"));
        Assert.Null(Drawn("notes.txt"));
    }

    [Fact]
    public void DeletingAsks_AndIsOnlyForThePerson()
    {
        Tile("notes.txt");
        Assert.Contains("Only the person", _lab.Ask("panel-press", new { panel = Files, control = "menu.delete" }).Message);

        ClickMenu();
        Assert.True(File.Exists(Path.Combine(Folder, "notes.txt")));
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        _lab.Frame(4);
        Assert.False(_lab.Window.IsAsking);
        Assert.True(File.Exists(Path.Combine(Folder, "notes.txt")));

        ClickMenu();
        Yes();
        Assert.False(File.Exists(Path.Combine(Folder, "notes.txt")));
        Assert.Equal(1, _lab.Project.CountTrash());
        Until(() => IsThere("empty_trash"));
        Assert.True(Control("empty_trash")!.IsPersonOnly);

        // Nothing is selected any more, so the first button that asks is this one.
        ClickTool(() => _lab.Window.IsAsking);
        Yes();
        Assert.Equal(0, _lab.Project.CountTrash());
        Until(() => !IsThere("empty_trash"));
        return;

        // Rename and Delete are together; Delete is the one that asks.
        void ClickMenu()
        {
            var tile = Tile("notes.txt");
            for (var y = 0f; y < 220 && !_lab.Window.IsAsking; y += 12)
            {
                _lab.RightClick(tile);
                _lab.Frame(4);
                _lab.Click(new Vector2(tile.X + 20, 890 - y));
                if (!_lab.Window.IsAsking)
                {
                    _lab.Press(Key.Escape, ImGuiKey.Escape);
                    _lab.Press(Key.Escape, ImGuiKey.Escape);
                }
            }

            Assert.True(_lab.Window.IsAsking);
        }

        void ClickTool(Func<bool> isDone)
        {
            for (var y = 670f; y < 720; y += 8)
            {
                for (var x = 1270f; x > 560 && !isDone(); x -= 20) // It is the last one.
                {
                    _lab.Click(new Vector2(x, y));
                }
            }

            Assert.True(isDone());
        }

        void Yes()
        {
            for (var y = 440f; y < 540 && _lab.Window.IsAsking; y += 8)
            {
                _lab.Click(new Vector2(640, y));
            }

            Assert.False(_lab.Window.IsAsking);
        }
    }

    [Fact]
    public void ADoubleClickOpens_AndAsksAboutUnsavedChanges()
    {
        var level = Map.Document;
        _lab.Project.Write("levels/other.level", File.ReadAllBytes(Path.Combine(Folder, "prefabs", "crate.prefab"))
            .AsSpan().ToArray() is var bytes ? System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(bytes).Replace("fluint_prefab", "fluint_level")) : []);
        GoTo("levels");
        Assert.True(level.IsModified);
        _lab.DoubleClick(Tile("levels/other.level"));
        Assert.True(_lab.Window.IsAsking);
        Assert.Same(level, Map.Document);
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        _lab.Frame(4);
        Assert.Same(level, Map.Document);

        // A prefab opens beside the level, so there is nothing to ask.
        GoTo("prefabs");
        _lab.DoubleClick(Tile("prefabs/crate.prefab"));
        Assert.Equal("prefabs/crate.prefab", Map.Document.Path);
        Assert.False(_lab.Window.IsAsking);

        // An agent could not answer, so for it both stay open.
        _lab.Workspace.Current = level;
        _lab.Frame(4);
        GoTo("levels");
        Assert.Equal(CommandStatus.Success, _lab.Ask("panel-press", new { panel = Files, control = "file.levels/other.level", action = "activate" }).Status);
        _lab.Frame(4);
        Assert.Equal("levels/other.level", Map.Document.Path);
        Assert.Contains(level, _lab.Workspace.Documents);
    }

    [Fact]
    public void AnAgentSeesTheTruthAtOnce_AndCannotChangeTheChats()
    {
        Write("chats/ann.md", "hello"u8);
        var answer = JsonSerializer.Serialize(_lab.Ask("panel-read", new { panel = Files }).Data);
        Assert.Contains("file.chats", answer);
        Assert.Contains("file notes.txt", answer);
        _lab.Ask("panel-drop", new { panel = Files, control = "file.notes.txt", to_control = "file.chats" });
        Assert.Contains("Agents can read them", Texts());
        Assert.True(File.Exists(Path.Combine(Folder, "notes.txt")));
        _lab.Ask("panel-press", new { panel = Files, control = "file.chats" });
        _lab.Ask("panel-press", new { panel = Files, control = "menu.rename" });
        _lab.Ask("panel-set", new { panel = Files, control = "name.chats", value = "talks" });
        Assert.True(Directory.Exists(Path.Combine(Folder, "chats")));
    }

    [Fact]
    public void ThousandsOfFilesDoNotSlowAFrameDown()
    {
        var many = Directory.CreateDirectory(Path.Combine(Folder, "many")).FullName;
        for (var i = 0; i < 5000; i++)
        {
            File.WriteAllBytes(Path.Combine(many, $"{i:0000}.png"), Picture);
        }

        Until(() => IsThere("file.many"));
        Press("file.many", RowAction.Activate);
        Until(() => Ids("file.many/").Length == 5000);
        _lab.Frame(20);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        _lab.Frame(60);
        Assert.InRange(clock.Elapsed.TotalMilliseconds / 60, 0, 15);
        // What is drawn is what can be seen. With all of them it would be megabytes.
        Assert.InRange((GC.GetAllocatedBytesForCurrentThread() - before) / 60, 0, 150_000);
    }

    [Fact]
    public void APictureIsReadAndMadeSmaller()
    {
        var reader = new ImageReader();
        Assert.True(reader.CanRead("a.PNG"));
        Assert.False(reader.CanRead("a.txt"));
        var one = reader.Read(Picture);
        Assert.Equal((1, 1, 4), (one.Width, one.Height, one.Data.Length));
        Assert.Throws<InvalidDataException>(() => reader.Read("not a picture"u8.ToArray()));

        // A TGA of 4 x 2: the left half is white, the right half cannot be seen and is black.
        byte[] tga = [0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 4, 0, 2, 0, 32, 0x28, .. Enumerable.Range(0, 2).SelectMany(_ => new byte[] { 255, 255, 255, 255, 255, 255, 255, 255, 0, 0, 0, 0, 0, 0, 0, 0 })];
        var small = reader.Read(tga, 2);
        Assert.Equal((2, 1), (small.Width, small.Height));
        Assert.Equal(new byte[] { 255, 255, 255, 255, 0, 0, 0, 0 }, small.Data);
        Assert.Equal(new byte[] { 255, 255, 255, 127 }, reader.Read(tga, 1).Data);
    }
}
