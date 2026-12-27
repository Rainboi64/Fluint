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
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Runtime;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Windowing.Browser;
using Xunit;

namespace Fluint.Browser.Tests;

/// <summary>Fluint as in the page, with its modules built in, but without a window: files that somebody drops there.</summary>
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

    [Fact]
    public void AFolderInAZip_IsAProject()
    {
        _projects.Open("town.zip", Zip(("town/levels/b.level", Level), ("town/levels/a.level", Level), ("town/materials/door.script", "x"), ("__MACOSX/town/._x", "x"), ("town/.DS_Store", "x")));
        Assert.Equal(["levels/a.level", "levels/b.level"], _projects.Levels);
        Assert.Equal("levels/a.level", _workspace.Current!.Path);
        Assert.True(File.Exists(Path.Combine(_workspace.ProjectFolder, "materials", "door.script")));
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
        var module = Assert.Single(_packet.Resolve<IModuleSwapper>().Modules, module => module.Name == "Fluint.Levels.Blocks");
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
    public void AMaterialWithAScript_LooksTheSame_InSlicesAndWithThreads()
    {
        var (packet, _, projects) = Begin(true);
        using var _ = packet;
        Assert.IsType<Slices>(packet.GetSingleton<IBackground>());
        var colors = new[] { (_packet, _projects), (packet, projects) }.Select(one =>
        {
            one.Item2.Open("moss.zip", Zip(("levels/a.level", Level), ("materials/moss.script", """
                {"fluint_script":1}
                {"name":"here","box":"point"}
                {"name":"spots","box":"noise","from":{"at":"here.at"}}
                {"name":"color","box":"mix","from":{"by":"spots"},"set":{"a":"#406020","b":"#808080"}}
                {"name":"surface","box":"surface","from":{"color":"color"}}
                """)));
            var material = one.Item1.GetSingleton<IMaterialScripts>().Load("moss")!;
            return material.Average;
        }).ToArray();
        Assert.NotEqual(default, colors[0]);
        Assert.Equal(colors[0], colors[1]);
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
}
