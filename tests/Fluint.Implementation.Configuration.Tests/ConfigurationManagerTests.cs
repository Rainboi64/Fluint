using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using Fluint.Configuration.Base;
using Fluint.Layer.Configuration;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Fluint.Implementation.Configuration.Tests;

public enum Accent
{
    Blue,
    Orange
}

public class ThemeSettings : IConfiguration
{
    public string Font
    {
        get;
        set;
    } = "Inter";

    public int FontSize
    {
        get;
        set;
    } = 14;

    public Accent Accent
    {
        get;
        set;
    } = Accent.Blue;
}

[Configuration("editor/input")]
public class BindingSettings : IConfiguration
{
    public Dictionary<string, string> Keys
    {
        get;
        set;
    } = new() { ["save"] = "Ctrl+S" };
}

[Configuration("Limits", "", "", FormerName = "OldLimitSettings")]
public class LimitSettings : IConfiguration
{
    public int Most
    {
        get;
        set;
    } = 10;
}

public class BigSettings : IConfiguration
{
    public List<string> Lines
    {
        get;
        set;
    } = [];
}

public class UnsavableSettings : IConfiguration
{
    public bool Explode
    {
        get;
        set;
    }

    public string Value
    {
        get;
        set;
    } = "original";

    public string Trap => Explode ? throw new InvalidOperationException("cannot serialise") : "ok";
}

// Changing the process's working directory would disturb tests running in parallel with these.
[CollectionDefinition(nameof(WorkingDirectoryCollection), DisableParallelization = true)]
public class WorkingDirectoryCollection;

[Collection(nameof(WorkingDirectoryCollection))]
public class ConfigurationManagerTests : IDisposable
{
    private readonly string _root;
    private readonly string _temp;
    private readonly List<string> _warnings = [];

