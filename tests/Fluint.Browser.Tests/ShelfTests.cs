//
// ShelfTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.IO.Compression;
using System.Text;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Keeping;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Runtime;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;
using Xunit;

namespace Fluint.Browser.Tests;

/// <summary>Several projects in one browser, in one tab or in two, with a store in memory.</summary>
public sealed class ShelfTests : IDisposable
{
    private const string Level = """{"fluint_level":1,"unit":"metre","axes":"right-handed, x east, y up, z south"}""" + "\n";

    private readonly MemoryStore.Database _database = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-shelf-").FullName;
    private readonly List<Tab> _tabs = [];

    public void Dispose()
    {
        foreach (var tab in _tabs)
        {
            tab.Packet.Dispose();
        }

        Directory.Delete(_folder, true);
    }

    /// <summary>A page that was loaded just now.</summary>
    private Tab Load(string? open = null)
    {
        var tab = new Tab(_database, Path.Combine(_folder, $"{_tabs.Count}"));
        _tabs.Add(tab);
        tab.Store.List();
        tab.Pass();
        if (open != null)
        {
            tab.Store.Read(open);
            tab.Pass();
        }

        return tab;
    }

    private sealed class Tab
    {
        public readonly List<(string Name, byte[] Content)> Given = [];
        public readonly ModulePacket Packet;
        public readonly List<string> Said = [];
        public readonly Shelf Shelf;
        public readonly MemoryStore Store;
        public readonly LevelWorkspace Workspace;
        private TimeSpan _time;

        public Tab(MemoryStore.Database database, string folder)
        {
            (Store, Workspace) = (new MemoryStore(database), new LevelWorkspace(Path.Combine(folder, "none")));
            var manager = new InstanceManager(new StartupManifest([], "", ""), configureServices: services => services.AddInstance(Workspace), builtIn: BuiltIn.Modules());
            Packet = manager.Instances[manager.CreateInstance<PageInstance>()].Packet;
            var documents = Packet.GetSingleton<ILevelDocuments>();
            Shelf = new Shelf(Store);
            Shelf.Connect(Workspace, new Projects(Workspace, documents, Packet.GetSingleton<ILevelEditor>(), folder), new Keeper(Workspace, documents, Packet.GetSingleton<IVirtualFileSystem>(), Store),
                Packet.GetSingleton<IBackground>(), null, null, new Shelf.Surroundings(show => show(), _ => { }, (text, _) => Said.Add(text), (name, content) => Given.Add((name, content))));
        }

        public string Root => Workspace.ProjectFolder;

        public LevelDocument Current => Workspace.Current!;

        /// <summary>A few frames.</summary>
        public void Pass(TimeSpan each = default)
        {
            for (var i = 0; i < 4; i++)
            {
                Store.Answer(Shelf);
                Shelf.Update(_time += each);
            }

            Store.Answer(Shelf);
        }

        public void Rest()
        {
            Pass(KeepTimer.Rest);
        }

        public void Edit(string name)
        {
            var session = LevelWorkspace.SessionFor(Current, "tester", LevelUserKind.Person);
            Assert.True(Packet.GetSingleton<ILevelEditor>().ExecuteJson(session, $$"""{"op":"create_box","name":"{{name}}","min":[0,0,0],"max":[1,1,1]}""").Ok);
        }

        public string IdOf(string name)
        {
            return Shelf.All.Single(project => project.Name == name).Id;
        }

        public void Bring(string name, params (string Path, string Text)[] files)
        {
            Shelf.Bring(name, name.EndsWith(".zip", StringComparison.Ordinal) ? Zip(files) : Encoding.UTF8.GetBytes(Level), true);
            Pass();
        }

        public byte[] Give()
        {
            Shelf.Give();
            Patient.Until(() =>
            {
                Pass();
                return Given.Count > 0;
            });
            return Given[^1].Content;
        }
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

    private static Dictionary<string, string> FilesOf(string root)
    {
        return Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(path => Path.GetRelativePath(root, path).Replace('\\', '/'), path => Convert.ToHexString(File.ReadAllBytes(path)));
    }

