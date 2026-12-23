//
// MapFilesTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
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
        _files = new MapFiles(_host.Workspace, _host.Documents, _host.Project, _host.Export, (text, isProblem) => _said = (text, isProblem));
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
        Assert.Equal("exports/house.glb", _files.Export("house", "glb"));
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
        Assert.True(SpinWait.SpinUntil(() => _files.Exists("house"), TimeSpan.FromSeconds(20)));
        Assert.True(_files.SaveAs("house"));
        Assert.Contains("mine", File.ReadAllText(LevelFile));
        Assert.False(_files.Exists("house"));
        Assert.True(_files.Save());
    }
}
