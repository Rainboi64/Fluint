//
// MapFilesTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Levels.Tests;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>The file menu without its window.</summary>
public sealed class MapFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-menu-").FullName;
    private readonly TestHost _host;
    private readonly MapFiles _files;
    private (string Text, bool IsProblem) _said;

    public MapFilesTests()
    {
        _host = new TestHost(workspace: new LevelWorkspace(_folder));
        _files = new MapFiles(_host.Workspace, _host.Documents, _host.Project, _host.Export, _host.Packet.GetSingleton<IBackground>(), (text, isProblem) => _said = (text, isProblem));
        _files.New();
    }

    private LevelDocument Current => _host.Workspace.Current!;

    private string LevelFile => Path.Combine(_folder, "levels", "house.level");

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_folder, true);
    }

    private void Edit(string name)
    {
        var session = LevelWorkspace.SessionFor(Current, "tester", LevelUserKind.Person);
        Assert.True(_host.Editor.ExecuteJson(session, $$"""{"op": "create_box", "name": "{{name}}", "min": [0,0,0], "max": [1,1,1]}""").Ok);
    }

    [Fact]
    public void ALevelIsSavedListedOpenedAndExported()
    {
        Edit("box");
        Assert.False(_files.Save()); // It has no name yet.
        Assert.False(_files.Exists("house"));
        Assert.True(_files.SaveAs("house"));
        Assert.Equal(("Saved levels/house.level", false), _said);
        Assert.Equal("house", MapFiles.NameOf(Current));
        Assert.True(_files.Export("house", "glb"));
        Patient.Until(() =>
        {
            _files.FollowExports();
            return !_files.IsExporting;
        });
        Assert.Equal(("Exported exports/house.glb", false), _said);
        Assert.True(File.Exists(Path.Combine(_folder, "exports", "house.glb")));

        var (name, path, changed) = Assert.Single(_files.List());
        Assert.Equal(("house", "levels/house.level"), (name, path));
        Assert.Equal(DateTime.Today, changed.Date);

        _files.New();
        Assert.True(_files.Exists("house"));
        Assert.False(_files.Exists("other"));
        _files.Open(path);
        Assert.Single(Current.FindByName("box"));
        Assert.False(_files.SaveAs("../house"));
        Assert.True(_said.IsProblem);
    }

    [Fact]
    public void APrefabOpensBesideTheLevelAndTheWayBackKeepsBoth()
    {
        Edit("box");
        var house = Current;
        _files.NewPrefab(); // No question about the unsaved level, because it stays open.
        Assert.Null(_files.Question);
        Assert.True(Current.IsPrefab);
        Assert.Equal("Untitled (prefab)", _files.TitleOf(Current));
        Assert.Same(house, _files.Previous);
        Edit("leaf");
        Assert.True(_files.SaveAs("door"));
        Assert.Equal("prefabs/door.prefab", Current.Path);
        var door = Current;

        // From one prefab into another, and back the same way.
        _files.NewPrefab();
        Assert.True(_files.Exists("door"));
        Edit("bolt");
        _files.GoBack();
        Assert.Contains("not saved", _said.Text);
        Assert.Same(door, Current);
        _files.GoBack();
        Assert.Same(house, Current);
        Assert.Null(_files.Previous);
        Assert.Equal(3, _host.Workspace.Documents.Count);
        Assert.True(house.IsModified);

        _files.Open("prefabs/door.prefab");
        Assert.Same(door, Current); // Not read twice, so its undo steps are still there.
        Assert.Same(house, _files.Previous);
        Assert.Equal(["door"], _files.List().Select(file => file.Name));
    }

    [Fact]
    public void TheEmptyLevelOfTheStartMakesRoomForAPrefab()
    {
        _files.NewPrefab();
        Assert.True(Assert.Single(_host.Workspace.Documents).IsPrefab);
        Assert.Null(_files.Previous);
    }

    [Fact]
    public void ALevelSavedAsAPrefabStaysOpenAndUnchanged()
    {
        Edit("box");
        _files.SaveAs("house");
        Edit("second");
        var (level, before) = (Current, File.ReadAllText(LevelFile));
        Assert.Equal("house", _files.FreePrefabName("house"));
        Assert.True(_files.SaveAsPrefab("house"));
        Assert.Contains("was not changed", _said.Text);
        Assert.Same(level, Current);
        Assert.Equal(("levels/house.level", true, false), (level.Path, level.IsModified, level.IsPrefab));
        Assert.Equal(before, File.ReadAllText(LevelFile));
        Assert.Equal(2, _host.Documents.Open("prefabs/house.prefab").Objects().Count);
        Assert.True(_files.Exists("house", true));
        Assert.Equal("house-2", _files.FreePrefabName("house"));
    }

    [Fact]
    public void AnOldLevelIsSavedAsTextAndKept()
    {
        Edit("box");
        var file = Path.Combine(_folder, "house.fluint");
        OldLevelFile.Write(file, Current);
        var bytes = File.ReadAllBytes(file);
        _host.Workspace.Documents.Clear();
        _host.Workspace.Current = null;

        Assert.Equal("house.fluint", Assert.Single(_files.List()).Name);
        _files.Open("house.fluint");
        Assert.True(_files.Save());
        Assert.Equal(("Saved levels/house.level. The old file house.fluint stays as it was", false), _said);
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Equal(["house", "house.fluint"], _files.List().Select(level => level.Name).Order());
    }

    [Fact]
    public void ALevelThatChangedOnDiskIsReplacedOrReadAgainOnlyWhenChosen()
    {
        Edit("box");
        _files.SaveAs("house");
        Edit("mine");
        var other = File.ReadAllText(LevelFile).Replace("\"box\"", "\"theirs\"");
        File.WriteAllText(LevelFile, other);

        Assert.False(_files.Save());
        Assert.True(_said.IsProblem);
        Assert.Contains("Save as", _said.Text);
        Assert.Equal(other, File.ReadAllText(LevelFile));

        // Opening it again asks about the unsaved changes first.
        _files.Open("levels/house.level");
        Assert.Same(Current, _files.Question);
        _files.GoOn();
        Assert.Single(_host.Workspace.Documents);
        Assert.Single(Current.FindByName("theirs"));
        Assert.Empty(Current.FindByName("mine"));

        // Or the own version wins, which the dialog announces with "exists already and will be replaced".
        Edit("mine");
        File.WriteAllText(LevelFile, other + "\n");
        Patient.Until(() => _files.Exists("house"));
        Assert.True(_files.SaveAs("house"));
        Assert.Contains("mine", File.ReadAllText(LevelFile));
        Assert.False(_files.Exists("house"));
        Assert.True(_files.Save());
    }

    private sealed class Outside : IOutsideFiles
    {
        public Action? Arrived;
        public readonly List<(string Name, byte[] Content)> Given = [];

        public IReadOnlyList<OutsideProject> Samples => [];

        public void AskForFile()
        {
        }

        public void AskForSample(string id)
        {
        }

        public Action? TakeArrived()
        {
            return Interlocked.Exchange(ref Arrived, null);
        }

        public void Give(string name, byte[] content)
        {
            Given.Add((name, content));
        }
    }

    [Fact]
    public void WhatArrivesFromOutside_AsksAboutUnsavedWorkFirst()
    {
        var outside = new Outside();
        var files = new MapFiles(_host.Workspace, _host.Documents, _host.Project, _host.Export, _host.Packet.GetSingleton<IBackground>(), (_, _) => { }, null, outside);
        var opened = 0;
        files.FollowOutside();
        outside.Arrived = () => opened++;
        files.FollowOutside();
        Assert.Equal(1, opened);

        Edit("box");
        outside.Arrived = () => opened++;
        files.FollowOutside();
        Assert.Equal(1, opened);
        Assert.Same(Current, files.Question);
        files.GoOn();
        Assert.Equal(2, opened);
    }

    private sealed class Shelf : IProjectShelf
    {
        public IReadOnlyList<ShelvedProject> All => [];
        public string? Current => null;
        public bool IsKept { get; set; }
        public ShelfRoom? Room => null;
        public string? Problem => null;
        public bool HasFolders => false;

        public TextureView? PictureOf(string id)
        {
            return null;
        }

        public void New(string? name = null)
        {
        }

        public void Begin(string name, IReadOnlyList<ProjectFile> files)
        {
        }

        public void Open(string id)
        {
        }

        public void OpenFolder()
        {
        }

        public void Rename(string id, string name)
        {
        }

        public void Copy(string id)
        {
        }

        public void Delete(string id)
        {
        }

        public void Give()
        {
        }
    }

    [Fact]
    public void WhatIsKeptAnyway_IsNoQuestion()
    {
        var (outside, shelf, opened) = (new Outside(), new Shelf { IsKept = true }, 0);
        using var files = new MapFiles(_host.Workspace, _host.Documents, _host.Project, _host.Export, _host.Packet.GetSingleton<IBackground>(), (_, _) => { }, null, outside, shelf);
        Edit("box");
        Assert.False(files.HasUnsaved);
        outside.Arrived = () => opened++;
        files.FollowOutside();
        Assert.Equal((1, null), (opened, files.Question));
        shelf.IsKept = false;
        Assert.True(files.HasUnsaved);
        outside.Arrived = () => opened++;
        files.FollowOutside();
        Assert.Equal((1, Current), (opened, files.Question));
    }

    [Fact]
    public void ADownloadHasTheLevelAsItIsNow_AndDoesNotCountAsSaved()
    {
        var outside = new Outside();
        var files = new MapFiles(_host.Workspace, _host.Documents, _host.Project, _host.Export, _host.Packet.GetSingleton<IBackground>(), (_, _) => { }, null, outside);
        Edit("box");
        files.Download();
        var (name, content) = Assert.Single(outside.Given);
        Assert.EndsWith(".level", name);
        Assert.Single(_host.Documents.FromBytes(content).FindByName("box"));
        Assert.True(Current.IsModified);
        Assert.True(files.Export("house", "glb"));
        Edit("later"); // It is written as it was when the person asked.
        files.Dispose();
        Assert.Contains("box", Encoding.UTF8.GetString(outside.Given[1].Content));
        Assert.DoesNotContain("later", Encoding.UTF8.GetString(outside.Given[1].Content));
        Assert.Equal("house.glb", outside.Given[1].Name);
    }
}