    [Fact]
    public void ASample_IsAProjectWithTheFirstChange()
    {
        var tab = Load();
        tab.Shelf.Bring("world.zip", Zip(("world/levels/a.level", Level)), false);
        tab.Rest();
        var files = tab.Packet.GetSingleton<IVirtualFileSystem>();
        var before = files.Revision;
        files.CreateFolder("empty"); // Something has happened, and nothing worth keeping.
        Assert.True(files.Revision > before);
        tab.Rest();
        Assert.Empty(tab.Shelf.All);
        Assert.Null(tab.Shelf.Current);
        Assert.True(tab.Shelf.IsKept);
        tab.Edit("tower");
        Assert.False(tab.Shelf.IsKept);
        tab.Rest();
        Assert.Equal(("world", tab.Shelf.Current), (Assert.Single(tab.Shelf.All).Name, tab.IdOf("world")));
        Assert.True(tab.Shelf.IsKept);
    }

    [Fact]
    public void TwoProjects_KeepTheirOwnChanges_AlsoWhenThePageIsLoadedAgain()
    {
        var tab = Load();
        tab.Bring("town.zip", ("town/levels/a.level", Level), ("town/materials/door.script", "x"));
        tab.Edit("tower");
        tab.Workspace.Documents.Add(tab.Packet.GetSingleton<ILevelDocuments>().Create()); // It was never saved.
        tab.Workspace.Current = tab.Workspace.Documents[1];
        tab.Edit("idea");
        tab.Shelf.New("island"); // Before the hand has rested.
        tab.Pass();
        Assert.Equal("island", Path.GetFileName(tab.Root));
        tab.Edit("palm");
        tab.Shelf.Open(tab.IdOf("town"));
        tab.Pass();
        Check(tab);

        var island = tab.IdOf("island");
        tab.Store.Close();
        var again = Load(island);
        Assert.Single(again.Current.FindByName("palm"));
        again.Shelf.Open(again.IdOf("town"));
        again.Pass();
        Check(again);

        static void Check(Tab tab)
        {
            Assert.Equal(2, tab.Workspace.Documents.Count);
            Assert.Same(tab.Workspace.Documents[1], tab.Current);
            Assert.Single(tab.Current.FindByName("idea"));
            Assert.Null(tab.Current.Path);
            var town = tab.Workspace.Documents[0];
            Assert.Single(town.FindByName("tower"));
            Assert.True(town.IsModified);
            Assert.Equal("x", File.ReadAllText(Path.Combine(tab.Root, "materials", "door.script")));
            Assert.Equal(Level.Length, new FileInfo(Path.Combine(tab.Root, "levels", "a.level")).Length);
            Assert.False(Directory.Exists(Path.Combine(tab.Root, Keeper.Folder)));
        }
    }

    [Fact]
    public void BehindTheStartScreenIsAnEmptyProject_WhichIsKeptOnceSomebodyBuildsInIt()
    {
        var tab = Load();
        Assert.True(tab.Shelf.BeginEmpty());
        tab.Rest();
        Patient.Until(() => tab.Shelf.IsKept, tab.Rest); // So anything else can be opened without a question. The system may report the new folder a moment later.
        Assert.Empty(tab.Store.Saves);
        Assert.Null(tab.Shelf.Current);
        tab.Edit("tower");
        tab.Rest();
        Assert.Equal("project", Assert.Single(tab.Shelf.All).Name);
        Assert.False(tab.Shelf.BeginEmpty()); // There is one.
        Assert.Single(tab.Current.Objects());
    }

    [Fact]
    public void WhatWasOpenLastComesFirst_AndNothingIsReadBeforeSomebodyWantsIt()
    {
        var tab = Load();
        tab.Bring("town.zip", ("levels/a.level", Level));
        tab.Rest();
        var town = tab.Shelf.Current!;
        tab.Bring("bridge.zip", ("levels/b.level", Level));
        tab.Rest();
        tab.Shelf.Open(town);
        tab.Pass();
        tab.Store.Close();

        tab = Load();
        Assert.Equal(["town", "bridge"], tab.Shelf.All.Select(project => project.Name));
        Assert.Empty(_database.Held);
        tab.Shelf.BeginEmpty();
        Assert.Equal("town", tab.Shelf.All[0].Name);
        tab.Shelf.Open(tab.IdOf("bridge"));
        tab.Pass();
        Assert.Equal(["bridge", "town"], tab.Shelf.All.Select(project => project.Name));
    }

