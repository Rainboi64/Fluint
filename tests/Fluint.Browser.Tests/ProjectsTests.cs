//
// ProjectsTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.IO.Compression;
using System.Text;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Modularity;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Playing;
using Fluint.Layer.Runtime;
using Fluint.Layer.Scripts;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Windowing.Browser;
using Xunit;

namespace Fluint.Browser.Tests;

/// <summary>Fluint as in the page, with its modules built in, but without a window: files that somebody drops there, and runs.</summary>
public sealed class ProjectsTests : IDisposable
{
    private const string Level = """{"fluint_level":1,"unit":"metre","axes":"right-handed, x east, y up, z south"}""" + "\n";

    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-page-").FullName;
    private readonly ModulePacket _packet;
    private readonly Projects _projects;
    private readonly LevelWorkspace _workspace;

    public ProjectsTests()
    {
        (_packet, _workspace, _projects) = Begin(false);
    }

    public void Dispose()
    {
        _packet.Dispose();
        Directory.Delete(_folder, true);
    }

    private (ModulePacket, LevelWorkspace, Projects) Begin(bool inSlices)
    {
        var workspace = new LevelWorkspace(Path.Combine(_folder, "none"));
        var manager = new InstanceManager(new StartupManifest([], "", ""), configureServices: services =>
        {
            services.AddInstance(workspace);
            if (inSlices)
            {
                services.AddModule(typeof(Slices));
                services.Prefer(typeof(IBackground).FullName!, typeof(Slices).FullName!);
            }
        }, builtIn: BuiltIn.Modules());
        var packet = manager.Instances[manager.CreateInstance<PageInstance>()].Packet;
        return (packet, workspace, new Projects(workspace, packet.GetSingleton<ILevelDocuments>(), packet.GetSingleton<ILevelEditor>(), Path.Combine(_folder, inSlices ? "slices" : "threads")));
    }

