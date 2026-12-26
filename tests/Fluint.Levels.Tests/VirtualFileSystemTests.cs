//
// VirtualFileSystemTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Reflection;
using System.Text;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Runtime;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>The files of a project, through the contract only: another implementation has to pass the same.</summary>
public sealed class VirtualFileSystemTests : IDisposable
{
    private readonly string _outside = Directory.CreateTempSubdirectory("fluint-files-").FullName;
    private readonly string _folder;
    private readonly TestHost _host;

    public VirtualFileSystemTests()
    {
        _folder = Path.Combine(_outside, "project"); // Not made yet, like a new project.
        _host = new TestHost(workspace: new LevelWorkspace(_folder));
    }

    private IVirtualFileSystem Project => _host.Project;

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_outside, true);
    }

    private void Write(string path, string text = "x")
    {
        Project.Write(path, Encoding.UTF8.GetBytes(text));
    }

    private string Read(string path)
    {
        return Encoding.UTF8.GetString(Project.Read(path));
    }

    private static string Refused(Action action)
    {
        return Assert.Throws<LevelEditException>(action).Code;
    }

    [Fact]
    public void FilesAreWrittenListedReadMovedAndDeleted()
    {
        Assert.Empty(Project.List(""));
        Assert.Null(Project.Find("textures/brick.png"));
        Write("textures/brick.png", "one");
        Write("textures/brick.png", "three");
        Write("textures/Apple.png");
        Project.CreateFolder("prefabs/doors");

        Assert.Equal(["prefabs", "textures"], Project.List("").Select(entry => entry.Path));
        Assert.Equal(["textures/Apple.png", "textures/brick.png"], Project.List("textures").Select(entry => entry.Path));
        var brick = Project.Find("textures/brick.png")!;
        Assert.Equal(("brick.png", false, 5L), (brick.Name, brick.IsFolder, brick.Size));
        Assert.InRange(DateTime.UtcNow - brick.Changed, TimeSpan.FromSeconds(-5), TimeSpan.FromMinutes(1));
        Assert.True(Project.Find("prefabs/doors")!.IsFolder);
        Assert.Equal("three", Read("textures/brick.png"));

        Project.Move("textures", "images/old");
        Assert.Equal("three", Read("images/old/brick.png"));
        Assert.Empty(Project.List("textures"));
        Assert.Equal("file_exists", Refused(() => Project.Move("images/old/brick.png", "images/old/Apple.png")));
        Assert.Equal("invalid_path", Refused(() => Project.Move("images", "images/old/deeper")));
        Assert.Equal("file_not_found", Refused(() => Project.Move("nothing", "something")));
        Assert.Equal("file_not_found", Refused(() => Project.Read("images/brick.png")));
        Assert.Equal("not_a_file", Refused(() => Project.Read("images")));
        Assert.Equal("not_a_file", Refused(() => Write("images")));
        Assert.Equal("not_a_folder", Refused(() => Write("images/old/brick.png/x.png")));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("/tmp/a.png")]
    [InlineData("../a.png")]
    [InlineData("deep/../../a.png")]
    [InlineData("deep/../a.png")]
    [InlineData("./a.png")]
    [InlineData("deep//a.png")]
    [InlineData("deep/")]
    [InlineData("~/a.png")]
    [InlineData("C:/a.png")]
    [InlineData("C:a.png")]
    [InlineData("deep\\a.png")]
    [InlineData("..\\a.png")]
    [InlineData("a\0.png")]
    [InlineData("a\n.png")]
    [InlineData(".git/hooks/pre-commit")]
    [InlineData("deep/.git/config")]
    [InlineData(".gitignore")]
    [InlineData(".trash/x/a.png")]
    [InlineData("e\u0301.png")] // é as two characters.
    public void PathsHaveOneFormAndStayInTheProject(string path)
    {
        Write("deep/b.png");
        foreach (var action in new Action[]
                 {
                     () => Project.Find(path), () => Project.Read(path), () => Write(path), () => Project.CreateFolder(path),
                     () => Project.Delete(path), () => Project.Move("deep/b.png", path)
                 })
        {
            Assert.Equal("invalid_path", Refused(action));
        }

        if (path != "")
        {
            Assert.Equal("invalid_path", Refused(() => Project.List(path)));
        }

        Assert.Equal(["project"], Directory.GetFileSystemEntries(_outside).Select(Path.GetFileName));
        Assert.True(Project.Find("deep/b.png") != null);
    }

    [Theory]
    [InlineData("what:ever.png")]
    [InlineData("what?.png")]
    [InlineData("a|b")]
    [InlineData("con")]
    [InlineData("Aux.png")]
    [InlineData("com1.tar.gz")]
    [InlineData("a.png.")]
    [InlineData("a.png ")]
    [InlineData(" a.png")]
    [InlineData("folder./a.png")]
    public void ANewNameHasToWorkOnEverySystem(string path)
    {
        Assert.Equal("invalid_path", Refused(() => Write(path)));
        Assert.Equal("invalid_path", Refused(() => Project.CreateFolder(path)));
        Write("good.png");
        Assert.Equal("invalid_path", Refused(() => Project.Move("good.png", path)));
        Assert.Null(Project.Find(path)); // Asking is allowed; such a file may have come from another program.
    }

    [Fact]
    public void ANameThatIsTooLongIsRefusedAndOtherLanguagesAreFine()
    {
        Assert.Equal("invalid_path", Refused(() => Write(new string('ü', 128) + ".png")));
        Write("بيت/tür é.png", "ok");
        Assert.Equal("بيت/tür é.png", Assert.Single(Project.List("بيت")).Path);
    }

    [Fact]
    public void CapitalsHaveToBeTheSameOnEverySystem()
    {
        Write("levels/House.level", "one");
        foreach (var action in new Action[]
                 {
                     () => Project.Read("levels/house.level"), () => Write("levels/house.level"), () => Write("Levels/new.level"),
                     () => Project.Find("LEVELS/House.level"), () => Project.Delete("levels/HOUSE.level")
                 })
        {
            Assert.Equal("other_capitals", Refused(action));
        }

        // The one way to change them.
        Project.Move("levels/House.level", "levels/house.level");
        Project.Move("levels", "Levels");
        Assert.Equal("Levels/house.level", Assert.Single(Project.List("Levels")).Path);
        Assert.Equal("one", Read("Levels/house.level"));
    }

    [Fact]
    public void LinksAreNotPartOfTheProject()
    {
        File.WriteAllText(Path.Combine(_outside, "secret.txt"), "secret");
        Write("a.txt");
        Directory.CreateSymbolicLink(Path.Combine(_folder, "out"), _outside);
        File.CreateSymbolicLink(Path.Combine(_folder, "secret.txt"), Path.Combine(_outside, "secret.txt"));
        File.CreateSymbolicLink(Path.Combine(_folder, "nowhere.txt"), Path.Combine(_outside, "new.txt"));

        Assert.Equal(["a.txt"], Project.List("").Select(entry => entry.Path));
        foreach (var path in new[] { "out/secret.txt", "out", "secret.txt", "nowhere.txt" })
        {
            Assert.Equal("invalid_path", Refused(() => Project.Read(path)));
            Assert.Equal("invalid_path", Refused(() => Write(path)));
            Assert.Equal("invalid_path", Refused(() => Project.Delete(path)));
        }

        Assert.Equal("secret", File.ReadAllText(Path.Combine(_outside, "secret.txt")));
        Assert.False(File.Exists(Path.Combine(_outside, "new.txt")));

        // Also not as the place where deleted files go.
        Directory.CreateSymbolicLink(Path.Combine(_folder, ".trash"), _outside);
        Assert.Equal("invalid_path", Refused(() => Project.Delete("a.txt")));
    }

    [Fact]
    public void AFailedWriteLeavesTheOldFileAndNothingElse()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // There a folder cannot be closed like this.
        }

        Write("levels/a.level", "old");
        var levels = Path.Combine(_folder, "levels");
        File.SetUnixFileMode(levels, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.Equal("file_error", Refused(() => Write("levels/a.level", "new")));
        }
        finally
        {
            File.SetUnixFileMode(levels, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.Equal("old", Read("levels/a.level"));
        Assert.Single(Directory.GetFileSystemEntries(levels));
    }

    [Fact]
    public void AReaderNeverSeesHalfAFile()
    {
        var texts = new[] { new string('a', 2_000_000), new string('b', 3_000_000) };
        Write("big.txt", texts[0]);
        using var done = new CancellationTokenSource();
        var writer = Task.Run(() =>
        {
            for (var i = 1; i < 40; i++)
            {
                Write("big.txt", texts[i % 2]);
            }

            done.Cancel();
        });
        while (!done.IsCancellationRequested && !writer.IsCompleted)
        {
            Assert.Contains(File.ReadAllText(Path.Combine(_folder, "big.txt")), texts);
        }

        writer.Wait();
        Assert.DoesNotContain(Directory.GetFiles(_folder), file => file.EndsWith(".tmp"));
    }

    [Fact]
    public void DeletedFilesAreInTheTrashAndComeBack()
    {
        Write("prefabs/door.prefab", "first");
        var first = Project.Delete("prefabs/door.prefab");
        Write("prefabs/door.prefab", "second");
        var second = Project.Delete("prefabs/door.prefab"); // In the same second, with the same name.
        Assert.NotEqual(first, second);
        Assert.Null(Project.Find("prefabs/door.prefab"));
        Assert.DoesNotContain(Project.List(""), entry => entry.Name == ".trash");
        Assert.Equal("*\n", File.ReadAllText(Path.Combine(_folder, ".trash", ".gitignore"))); // Git sees nothing of it.

        Project.Move(first, "prefabs/door.prefab");
        Assert.Equal("first", Read("prefabs/door.prefab"));
        Project.Move(Project.Delete("prefabs"), "prefabs");
        Assert.Equal("first", Read("prefabs/door.prefab"));
        Assert.Equal("invalid_path", Refused(() => Project.Move(".trash/../../x", "x")));
        Assert.Equal("invalid_path", Refused(() => Project.Move(".trash/.gitignore", "x")));
        Assert.Equal("invalid_path", Refused(() => Project.Move(".trash", "x")));
        Assert.Equal(1, Project.CountTrash());
    }

    [Fact]
    public void AnEmptyTrashIsEmptyAndLeavesEverythingElse()
    {
        Assert.Equal(0, Project.CountTrash());
        Assert.Equal(0, Project.EmptyTrash());
        Write("a.txt", "kept");
        Write("b/c.txt");
        Write("d.txt");
        Project.Delete("b");
        var last = Project.Delete("d.txt");
        var outside = Directory.CreateDirectory(Path.Combine(_outside, "other")).FullName;
        File.WriteAllText(Path.Combine(outside, "precious.txt"), "");
        Directory.CreateSymbolicLink(Path.Combine(_folder, Path.GetDirectoryName(last)!, "link"), outside);

        Assert.Equal(2, Project.CountTrash());
        var before = Project.Revision;
        Assert.Equal(2, Project.EmptyTrash());
        Assert.True(Project.Revision > before);
        Assert.Equal(0, Project.CountTrash());
        Assert.Equal("file_not_found", Refused(() => Project.Move(last, "d.txt")));
        Assert.Equal("kept", Read("a.txt"));
        Assert.True(File.Exists(Path.Combine(outside, "precious.txt")));
        Project.Delete("a.txt"); // It can be used again.
        Assert.Equal(1, Project.CountTrash());
    }

    [Fact]
    public void ATrashThatIsALinkIsNotTouched()
    {
        Write("a.txt");
        Directory.CreateDirectory(Path.Combine(_outside, "other", "precious"));
        Directory.CreateSymbolicLink(Path.Combine(_folder, ".trash"), Path.Combine(_outside, "other"));
        Assert.Equal("invalid_path", Refused(() => Project.EmptyTrash()));
        Assert.True(Directory.Exists(Path.Combine(_outside, "other", "precious")));
    }

    [Fact]
    public void TheRevisionGoesUpWithEveryChangeAlsoFromOutside()
    {
        Write("a.txt");
        var settled = Settle();
        Assert.Equal(settled, Project.Revision);

        foreach (var change in new Action[]
                 {
                     () => Write("b.txt"), () => Project.Move("b.txt", "c.txt"), () => Project.Delete("c.txt"), () => Project.CreateFolder("d")
                 })
        {
            var before = Project.Revision;
            change();
            Assert.True(Project.Revision > before);
        }

        Seen(() => File.WriteAllText(Path.Combine(_folder, "a.txt"), "changed by an editor"));
        Seen(() => File.WriteAllText(Path.Combine(_folder, "d", "new.txt"), ""));
        Seen(() => File.Move(Path.Combine(_folder, "d", "new.txt"), Path.Combine(_folder, "d", "neu.txt")));
        Seen(() => Directory.Delete(Path.Combine(_folder, "d"), true));

        // What Git does for itself is no change of the project.
        settled = Settle();
        Directory.CreateDirectory(Path.Combine(_folder, ".git"));
        File.WriteAllText(Path.Combine(_folder, ".git", "index"), "x");
        Assert.Equal(settled, Settle());

        void Seen(Action change)
        {
            var before = Settle();
            change();
            Patient.Until(() => Project.Revision > before);
        }

        // The revision after a look at everything there is now. The look is asked for by its name, because from outside only a
        // clock could tell that one has happened when it has found nothing.
        long Settle()
        {
            const BindingFlags inside = BindingFlags.Instance | BindingFlags.NonPublic;
            // Behind what everybody holds, which stays the same when the module is replaced.
            var target = ((SingletonSlot)Project.GetType().GetField("_slot", inside)!.GetValue(Project)!).Enter();
            var (project, type) = (target.Instance, target.Instance.GetType());
            target.Exit();
            Assert.True(((IBackgroundWork?)type.GetField("_look", inside)!.GetValue(project))?.Wait(Patient.Limit) != false);
            new Steps<object>((IEnumerable<object?>)type.GetMethod("Look", inside)!.Invoke(project, null)!).ToEnd();
            return Project.Revision;
        }
    }

    [Fact]
    public void AskingForTheRevisionCostsAlmostNothing()
    {
        for (var i = 0; i < 300; i++)
        {
            Write($"textures/{i}.png");
        }

        var clock = Stopwatch.StartNew();
        var work = Measured.Bytes(() =>
        {
            for (var i = 0; i < 100_000; i++)
            {
                _ = Project.Revision;
            }
        });

        Assert.InRange(work, 0, 100_000);
        Measured.Under(2000, clock.ElapsedMilliseconds, "asking 100,000 times");
    }

    [Fact]
    public void ANewProjectGetsAGitIgnoreOnce()
    {
        var file = Path.Combine(_folder, ".gitignore");
        Write("levels/a.level");
        var text = File.ReadAllText(file);
        Assert.Contains("/exports/\n", text);
        Assert.Contains("/.trash/\n", text);
        Assert.DoesNotContain('\r', text);
        Assert.Contains("\n*.level text eol=lf\n*.prefab text eol=lf\n*.material text eol=lf\n*.script text eol=lf\n", File.ReadAllText(Path.Combine(_folder, ".gitattributes")));

        File.WriteAllText(file, "mine");
        Write("prefabs/a.prefab");
        Assert.Equal("mine", File.ReadAllText(file));
        File.Delete(file);
        Write("levels/b.level");
        Assert.False(File.Exists(file)); // Somebody did not want it.
    }

    [Fact]
    public void FoldersThatFluintLoadsCodeFromAreClosed()
    {
        // Sources of modules inside the project, and the project inside the sources.
        var sources = Directory.CreateDirectory(Path.Combine(_folder, "tools", "modules", "My.Module")).Parent!.FullName;
        File.WriteAllText(Path.Combine(sources, "My.Module", "Code.txt"), "code");
        Closed(new TestHost(workspace: new LevelWorkspace(_folder), modules: ModuleStore.OpenForTrial(sources)), "tools/modules/My.Module/Code.txt", "tools");
        Closed(new TestHost(workspace: new LevelWorkspace(Path.Combine(sources, "My.Module")), modules: ModuleStore.OpenForTrial(sources)), "Code.txt");

        // The program itself, and the modules when the project is in the folder of the program as usual.
        var module = Path.GetFileName(typeof(LevelWorkspace).Assembly.Location);
        Closed(new TestHost(workspace: new LevelWorkspace(AppContext.BaseDirectory)), module);
        Closed(new TestHost(workspace: new LevelWorkspace(Path.Combine(AppContext.BaseDirectory, "base"))), "Fluint.Levels.Editor.dll");

        static void Closed(TestHost host, string file, string? around = null)
        {
            using (host)
            {
                Assert.Equal("invalid_path", Refused(() => host.Project.Read(file)));
                Assert.Equal("invalid_path", Refused(() => host.Project.Write(file, [1])));
                Assert.Equal("invalid_path", Refused(() => host.Project.Delete(file)));
                if (around != null)
                {
                    Assert.Empty(host.Project.List(around));
                    Assert.Equal("invalid_path", Refused(() => host.Project.Delete(around)));
                    Assert.Equal("invalid_path", Refused(() => host.Project.Move(around, "x")));
                }
            }
        }
    }
}