    [Fact]
    public void ASampleOfAModuleBecomesAProjectWithAFreeName()
    {
        var tab = Load();
        tab.Bring("marbles.zip", ("levels/a.level", Level));
        tab.Rest();
        tab.Shelf.Begin("marbles", [new ProjectFile("operations.json", """[{"op":"create_box","min":[0,0,0],"max":[1,1,1]}]"""u8.ToArray()), new ProjectFile("scripts/a.script", "x"u8.ToArray())]);
        tab.Pass();
        Assert.Single(tab.Current.Objects());
        Assert.Equal("marbles 2", Path.GetFileName(tab.Root));
        Assert.True(File.Exists(Path.Combine(tab.Root, "scripts", "a.script")));
        Assert.Null(tab.Shelf.Current); // A copy that nobody has changed is not worth keeping.
        tab.Shelf.Begin("bad", [new ProjectFile("operations.json", """[{"op":"create_box","min":[0,0,0],"max":[1,1,1]}]"""u8.ToArray())]);
        tab.Pass();
        Assert.Equal("bad", Path.GetFileName(tab.Root));
        Assert.Throws<LevelEditException>(() => tab.Shelf.Begin("worse", [new ProjectFile("../out.level", "x"u8.ToArray())]));
        Assert.Equal("bad", Path.GetFileName(tab.Root));
    }

    [Fact]
    public void AfterComingBack_SavingAsksNothing()
    {
        var tab = Load();
        tab.Bring("town.zip", ("levels/a.level", Level));
        tab.Edit("tower");
        tab.Rest();
        var id = tab.Shelf.Current;
        tab.Store.Close();
        tab = Load(id);
        tab.Packet.GetSingleton<ILevelDocuments>().Save(tab.Current);
        Assert.False(tab.Current.IsModified);
        tab.Rest();
        Assert.Equal(["levels/a.level"], _database.Projects[id!].Files.Keys.Where(path => !path.StartsWith(Keeper.Folder, StringComparison.Ordinal)));
        Assert.DoesNotContain(_database.Projects[id!].Files.Keys, path => path.EndsWith("0.level", StringComparison.Ordinal)); // The draft is not needed any more.
    }

    [Fact]
    public void ItSavesWhenTheHandRests_AndNowAndThenWhenItDoesNot_AndOnlyWhatHasChanged()
    {
        var tab = Load();
        tab.Bring("town.zip", ("levels/a.level", Level), ("materials/door.script", "x"));
        tab.Pass(KeepTimer.Longest);
        Assert.Contains("materials/door.script", Assert.Single(tab.Store.Saves));
        tab.Edit("a");
        tab.Pass(KeepTimer.Rest / 10);
        Assert.Single(tab.Store.Saves);
        tab.Rest();
        Assert.Equal([".kept/0.level", ".kept/open.json"], tab.Store.Saves[1].Order());
        tab.Pass(KeepTimer.Longest);
        Assert.Equal(2, tab.Store.Saves.Count);
        for (var i = 0; i < 20; i++)
        {
            tab.Edit($"b{i}");
            tab.Pass(TimeSpan.FromSeconds(0.25));
        }

        Assert.Equal(3, tab.Store.Saves.Count);
    }

    [Fact]
    public void OnlyOneTabHasAProject()
    {
        var one = Load();
        one.Bring("town.zip", ("levels/a.level", Level));
        one.Rest();
        var id = one.IdOf("town");
        var two = Load();
        two.Bring("other.zip", ("levels/b.level", Level));
        Assert.True(two.Shelf.All.Single(project => project.Id == id).IsElsewhere);
        foreach (var act in (Action[])[() => two.Shelf.Open(id), () => two.Shelf.Rename(id, "x"), () => two.Shelf.Delete(id)])
        {
            Assert.Contains("another window", Assert.Throws<LevelEditException>(act).Message);
        }

        two.Shelf.Copy(id);
        two.Pass();
        two.Shelf.Open(two.IdOf("town 2"));
        two.Pass();
        Assert.Equal("town 2", Path.GetFileName(two.Root));

        // It opened between two looks at the list.
        two.Store.Read(id);
        two.Pass();
        Assert.Contains("another window", two.Said[^1]);
        Assert.Equal("town 2", Path.GetFileName(two.Root));
        one.Store.Close();
        two.Store.List();
        two.Pass();
        two.Shelf.Open(id);
        two.Pass();
        Assert.Equal("town", Path.GetFileName(two.Root));
    }