    public ConfigurationManagerTests()
    {
        _temp = Path.Combine(Path.GetTempPath(), "fluint-tests", Guid.NewGuid().ToString("N"));
        _root = Path.Combine(_temp, "configs");
        Directory.CreateDirectory(_temp);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, true);
        }
        catch (IOException)
        {
        }
    }

    private ConfigurationManager NewManager()
    {
        return new ConfigurationManager(_root, _warnings.Add);
    }

    private string FileOf<T>(string location = "")
    {
        return Path.Combine(_root, location, $"{typeof(T).Name}.json");
    }

    /// <summary>
    ///     Runs each action on its own thread, releases them at the same moment, waits for all of them, and
    ///     rethrows the first failure.
    /// </summary>
    private static void RunTogether(params Action[] actions)
    {
        using var start = new Barrier(actions.Length);
        var failures = new ConcurrentQueue<Exception>();

        var threads = actions.Select(action => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                action();
            }
            catch (Exception exception)
            {
                failures.Enqueue(exception);
            }
        })).ToList();

        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());

        if (failures.TryPeek(out var failure))
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    // ---- caching ----

    [Fact]
    public void Get_ReturnsTheSameInstanceEveryTime()
    {
        var manager = NewManager();

        var first = manager.Get<ThemeSettings>();
        var second = manager.Get<ThemeSettings>();

        Assert.Same(first, second);

        // A change made through one reference is what the next caller sees.
        first.FontSize = 20;
        Assert.Equal(20, manager.Get<ThemeSettings>().FontSize);
    }

    [Fact]
    public void Get_ReadsTheFileOnce()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(FileOf<ThemeSettings>(), """{ "FontSize": 11 }""");
        var manager = NewManager();

        Assert.Equal(11, manager.Get<ThemeSettings>().FontSize);

        // Nothing rereads the disk behind the caller's back.
        File.WriteAllText(FileOf<ThemeSettings>(), """{ "FontSize": 99 }""");
        Assert.Equal(11, manager.Get<ThemeSettings>().FontSize);

        // A new manager (the next start of the program) does.
        Assert.Equal(99, NewManager().Get<ThemeSettings>().FontSize);
    }

    [Fact]
    public void Get_FromManyThreads_CreatesOneInstance()
    {
        var manager = NewManager();
        var seen = new ConcurrentBag<ThemeSettings>();

        RunTogether(Enumerable.Repeat<Action>(() => seen.Add(manager.Get<ThemeSettings>()), 8).ToArray());

        Assert.Equal(8, seen.Count);
        Assert.All(seen, theme => Assert.Same(manager.Get<ThemeSettings>(), theme));
        Assert.Empty(_warnings);
    }

    [Fact]
    public void Get_FindsTheSettingsOfAClassThatHadAnotherName()
    {
        Directory.CreateDirectory(_root);
        var before = Path.Combine(_root, "OldLimitSettings.json");
        File.WriteAllText(before, """{ "Most": 500 }""");
        Assert.Equal(500, NewManager().Get<LimitSettings>().Most);
        Assert.Equal(["LimitSettings.json"], Directory.GetFiles(_root).Select(Path.GetFileName));

        // Once there is one with the new name, it is the one that counts.
        File.WriteAllText(before, """{ "Most": 1 }""");
        Assert.Equal(500, NewManager().Get<LimitSettings>().Most);
        Assert.Empty(_warnings);
    }

    // ---- reading and writing ----

    [Fact]
    public void Get_WithNoFile_WritesTheDefaultsForTheUserToEdit()
    {
        var manager = NewManager();

        Assert.False(manager.Contains<ThemeSettings>());
        var theme = manager.Get<ThemeSettings>();

        Assert.Equal("Inter", theme.Font);
        Assert.True(manager.Contains<ThemeSettings>());

        var json = JObject.Parse(File.ReadAllText(FileOf<ThemeSettings>()));
        Assert.Equal("Inter", (string)json["Font"]);
        // Enums are written by name, which is what a person editing the file expects.
        Assert.Equal("Blue", (string)json["Accent"]);
    }

    [Fact]
    public void Get_ReadsAHandEditedFile_AndFillsInWhatItLeavesOut()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(FileOf<ThemeSettings>(),
            """
            {
                // comments are allowed
                "Accent": "Orange",
            }
            """);

        var theme = NewManager().Get<ThemeSettings>();

        Assert.Equal(Accent.Orange, theme.Accent);
        Assert.Equal(14, theme.FontSize);
        Assert.Empty(_warnings);
    }

    [Fact]
    public void ConfigurationAttribute_ChoosesTheSubfolder()
    {
        var manager = NewManager();

        manager.Get<BindingSettings>();

        Assert.True(File.Exists(FileOf<BindingSettings>(Path.Combine("editor", "input"))));
        Assert.True(manager.Contains<BindingSettings>());
    }

    [Fact]
    public void Add_WritesTheFile_AndBecomesTheCachedInstance()
    {
        var manager = NewManager();
        var original = manager.Get<ThemeSettings>();

        var replacement = new ThemeSettings { Font = "Mono", FontSize = 9, Accent = Accent.Orange };
        manager.Add(replacement);

        Assert.Same(replacement, manager.Get<ThemeSettings>());
        Assert.NotSame(original, manager.Get<ThemeSettings>());

        var reloaded = NewManager().Get<ThemeSettings>();
        Assert.Equal("Mono", reloaded.Font);
        Assert.Equal(9, reloaded.FontSize);
        Assert.Equal(Accent.Orange, reloaded.Accent);
    }

    [Fact]
    public void Save_WritesChangesMadeToTheSharedInstances()
    {
        var manager = NewManager();
        manager.Get<ThemeSettings>().FontSize = 30;
        manager.Get<BindingSettings>().Keys["save"] = "Cmd+S";

        Assert.Equal(14, NewManager().Get<ThemeSettings>().FontSize);

        manager.Save();

        var next = NewManager();
        Assert.Equal(30, next.Get<ThemeSettings>().FontSize);
        Assert.Equal("Cmd+S", next.Get<BindingSettings>().Keys["save"]);
    }

    // ---- atomic write ----

    [Fact]
    public void Write_LeavesNoTemporaryFilesBehind()
    {
        var manager = NewManager();

        for (var i = 0; i < 20; i++)
        {
            manager.Add(new ThemeSettings { FontSize = i });
        }

        Assert.Equal(["ThemeSettings.json"], Directory.GetFiles(_root).Select(Path.GetFileName));
    }

    [Fact]
    public void Write_ThatFails_KeepsThePreviousFile()
    {
        var manager = NewManager();
        var settings = manager.Get<UnsavableSettings>();
        var before = File.ReadAllText(FileOf<UnsavableSettings>());

        settings.Value = "changed";
        settings.Explode = true;

        Assert.ThrowsAny<Exception>(() => manager.Add(settings));
        Assert.ThrowsAny<Exception>(() => manager.Save());

        Assert.Equal(before, File.ReadAllText(FileOf<UnsavableSettings>()));
        Assert.Equal(["UnsavableSettings.json"], Directory.GetFiles(_root).Select(Path.GetFileName));
    }

    [Fact]
    public void Write_IsAtomic_AReaderNeverSeesAHalfWrittenFile()
    {
        var manager = NewManager();
        var path = FileOf<BigSettings>();

        // Big enough that writing it takes several system calls. An in-place write would show a reader an
        // empty or cut-off file every so often; a rename never does.
        var big = new BigSettings { Lines = Enumerable.Range(0, 20_000).Select(i => $"line number {i}").ToList() };
        manager.Add(big);

        var writerIsDone = false;
        var reads = 0;

        RunTogether(
            () =>
            {
                try
                {
                    for (var i = 0; i < 150; i++)
                    {
                        manager.Add(big);
                    }
                }
                finally
                {
                    Volatile.Write(ref writerIsDone, true);
                }
            },
            () =>
            {
                while (!Volatile.Read(ref writerIsDone))
                {
                    string text;
                    // Sharing everything, so that on Windows the reader does not block the rename.
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                               FileShare.ReadWrite | FileShare.Delete))
                    using (var file = new StreamReader(stream))
                    {
                        text = file.ReadToEnd();
                    }

                    var parsed = JsonConvert.DeserializeObject<BigSettings>(text);
                    Assert.NotNull(parsed);
                    Assert.Equal(20_000, parsed.Lines.Count);
                    reads++;
                }
            });

        Assert.True(reads > 0);
    }

    [Fact]
    public void Add_FromTwoThreads_LeavesAWholeFile()
    {
        var manager = NewManager();
        void Writer(string font)
        {
            for (var i = 0; i < 50; i++)
            {
                manager.Add(new ThemeSettings { Font = font, FontSize = i });
                manager.Get<ThemeSettings>();
            }
        }

        RunTogether(() => Writer("ui"), () => Writer("repl"));

        var onDisk = JsonConvert.DeserializeObject<ThemeSettings>(File.ReadAllText(FileOf<ThemeSettings>()));
        Assert.Contains(onDisk.Font, (string[])["ui", "repl"]);
        Assert.Equal(49, onDisk.FontSize);
        Assert.Equal(["ThemeSettings.json"], Directory.GetFiles(_root).Select(Path.GetFileName));
    }

    // ---- corrupt files ----

    [Theory]
    [InlineData("{ \"Font\": \"Mono\", \"FontSi")] // cut off in the middle, as a crash during an in-place write leaves it
    [InlineData("this is not json")]
    [InlineData("")] // truncated to nothing
    [InlineData("   \n")]
    [InlineData("null")]
    [InlineData("[1, 2, 3]")]
    public void Get_WithACorruptFile_FallsBackToDefaults_AndKeepsTheBadFile(string contents)
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(FileOf<ThemeSettings>(), contents);

        var manager = NewManager();
        var theme = manager.Get<ThemeSettings>();

        // Defaults, not a crash.
        Assert.Equal("Inter", theme.Font);
        Assert.Equal(14, theme.FontSize);

        // The user was told, once.
        var warning = Assert.Single(_warnings);
        Assert.Contains("ThemeSettings.json", warning);

        // The bad file is kept, untouched, under another name.
        var aside = Assert.Single(Directory.GetFiles(_root, "ThemeSettings.corrupt-*.json"));
        Assert.Equal(contents, File.ReadAllText(aside));

        // And the real name holds a good file again, so the next start is quiet.
        _warnings.Clear();
        Assert.Equal("Inter", NewManager().Get<ThemeSettings>().Font);
        Assert.Empty(_warnings);
    }

    // ---- paths ----

    [Fact]
    public void DefaultRoot_IsNextToTheExecutable()
    {
        Assert.True(Path.IsPathRooted(ConfigurationManager.DefaultRootDirectory));
        Assert.Equal(
            Path.Combine(AppContext.BaseDirectory, "configs"),
            ConfigurationManager.DefaultRootDirectory);
    }

    [Fact]
    public void Paths_DoNotDependOnTheWorkingDirectory()
    {
        var originalDirectory = Environment.CurrentDirectory;
        var launchedFromA = Directory.CreateDirectory(Path.Combine(_temp, "launched-from-a")).FullName;
        var launchedFromB = Directory.CreateDirectory(Path.Combine(_temp, "launched-from-b")).FullName;

        try
        {
            Environment.CurrentDirectory = launchedFromA;
            var defaultRootFromA = ConfigurationManager.DefaultRootDirectory;
            var first = NewManager();
            first.Add(new ThemeSettings { Font = "Saved from A" });

            // Moving after the manager was created must not move its files either.
            Environment.CurrentDirectory = launchedFromB;
            first.Add(new BindingSettings());

            Assert.Equal(defaultRootFromA, ConfigurationManager.DefaultRootDirectory);
            Assert.Equal("Saved from A", NewManager().Get<ThemeSettings>().Font);
            Assert.True(NewManager().Contains<BindingSettings>());

            // Nothing leaked into either launch folder.
            Assert.Empty(Directory.GetFileSystemEntries(launchedFromA));
            Assert.Empty(Directory.GetFileSystemEntries(launchedFromB));
        }
        finally
        {
            Environment.CurrentDirectory = originalDirectory;
        }
    }

    [Fact]
    public void ARelativeRoot_IsPinnedWhenTheManagerIsCreated()
    {
        var originalDirectory = Environment.CurrentDirectory;
        var elsewhere = Directory.CreateDirectory(Path.Combine(_temp, "elsewhere")).FullName;

        try
        {
            Environment.CurrentDirectory = _temp;
            var manager = new ConfigurationManager("configs", _warnings.Add);

            Environment.CurrentDirectory = elsewhere;
            manager.Add(new ThemeSettings());

            Assert.True(File.Exists(FileOf<ThemeSettings>()));
            Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
        }
        finally
        {
            Environment.CurrentDirectory = originalDirectory;
        }
    }
}