    private static byte[] Zip(params (string Path, string Text)[] files)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var (path, text) in files)
            {
                using var entry = archive.CreateEntry(path).Open();
                entry.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return stream.ToArray();
    }

    private static string Sample(string name)
    {
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", name));
    }

    [Fact]
    public void AFolderInAZip_IsAProject()
    {
        _projects.Open("town.zip", Zip(("town/levels/b.level", Level), ("town/levels/a.level", Level), ("town/scripts/door.script", "x"), ("__MACOSX/town/._x", "x"), ("town/.DS_Store", "x")));
        Assert.Equal(["levels/a.level", "levels/b.level"], _projects.Levels);
        Assert.Equal("levels/a.level", _workspace.Current!.Path);
        Assert.True(File.Exists(Path.Combine(_workspace.ProjectFolder, "scripts", "door.script")));
        _projects.Open("levels/b.level");
        Assert.Equal("levels/b.level", Assert.Single(_workspace.Documents).Path);
    }

    [Fact]
    public void ALevelAlone_GetsAProjectOfItsOwn_AndTheOneBeforeIsGone()
    {
        _projects.Open("one.level", Encoding.UTF8.GetBytes(Level));
        var before = _workspace.ProjectFolder;
        _projects.Open("two.level", Encoding.UTF8.GetBytes(Level));
        Assert.Equal(["levels/two.level"], _projects.Levels);
        Assert.False(Directory.Exists(before));
    }

    [Fact]
    public void AnotherProjectHasOtherFilesAtOnce()
    {
        var files = _packet.GetSingleton<IVirtualFileSystem>();
        _projects.Open("one.level", Encoding.UTF8.GetBytes(Level));
        var before = files.Revision;
        _projects.Open("two.level", Encoding.UTF8.GetBytes(Level));
        Assert.True(files.Revision > before);
    }

    [Fact]
    public void ABuiltInModule_IsKnown_ButCannotBeSwapped()
    {
        var module = Assert.Single(_packet.Resolve<IModuleSwapper>().Modules, module => module.Name == "Fluint.Growing");
        Assert.Equal(SwapLevel.RestartRequired, module.Level);
        Assert.Contains("part of the program", module.Reason);
    }

    [Theory]
    [InlineData("old.fluint", "older version")]
    [InlineData("photo.png", "neither a level nor a project")]
    [InlineData("broken.zip", "cannot be unpacked")]
    [InlineData("broken.level", "")]
    [InlineData("empty.zip", "no level")]
    public void WhatIsNoLevel_SaysSo_AndChangesNothing(string name, string says)
    {
        _projects.Open("one.level", Encoding.UTF8.GetBytes(Level));
        var (level, folder) = (_workspace.Current, _workspace.ProjectFolder);
        var exception = Assert.Throws<LevelEditException>(() => _projects.Open(name, name == "empty.zip" ? Zip(("a.txt", "x")) : [1, 2, 3]));
        Assert.Contains(says, exception.Message);
        Assert.Equal((level, folder), (_workspace.Current, _workspace.ProjectFolder));
        Assert.True(Directory.Exists(folder));
        Assert.Single(Directory.GetDirectories(Path.Combine(_folder, "threads")));
    }

    [Fact]
    public void AZipCannotWriteOutsideOfItsFolder()
    {
        _projects.Open("bad.zip", Zip(("../../outside.txt", "x"), ("..\\..\\outside.txt", "x"), ("/outside.txt", "x"), ("levels/a.level", Level)));
        Assert.Empty(Directory.GetFiles(_folder, "outside.txt", SearchOption.AllDirectories));
        Assert.False(File.Exists("/outside.txt"));
    }

    [Fact]
    public void ALevelWithScripts_RunsTheSame_InSlicesAndWithThreads()
    {
        (string, string)[] files = [("operations.json", Sample("drums.json")), .. ((string[])["bell", "walk", "drop"]).Select(name => ($"scripts/{name}.script", Sample($"{name}.script")))];
        var (packet, _, projects) = Begin(true);
        using var _ = packet;
        Assert.IsType<Slices>(packet.GetSingleton<IBackground>());
        string[] places =
        [
            .. new[] { (_packet, _projects), (packet, projects) }.Select(one =>
                Run.Measure(one.Item2.Open("drums.zip", Zip(files)), one.Item1.GetSingleton<ILevelRunner>(), 3)[..].Split('\n', 3)[2])
        ];
        Assert.Contains("thing", places[0]);
        Assert.Equal(places[0], places[1]);
    }

    [Fact]
    public void ATreeGrowsTheSame_InSlicesAndWithThreads()
    {
        var (packet, _, projects) = Begin(true);
        using var _ = packet;
        var grown = new[] { (_packet, _projects), (packet, projects) }.Select(one =>
        {
            one.Item2.Open("wood.zip", Zip(("levels/a.level", Level), ("scripts/tree.script", Sample("leafy-tree.script"))));
            var calculator = one.Item1.GetSingleton<IGrowthCalculator>();
            var result = calculator.Grow(new GrowthStart("scripts/tree.script", 7, calculator.SettingsOf("scripts/tree.script"), default), null, CancellationToken.None);
            return string.Join('\n', result.Pieces);
        }).ToArray();
        Assert.Contains("\n", grown[0]);
        Assert.Equal(grown[0], grown[1]);
    }

    [Fact]
    public void WhatIsGettingReady_ChangesNothingUntilItIsShown()
    {
        _projects.Open("one.level", Encoding.UTF8.GetBytes(Level));
        var (level, folder) = (_workspace.Current, _workspace.ProjectFolder);
        var show = _projects.Prepare("two.level", Encoding.UTF8.GetBytes(Level));
        Assert.Equal((level, folder), (_workspace.Current, _workspace.ProjectFolder));
        Assert.Same(show(), _workspace.Current);
        Assert.Equal("levels/two.level", _workspace.Current!.Path);
    }

    private Keeper KeeperOf(Action<byte[]> keep)
    {
        return new Keeper(_workspace, _packet.GetSingleton<ILevelDocuments>(), _packet.GetSingleton<IVirtualFileSystem>(), keep);
    }

    private void Edit(string name)
    {
        var session = LevelWorkspace.SessionFor(_workspace.Current!, "tester", LevelUserKind.Person);
        Assert.True(_packet.GetSingleton<ILevelEditor>().ExecuteJson(session, $$"""{"op":"create_box","name":"{{name}}","min":[0,0,0],"max":[1,1,1]}""").Ok);
    }

    [Fact]
    public void WhatWasKept_OpensAsItWas()
    {
        _projects.Open("town.zip", Zip(("levels/a.level", Level), ("scripts/door.script", "x")));
        Edit("tower");
        _workspace.Documents.Add(_packet.GetSingleton<ILevelDocuments>().Create()); // It was never saved.
        _workspace.Current = _workspace.Documents[1];
        Edit("idea");
        var kept = KeeperOf(_ => { }).Pack();

        _projects.Open("other.level", Encoding.UTF8.GetBytes(Level));
        _projects.Open(Keeper.Name, kept);
        Assert.Equal(2, _workspace.Documents.Count);
        Assert.Same(_workspace.Documents[1], _workspace.Current);
        Assert.Single(_workspace.Current!.FindByName("idea"));
        Assert.Null(_workspace.Current.Path);
        var town = _workspace.Documents[0];
        Assert.Single(town.FindByName("tower"));
        Assert.True(town.IsModified);
        Assert.Equal("x", File.ReadAllText(Path.Combine(_workspace.ProjectFolder, "scripts", "door.script")));
        Assert.Equal(Level.Length, new FileInfo(Path.Combine(_workspace.ProjectFolder, "levels", "a.level")).Length);

        // The file is still the one that was opened, so saving asks nothing.
        _packet.GetSingleton<ILevelDocuments>().Save(town);
        Assert.False(town.IsModified);
        Assert.False(Directory.Exists(Path.Combine(_workspace.ProjectFolder, ".kept")));
    }

    [Fact]
    public void ItIsKeptWhenTheHandRests_AndNowAndThenWhenItDoesNot()
    {
        _projects.Open("one.level", Encoding.UTF8.GetBytes(Level));
        var kept = 0;
        var keeper = KeeperOf(_ => kept++);
        keeper.Begin();
        var time = TimeSpan.Zero;
        void Pass(TimeSpan by)
        {
            keeper.Update(time += by);
        }

        Pass(Keeper.Longest);
        Assert.Equal(0, kept); // Nothing has happened.
        Edit("a");
        Pass(TimeSpan.Zero);
        Pass(Keeper.Rest / 2);
        Assert.Equal(0, kept);
        Pass(Keeper.Rest / 2);
        Assert.Equal(1, kept);
        Pass(Keeper.Longest);
        Assert.Equal(1, kept);

        for (var i = 0; i < 20; i++)
        {
            Edit($"b{i}");
            Pass(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(2, kept);
    }

    [Fact]
    public void AScriptOnItsOwn_NeedsAThread_AndSaysSo()
    {
        var (packet, workspace, projects) = Begin(true);
        using var _ = packet;
        projects.Open("drums.zip", Zip(("levels/a.level", Level), ("scripts/bell.script", Sample("bell.script"))));
        var session = LevelWorkspace.SessionFor(workspace.Current!, "tester", LevelUserKind.Person);
        var exception = Assert.Throws<LevelEditException>(() => packet.GetSingleton<IScriptRunner>().Start(session, new RunStart { Path = "scripts/bell.script" }));
        Assert.Contains("browser", exception.Message);
        Assert.Empty(packet.GetSingleton<IRunPlayer>().GetAll(new RunTarget(workspace.Current!)));
    }
}