    [Fact]
    public void WhenAnotherTabHasSavedAnyway_BothAreKept()
    {
        var tab = Load();
        tab.Bring("town.zip", ("levels/a.level", Level));
        tab.Rest();
        var id = tab.Shelf.Current!;
        _database.Projects[id].Version++; // A browser without locks.
        tab.Edit("tower");
        tab.Rest();
        tab.Rest();
        Assert.Contains("town 2", Assert.Single(tab.Said));
        Assert.Equal(["town", "town 2"], tab.Shelf.All.Select(project => project.Name).Order());
        Assert.Equal(tab.IdOf("town 2"), tab.Shelf.Current);
        Assert.Single(tab.Current.FindByName("tower"));
        Assert.DoesNotContain(".kept/0.level", _database.Projects[id].Files.Keys);
    }

    [Fact]
    public void AFullStore_SaysSo_AndNothingIsLeftBehind_UntilThereIsRoom()
    {
        var tab = Load();
        tab.Bring("town.zip", ("levels/a.level", Level));
        tab.Rest();
        var town = tab.Shelf.Current!;
        _database.Limit = _database.Used + 10;
        tab.Edit("tower");
        tab.Shelf.New("island");
        tab.Pass();
        Assert.Contains("no room", tab.Said.First(text => text.Contains("town")));
        Assert.Contains("no room", tab.Shelf.Problem);
        Assert.Equal("town", Path.GetFileName(tab.Root)); // Going away would lose the tower.
        Assert.False(tab.Shelf.IsKept);
        _database.Limit = long.MaxValue;
        tab.Pass(KeepTimer.Again);
        Assert.Null(tab.Shelf.Problem);
        Assert.True(tab.Shelf.IsKept);
        Assert.Contains(".kept/0.level", _database.Projects[town].Files.Keys);
    }

    [Fact]
    public void ThePersonHearsOnceThatRoomIsShort()
    {
        var tab = Load();
        for (var i = 0; i < 3; i++)
        {
            tab.Shelf.Listed(new StoredList([], new StoredRoom(98e6, 100e6, false)));
        }

        Assert.Contains("little room", Assert.Single(tab.Said));
    }

    [Fact]
    public void ABrowserThatKeepsNothing_SaysSo_AndStillGoesOn()
    {
        var tab = Load();
        tab.Store.Refuses = "none";
        tab.Shelf.Listed(new StoredList([], null, true));
        Assert.Contains("keeps nothing", tab.Shelf.Problem);
        tab.Shelf.Bring("a.level", Encoding.UTF8.GetBytes(Level), true);
        tab.Edit("tower");
        tab.Shelf.Bring("b.level", Encoding.UTF8.GetBytes(Level), true);
        tab.Shelf.Update(TimeSpan.Zero);
        Assert.Equal("levels/b.level", tab.Current.Path);
    }

