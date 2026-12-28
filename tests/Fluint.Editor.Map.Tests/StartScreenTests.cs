//
// StartScreenTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Start;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Windowing;
using Fluint.Storage;
using ImGuiNET;
using Xunit;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Tests;

/// <summary>The start screen on a computer, in the whole window: what it offers, its keys, when it goes, and that nothing is lost.</summary>
[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public sealed class StartScreenTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fluint-start-").FullName;
    private readonly AreaWindowTests.Kept _states = new();
    private WindowLab _lab;

    public StartScreenTests()
    {
        _lab = Open();
    }

    private StartScreen Start => _lab.Window.Start;

    private LevelDocument Level => _lab.Workspace.Current!;

    public void Dispose()
    {
        _lab.Dispose();
        Directory.Delete(_root, true);
    }

    [Fact]
    public void SomebodyWhoNamesAProjectGoesPastIt()
    {
        Assert.False(Start.IsOpen);
        Assert.False(_lab.Panels.Panels.Single(panel => panel.Id == StartPanel.PanelId).Problem != null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false, "--project", "house")]
    [InlineData(false, "--mcp", "--project", "house")]
    [InlineData(true, "--mcp")]
    public void OnlyAStartWithoutAProjectShowsIt(bool isShown, params string[] commandLine)
    {
        var modules = new ModuleCollection();
        LevelFileStore.RegisterWith(modules, commandLine);
        Assert.Equal(isShown, ((LevelWorkspace)modules.HostInstances[typeof(LevelWorkspace)]).Start.IsOpen);
    }

    [Fact]
    public void ThereIsNoHintAboutDrawingOverIt()
    {
        var line = _lab.Packet.GetInstances().OfType<LinePanel>().Single();
        Assert.True(line.IsOpen);
        Show();
        Assert.False(line.IsOpen);
    }

    [Fact]
    public void WhatGoesWrongIsSaidOnce()
    {
        SaveAs("tower");
        Restart("second");
        Show();
        File.WriteAllText(Start.Last[0].Hint!, "not a level");
        Start.Do(Start.Last[0].Id);
        _lab.Frame(2);
        Assert.True(Start.IsOpen);
        Assert.NotNull(Start.Problem);
        Assert.Contains(_lab.Panels.Read(StartPanel.PanelId).Controls, control => control.Label == Start.Problem);
        Assert.Empty(_lab.Map.Message.Text);
    }

    [Fact]
    public void NStartsAnEmptyLevelAndEscDoesTheSame()
    {
        Show();
        Assert.True(Start.IsOpen);
        Assert.Equal(StartScreen.New, Start.Chosen);
        _lab.Press(Key.N, ImGuiKey.N);
        Assert.False(Start.IsOpen);
        Assert.Empty(Level.Objects());

        Show();
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.False(Start.IsOpen);
    }

    [Fact]
    public void TheKeysOfTheEditorDoNothingBehindIt()
    {
        Build();
        Show();
        var (revision, tool) = (Level.Revision, _lab.Map.ActiveTool);
        _lab.Press(Key.B, ImGuiKey.B);
        _lab.Press(Key.Delete, ImGuiKey.Delete);
        _lab.Press(Key.Q, ImGuiKey.Q);
        Assert.False(_lab.Packet.GetSingleton<IWheel>().IsOpen);
        _lab.Click(new Vector2(800, 850));
        Assert.True(Start.IsOpen);
        Assert.Equal((revision, tool), (Level.Revision, _lab.Map.ActiveTool));
    }

    [Fact]
    public void EnterGoesOnWithTheLastOne()
    {
        SaveAs("tower");
        Restart();
        Show();
        Assert.Equal(["tower"], Start.Last.Select(entry => entry.Title));
        Assert.Equal(Start.Last[0].Id, Start.Chosen);
        _lab.Press(Key.Enter, ImGuiKey.Enter);
        Assert.False(Start.IsOpen);
        Assert.Equal(LevelFiles.PathFor("tower"), Level.Path);
        Assert.Single(Level.Objects());
    }

    [Fact]
    public void ALevelOfAnotherFolderOpensWithItsFolder()
    {
        SaveAs("tower");
        var first = _lab.Workspace.ProjectFolder;
        Restart("second");
        SaveAs("bridge");
        Restart("third");
        Show();
        Assert.Equal(["bridge", "tower"], Start.Last.Select(entry => entry.Title));
        Start.Do(Start.Last[1].Id);
        _lab.Frame(2);
        Assert.Equal((first, LevelFiles.PathFor("tower")), (_lab.Workspace.ProjectFolder, Level.Path));

        // What is gone is not offered.
        File.Delete(Path.Combine(first, LevelFiles.PathFor("tower")));
        Restart("third");
        Assert.Equal(["bridge"], Start.Last.Select(entry => entry.Title));
    }

    [Fact]
    public void TwoOfTheSameNameSayWhereTheyAre()
    {
        SaveAs("tower");
        Restart("second");
        SaveAs("tower");
        Restart("third");
        SaveAs("bridge");
        Assert.Equal([("bridge", null), ("tower", "second"), ("tower", "first")], Start.Last.Select(entry => (entry.Title, entry.Where)));
    }

    [Fact]
    public void ACopyOfASampleIsOnlyListedOnceItIsTheWorkOfThePersonAndIsCalledLikeTheSample()
    {
        Show();
        Start.Do("sample.garden");
        _lab.Frame(2);
        Assert.Equal("House with a garden", Path.GetFileName(_lab.Workspace.ProjectFolder));
        Assert.Empty(Start.Last);

        // A picture that Fluint made of it is not the work of the person.
        var folder = _lab.Workspace.ProjectFolder;
        File.SetLastWriteTimeUtc(Path.Combine(folder, ".sample"), DateTime.UtcNow.AddMinutes(-1));
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(file => !file.EndsWith(".sample", StringComparison.Ordinal)))
        {
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-2));
        }

        Directory.CreateDirectory(Path.Combine(folder, "pictures"));
        File.WriteAllText(Path.Combine(folder, "pictures", "window.png"), "picture");
        Show();
        Start.Do(StartScreen.New);
        Show();
        Start.Do("sample.garden");
        _lab.Frame(2);
        Assert.Equal(folder, _lab.Workspace.ProjectFolder);
        Assert.Empty(Start.Last);

        Build();
        File.SetLastWriteTimeUtc(Path.Combine(_lab.Workspace.ProjectFolder, ".sample"), DateTime.UtcNow.AddMinutes(-1));
        Assert.True(_lab.Window.Files.Save());
        _lab.Frame(2);
        Assert.Equal([("House with a garden", null)], Start.Last.Select(entry => (entry.Title, entry.Where)));
    }

    [Theory]
    [InlineData(4, 1600, 2)]
    [InlineData(5, 1600, 3)]
    [InlineData(6, 2560, 3)]
    [InlineData(6, 1200, 2)] // Three do not fit.
    [InlineData(4, 600, 1)]
    public void MoreSamplesStandInMoreColumnsWhereThereIsRoom(int count, float width, int across)
    {
        Assert.Equal(across, StartPanel.AcrossOf(count, width));
    }

    [Fact]
    public void AnotherFolderIsAnotherSample()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "samples", "tower")).FullName;
        Directory.CreateDirectory(Path.Combine(folder, "levels"));
        File.WriteAllText(Path.Combine(folder, "sample.json"), """{ "title": "A tower", "place": 7 }""");
        File.WriteAllText(Path.Combine(folder, "sample.jpg"), "picture");
        File.WriteAllText(Path.Combine(folder, "levels", "tower.level"), "level");
        Directory.CreateDirectory(Path.Combine(_root, "samples", "no sample"));
        var sample = Assert.Single(new BuiltInSamples(Path.Combine(_root, "samples")).Samples);
        Assert.Equal(("tower", "A tower", 7), (sample.Id, sample.Title, sample.Place));
        Assert.Equal("picture"u8.ToArray(), sample.Picture!());
        Assert.Equal(["levels/tower.level"], sample.Files().Select(file => file.Path));
    }

    [Fact]
    public void WhatIsNotSavedIsAskedAboutAndNotLost()
    {
        SaveAs("tower");
        Restart("second");
        Build();
        Show();
        var mine = Level;
        Start.Do(Start.Last[0].Id);
        _lab.Frame(2);
        Assert.Same(mine, Level);
        Assert.NotNull(_lab.Window.Files.Question);
        _lab.Window.Files.Cancel();
        Assert.Same(mine, Level);
        Assert.True(mine.IsModified);

        // A program gets an answer instead of a question on the screen.
        var refused = _lab.Ask("start-open", new { name = "tower" });
        Assert.Contains("not saved", refused.Message);
        Assert.Same(mine, Level);

        _lab.Window.Files.Cancel();
        Start.Do(Start.Last[0].Id);
        _lab.Window.Files.GoOn();
        _lab.Frame(2);
        Assert.False(Start.IsOpen);
        Assert.Equal(LevelFiles.PathFor("tower"), Level.Path);
    }

    [Fact]
    public void ASampleOpensAsACopy()
    {
        Show();
        Assert.Equal(["Blocks", "Ready", "House with a garden", "Bearing with a shaft", "Old street in the rain", "Chess", "Sponza courtyard", "Workshop", "Lens chamber"], Start.Samples.Select(entry => entry.Title));
        Assert.Contains(Start.Door.Samples, entry => entry is { Id: "sample.small-house", IsHidden: true });
        Start.Do("sample.blocks");
        _lab.Frame(2);
        var folder = _lab.Workspace.ProjectFolder;
        Assert.False(Start.IsOpen);
        Assert.Single(Level.Objects());
        Assert.False(Level.IsModified);
        Assert.Equal("Blocks", Path.GetFileName(folder));
        Assert.True(File.Exists(Path.Combine(folder, "scripts", "note.script")));

        // Nobody has changed it, so one copy is enough.
        Show();
        Start.Do(StartScreen.New);
        Show();
        Start.Do("sample.blocks");
        _lab.Frame(2);
        Assert.Equal(folder, _lab.Workspace.ProjectFolder);

        // Changed and saved, it belongs to the person, and the next copy is another one.
        Build();
        File.SetLastWriteTimeUtc(Path.Combine(folder, ".sample"), DateTime.UtcNow.AddMinutes(-1));
        Assert.True(_lab.Window.Files.Save());
        Show();
        Start.Do("sample.blocks");
        _lab.Frame(2);
        Assert.Equal("Blocks 2", Path.GetFileName(_lab.Workspace.ProjectFolder));
        Assert.Single(Level.Objects());
    }

    [Theory]
    [InlineData("garden", 100)]
    [InlineData("bearing", 9)]
    [InlineData("street", 16)]
    [InlineData("chess", 38)]
    [InlineData("sponza", 114)]
    [InlineData("workshop", 219)]
    [InlineData("lens-chamber", 150)]
    public void ASampleOfFluintIsWhole(string id, int objects)
    {
        Show();
        Start.Run($"sample.{id}");
        _lab.Frame(3);
        Assert.False(Start.IsOpen);
        Assert.True(Level.Objects().Count >= objects, $"{Level.Objects().Count} objects");
        Assert.False(Level.IsModified);
        Assert.DoesNotContain("missing", _lab.Ask("level-check", new { }).Message ?? "");
    }

    [Fact]
    public void ArrowsMoveThroughEverythingAndEnterTakesIt()
    {
        Show();
        _lab.Press(Key.Right, ImGuiKey.RightArrow);
        Assert.Equal("sample.blocks", Start.Chosen);
        _lab.Press(Key.Right, ImGuiKey.RightArrow);
        Assert.Equal("sample.ready", Start.Chosen);
        for (var row = 0; row < 3; row++)
        {
            _lab.Press(Key.Down, ImGuiKey.DownArrow);
        }

        Assert.Equal("sample.workshop", Start.Chosen); // Three beside each other, and nothing is below the third row.
        _lab.Press(Key.Up, ImGuiKey.UpArrow);
        _lab.Press(Key.Up, ImGuiKey.UpArrow);
        _lab.Press(Key.Left, ImGuiKey.LeftArrow);
        _lab.Press(Key.Left, ImGuiKey.LeftArrow);
        Assert.Equal(StartScreen.New, Start.Chosen);
        _lab.Press(Key.Right, ImGuiKey.RightArrow);
        _lab.Press(Key.Enter, ImGuiKey.Enter);
        Assert.False(Start.IsOpen);
        Assert.Single(Level.Objects());
    }

    [Fact]
    public void AClickOnASampleOpensIt()
    {
        Show();
        var hover = _lab.Find(700, 60, 800, () => ImGui.GetIO().WantCaptureMouse && _lab.Map.State.Panes.Count > 0 && ImGui.IsMouseHoveringRect(new Vector2(650, 150), new Vector2(750, 400), false));
        _lab.Click(hover);
        Assert.False(Start.IsOpen);
        Assert.Single(Level.Objects());
    }

    [Fact]
    public void ItGoesWhenAProgramOpensOrBuildsSomething()
    {
        Show();
        Build();
        _lab.Frame();
        Assert.False(Start.IsOpen);

        Show();
        Assert.True(Start.IsOpen); // The work of the person is behind it.
        _lab.Workspace.Current = _lab.Documents.Create();
        _lab.Workspace.Documents.Add(_lab.Workspace.Current);
        _lab.Frame();
        Assert.False(Start.IsOpen);
    }

    [Fact]
    public void WhoeverOpensALevelBeforeTheFirstPictureNeverSeesIt()
    {
        _lab.Workspace.Start.Show();
        Build();
        _lab.Frame();
        Assert.False(Start.IsOpen);
    }

    [Fact]
    public void ItSurvivesAnotherVersionOfTheEditor()
    {
        Build();
        Show();
        _lab.Reopen();
        Assert.True(Start.IsOpen);
    }

    [Fact]
    public void AgentsSeeTheSameAndHaveCommands()
    {
        SaveAs("tower");
        Restart("second");
        Assert.True(_lab.Ask("start-show", new { }).Status == CommandStatus.Success);
        _lab.Frame(2);
        Assert.True(Start.IsOpen);
        var list = _lab.Ask("start", new { }).Message;
        Assert.Contains("tower", list);
        Assert.Contains("Blocks", list);

        // Which file of the computer is opened is for the person to choose.
        Assert.True(_lab.Panels.Read(StartPanel.PanelId).Controls.Single(control => control.Id == StartScreen.Choose).IsPersonOnly);
        Assert.True(_lab.Ask("start-open", new { name = "tower" }).Status == CommandStatus.Success);
        _lab.Frame(2);
        Assert.False(Start.IsOpen);
        Assert.Equal(LevelFiles.PathFor("tower"), Level.Path);
        Assert.False(_lab.Ask("start-open", new { name = "nowhere" }).Status == CommandStatus.Success);
    }

    [Fact]
    public void ThePictureIsTheMiddleOfTheViewAndSmall()
    {
        // The left half of the window is red. The view is in the right one, which is green, and is twice as wide as the picture needs.
        var pixels = new byte[1600 * 400 * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i / 4 % 1600 < 800 ? i : i + 1] = 200;
        }

        var picture = RecentLevels.Shrink(new WindowImage(1600, 400, pixels, new Layer.Mathematics.Vector2(2, 2)), new MapPane(new Layer.Mathematics.Vector2(400, 0), new Layer.Mathematics.Vector2(400, 200)));
        Assert.Equal((320, 200), (picture.Width, picture.Height));
        Assert.All(Enumerable.Range(0, 320 * 200), i => Assert.Equal((0, 200, 0, 255), (picture.Pixels[i * 4], picture.Pixels[i * 4 + 1], picture.Pixels[i * 4 + 2], picture.Pixels[i * 4 + 3])));
    }

    [Fact]
    public void AnotherFolderIsOpenedAtTheLevelThatWasChangedLast()
    {
        var folder = Path.Combine(_root, "town");
        foreach (var (name, hour) in new[] { ("old", 1), ("deep/new", 3), ("between", 2) })
        {
            SaveAs("made");
            var to = Path.Combine(folder, "levels", $"{name}.level");
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(Path.Combine(_lab.Workspace.ProjectFolder, "levels", "made.level"), to);
            File.SetLastWriteTimeUtc(to, new DateTime(2026, 1, 1, hour, 0, 0, DateTimeKind.Utc));
        }

        // Nothing changes until the person has chosen.
        Show();
        var before = _lab.Workspace.ProjectFolder;
        Folders.Asked = null;
        Door.ChooseFolder();
        _lab.Frame(3);
        Assert.Equal(_root, Folders.From);
        Assert.Equal(before, _lab.Workspace.ProjectFolder);
        Answer(folder);
        Assert.Equal((folder, "levels/deep/new.level"), (_lab.Workspace.ProjectFolder, Level.Path));
        Assert.False(Start.IsOpen);

        // The folder of the levels is not a project of its own.
        Choose(Path.Combine(folder, "levels"));
        Assert.Equal(folder, _lab.Workspace.ProjectFolder);
        Assert.Contains(Start.Last, entry => entry.Title == "new");
    }

    [Fact]
    public void WhoChoosesNothingKeepsEverything_AndAnEmptyFolderIsANewProject()
    {
        SaveAs("tower");
        var (before, level) = (_lab.Workspace.ProjectFolder, Level);
        Choose(null);
        Assert.Equal((before, level), (_lab.Workspace.ProjectFolder, Level));

        var empty = Directory.CreateDirectory(Path.Combine(_root, "empty"));
        File.WriteAllText(Path.Combine(empty.FullName, ".DS_Store"), "");
        Choose(empty.FullName + Path.DirectorySeparatorChar);
        Assert.Equal(empty.FullName, _lab.Workspace.ProjectFolder);
        Assert.Null(Level.Path);
        Assert.Empty(Level.Objects());
        SaveAs("first");
        Assert.True(File.Exists(Path.Combine(empty.FullName, "levels", "first.level")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFolderThatIsNoProjectIsRefusedWhereThePersonIsLooking(bool onTheStartScreen)
    {
        SaveAs("tower");
        var (before, level) = (_lab.Workspace.ProjectFolder, Level);
        var papers = Directory.CreateDirectory(Path.Combine(_root, "papers", "deep")).Parent!.FullName;
        File.WriteAllText(Path.Combine(papers, "deep", "hidden.level"), "it is not looked for so far down");
        if (onTheStartScreen)
        {
            Show();
        }

        Choose(papers);
        Assert.Equal((before, level), (_lab.Workspace.ProjectFolder, Level));
        Assert.Contains("papers", onTheStartScreen ? Start.Problem : _lab.Map.Message.Text);
    }

    [Fact]
    public void WhatIsNotSavedIsAskedAboutBeforeAnotherFolder()
    {
        var before = _lab.Workspace.ProjectFolder;
        Build();
        Choose(Directory.CreateDirectory(Path.Combine(_root, "other")).FullName);
        Assert.NotNull(_lab.Window.Files.Question);
        Assert.Equal(before, _lab.Workspace.ProjectFolder);
        _lab.Window.Files.GoOn();
        Assert.Equal(Path.Combine(_root, "other"), _lab.Workspace.ProjectFolder);
    }

    private FolderDoor Door => (FolderDoor)Start.Door;

    private TestFolders Folders => (TestFolders)_lab.Packet.GetSingleton<IFolderDialog>();

    private void Choose(string? folder)
    {
        Door.ChooseFolder();
        Answer(folder);
    }

    private void Answer(string? folder)
    {
        Folders.Asked!.SetResult(folder);
        _lab.Frame(3);
    }

    private void Show()
    {
        _lab.Workspace.Start.Show(Level);
        _lab.Frame(3);
        Assert.True(Start.IsOpen);
    }

    private void Build()
    {
        _lab.Map.Session.Selection = LevelSelection.Empty;
        Assert.True(_lab.Ask("level-edit", new { operations = new[] { new { op = "create_box", min = new[] { 0, 0, 0 }, max = new[] { 1, 1, 1 } } } }) is var made && made.Status == CommandStatus.Success, made?.Message);
    }

    private void SaveAs(string name)
    {
        Build();
        Assert.True(_lab.Window.Files.SaveAs(name));
        _lab.Frame(2);
    }

    private void Restart(string folder = "first")
    {
        _lab.Dispose();
        _lab = Open(folder);
    }

    private WindowLab Open(string folder = "first")
    {
        var lab = new WindowLab(states: _states, folder: Path.Combine(_root, folder), more: [typeof(TestSamples), typeof(TestFolders)]);
        ((FolderDoor)lab.Window.Start.Door).Copies = Path.Combine(_root, "copies");
        return lab;
    }

    public sealed class TestFolders : IFolderDialog
    {
        public TaskCompletionSource<string?>? Asked;

        public string? From;

        public bool IsAvailable => true;

        public Task<string?> ChooseAsync(string message, string? from = null)
        {
            (Asked, From) = (new TaskCompletionSource<string?>(), from);
            return Asked.Task;
        }
    }

    public sealed class TestSamples : ISampleSource
    {
        private const string Box = """[{"op":"create_box","min":[0,0,0],"max":[1,1,1]}]""";

        public IReadOnlyList<Sample> Samples { get; } =
        [
            new("ready", "Ready", () => [new ProjectFile(LevelOperations.FileName, Encoding.UTF8.GetBytes(Box))]) { Place = -1 },
            new("blocks", "Blocks", () => [new ProjectFile(LevelOperations.FileName, Encoding.UTF8.GetBytes(Box)), new ProjectFile("scripts/note.script", "{}"u8.ToArray())]) { Place = -2 }
        ];
    }
}