    [Fact]
    public void AZip_GoesOutAndInAgain_AndIsTheSameToTheLastBit()
    {
        var tab = Load();
        tab.Bring("town.zip", ("town/levels/a.level", Level), ("town/materials/door.script", "x\r\ny"), ("town/deep/er/z.bin", "\u0001\u0002"));
        var before = FilesOf(tab.Root);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(tab.Root, ".trash")).FullName, "old"), "x");
        var zip = tab.Give();
        Assert.Equal("town.zip", tab.Given[0].Name);

        // As a computer unpacks it.
        var outside = Path.Combine(_folder, "outside");
        ZipFile.ExtractToDirectory(new MemoryStream(zip), outside);
        Assert.Equal(before, FilesOf(Path.Combine(outside, "town")));

        tab.Shelf.Bring("town.zip", zip, true);
        tab.Pass();
        Assert.Equal("town 2", Path.GetFileName(tab.Root)); // Beside the other one, and not over it.
        Assert.Equal(before, FilesOf(tab.Root));
    }

    [Fact]
    public void TheZipHasWhatIsOpen_AsItIsNow()
    {
        var tab = Load();
        tab.Bring("town.zip", ("levels/a.level", Level));
        tab.Edit("tower");
        var open = tab.Packet.GetSingleton<ILevelDocuments>().ToBytes(tab.Current);
        using var archive = new ZipArchive(new MemoryStream(tab.Give()));
        using var content = new MemoryStream();
        archive.GetEntry("town/levels/a.level")!.Open().CopyTo(content);
        Assert.Equal(open, content.ToArray());
        Assert.True(tab.Current.IsModified); // Nothing has happened to the project.
    }

    [Fact]
    public void Names_AreFolders()
    {
        var tab = Load();
        tab.Bring("town.zip", ("levels/a.level", Level));
        tab.Rest();
        var town = tab.IdOf("town");
        tab.Shelf.Rename(town, " city ");
        tab.Pass();
        Assert.Equal(("city", "city"), (Path.GetFileName(tab.Root), tab.Shelf.All.Single().Name));
        tab.Edit("tower"); // The level is still the one of the project.
        tab.Rest();
        Assert.Contains(".kept/0.level", _database.Projects[town].Files.Keys);
        Assert.Throws<LevelEditException>(() => tab.Shelf.New("CITY"));
        foreach (var name in (string[])["a/b", "", "  ", ".."])
        {
            Assert.Throws<LevelEditException>(() => tab.Shelf.Rename(town, name));
        }

        tab.Shelf.New();
        tab.Pass();
        tab.Shelf.New();
        tab.Pass();
        tab.Rest();
        Assert.Equal(["city", "project", "project 2"], tab.Shelf.All.Select(project => project.Name).Order());
    }

    [Fact]
    public void TheOpenOne_CanBeDeleted_AndDoesNotComeBack()
    {
        var tab = Load();
        tab.Bring("town.zip", ("levels/a.level", Level));
        tab.Edit("tower");
        tab.Rest();
        tab.Edit("another");
        tab.Shelf.Delete(tab.Shelf.Current!);
        tab.Rest();
        Assert.Empty(tab.Shelf.All);
        Assert.Empty(_database.Projects);
        Assert.Empty(tab.Current.FindByName("tower"));
    }

    [Fact]
    public void WhatCannotBeRead_StaysWhereItIs_AndSoDoesWhatIsOpen()
    {
        var tab = Load();
        tab.Bring("town.zip", ("levels/a.level", Level));
        tab.Rest();
        var broken = new MemoryStore.Entry("broken") { Version = 1 };
        broken.Files[".kept/open.json"] = (0, "{"u8.ToArray());
        _database.Projects["b"] = broken;
        tab.Store.List();
        tab.Pass();
        tab.Shelf.Open("b");
        tab.Pass();
        Assert.Contains("broken cannot be opened", tab.Said[^1]);
        Assert.Equal("town", Path.GetFileName(tab.Root));
        Assert.Contains("b", _database.Projects.Keys);
        Assert.DoesNotContain("b", _database.Held.Keys);
    }

    [Fact]
    public void AnotherProgramInTheSameFolder_IsHeard_AndNothingOfEitherIsLost()
    {
        var tab = Load();
        var folder = new MemoryStore.Entry("town") { IsFolder = true };
        folder.Files["levels/a.level"] = (1000, Encoding.UTF8.GetBytes(Level));
        folder.Files["materials/door.script"] = (1000, "x"u8.ToArray());
        folder.Files["materials/bell.script"] = (1000, "x"u8.ToArray());
        folder.Files["old.txt"] = (1000, "x"u8.ToArray());
        _database.Projects["f"] = folder;
        tab.Store.Read("f");
        tab.Pass();
        File.WriteAllText(Path.Combine(tab.Root, "materials/door.script"), "mine");
        tab.Shelf.Changed(new ChangedOutside("f", [new StoredFile("materials/door.script", 2000, 6), new StoredFile("materials/bell.script", 2000, 4)], ["old.txt"]), "theirsding"u8.ToArray());
        Assert.Equal("theirs", File.ReadAllText(Path.Combine(tab.Root, "materials/door.script")));
        Assert.Equal("ding", File.ReadAllText(Path.Combine(tab.Root, "materials/bell.script")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(tab.Root, "materials/door (from the browser).script")));
        Assert.False(File.Exists(Path.Combine(tab.Root, "old.txt")));
        Assert.Contains("door", Assert.Single(tab.Said));

        // Only what is new here goes back.
        tab.Edit("tower");
        tab.Rest();
        Assert.Equal([".kept/0.level", ".kept/open.json", "materials/door (from the browser).script"], tab.Store.Saves[^1].Order(StringComparer.Ordinal));
    }
}
