//
// KeptWorkTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Keeping;
using Fluint.Layer.Storage;
using Fluint.Layer.Threading;
using Fluint.Storage;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>What is kept of unsaved work and when, and what somebody can do with it at the next start. KeptWorkCrashTests kills real programs.</summary>
public sealed class KeptWorkTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fluint-kept-").FullName;
    private readonly Clock _clock = new();
    private readonly List<Fluint> _all = [];

    public void Dispose()
    {
        foreach (var one in _all)
        {
            one.End();
        }

        Directory.Delete(_root, true);
    }

    [Fact]
    public void AChangeIsKeptOnceTheHandRests_AndNothingIsWrittenWithoutOne()
    {
        var fluint = Start();
        var level = fluint.New();
        fluint.Pass(60);
        Assert.False(Directory.Exists(fluint.Files.Folder)); // Nothing is made before it is needed.

        fluint.Build(level, "one");
        fluint.Pass(1);
        Assert.Null(fluint.Kept.KeptAt(level));
        fluint.Pass(1);
        Assert.NotNull(fluint.Kept.KeptAt(level));
        Assert.True(level.IsModified);
        Assert.Empty(Directory.GetFiles(fluint.Workspace.ProjectFolder, "*", SearchOption.AllDirectories));

        var written = Assert.Single(Copies());
        File.SetLastWriteTimeUtc(written, DateTime.UnixEpoch);
        fluint.Pass(60);
        Assert.Equal(DateTime.UnixEpoch, File.GetLastWriteTimeUtc(written));
    }

    [Fact]
    public void SomebodyWhoNeverRestsIsKeptAfterFifteenSeconds()
    {
        var fluint = Start();
        var level = fluint.New();
        for (var i = 0; i < 16; i++)
        {
            Assert.Null(fluint.Kept.KeptAt(level));
            fluint.Build(level, $"block-{i}");
            fluint.Pass(1, 1);
        }

        fluint.Settle();
        Assert.NotNull(fluint.Kept.KeptAt(level));
    }

    [Fact]
    public void WhatIsBeingDraggedIsNotKeptBeforeItIsLetGo()
    {
        var fluint = Start();
        var level = fluint.New();
        fluint.Build(level, "one");
        var session = level.Sessions[0];
        fluint.Host.Editor.Begin(session, "drag");
        fluint.Pass(30);
        Assert.Empty(Copies());
        fluint.Host.Editor.Commit(session);
        fluint.Pass(3);
        Assert.Single(Copies());
    }

    [Fact]
    public void AfterACrash_EverythingIsAsItWas()
    {
        var before = Start();
        var saved = before.New();
        before.Build(saved, "floor");
        before.Host.Documents.Save(saved, "levels/house.level");
        before.Build(saved, "wall");
        var unnamed = before.New();
        before.Build(unnamed, "tower");
        var prefab = before.New();
        prefab.IsPrefab = true;
        before.Build(prefab, "door");
        var untouched = before.New();
        before.Pass(3);
        var states = new[] { saved, unnamed, prefab }.Select(Level.State).ToHashSet();

        var other = Start();
        Assert.Empty(other.Kept.Offers); // It still runs.
        before.Crash();
        Assert.Empty(other.Kept.Offers); // Only at a start.

        var after = Start("elsewhere");
        var offer = Assert.Single(after.Kept.Offers);
        Assert.Equal((before.Workspace.ProjectFolder, 3), (offer.Folder, offer.Levels.Count));
        after.Kept.Open(offer);
        Assert.Equal(before.Workspace.ProjectFolder, after.Workspace.ProjectFolder);
        Assert.Equal(states, after.Workspace.Documents.Select(Level.State).ToHashSet());
        Assert.All(after.Workspace.Documents, level => Assert.True(level.IsModified));
        Assert.Contains(after.Workspace.Current, after.Workspace.Documents);
        Assert.DoesNotContain(after.Workspace.Documents, level => level.Objects().Count == untouched.Objects().Count);
        Assert.Equal(1, after.Workspace.Documents.Count(level => level is { IsPrefab: true, Path: null }));
        var again = after.Workspace.Documents.Single(level => level.Path != null);
        Assert.Equal("levels/house.level", again.Path);

        // Save writes to the right place, and then there is nothing to offer any more.
        after.Host.Documents.Save(again);
        Assert.Equal(states.Single(state => state.Contains("wall")), Level.State(after.Host.Documents.Open("levels/house.level")));
        after.Pass(3);
        Assert.Equal(2, Copies().Length);
        Assert.Empty(after.Kept.Offers);

        // What was opened belongs to this program now, also when that crashes at once.
        after.Crash();
        Assert.Equal(2, Assert.Single(Start("third").Kept.Offers).Levels.Count);
    }

    [Fact]
    public void AFileThatWasChangedAfterTheCrashIsNotReplacedByAccident()
    {
        var before = Start();
        var level = before.New();
        before.Build(level, "mine");
        before.Host.Documents.Save(level, "levels/house.level");
        before.Build(level, "more");
        before.Pass(3);
        before.Crash();
        var after = Start();
        after.Kept.Open(after.Kept.Offers[0]);
        var file = Path.Combine(after.Workspace.ProjectFolder, "levels", "house.level");
        File.AppendAllText(file, "\n");
        Assert.Equal("changed_on_disk", Assert.Throws<LevelEditException>(() => after.Host.Documents.Save(after.Workspace.Current!)).Code);
        after.Host.Documents.Save(after.Workspace.Current!, overwrite: true);
        Assert.Contains("more", File.ReadAllText(file));
    }

    [Fact]
    public void WhatWasSavedOrClosedIsNotOffered_AlsoWhenTheProgramEndsRightAfter()
    {
        var fluint = Start();
        var (saved, closed, exported) = (fluint.New(), fluint.New(), fluint.New());
        foreach (var level in new[] { saved, closed, exported })
        {
            fluint.Build(level, "block");
        }

        fluint.Pass(3);
        Assert.Equal(3, Copies().Length);
        fluint.Host.Documents.Save(saved, "levels/a.level");
        fluint.Settle();
        Assert.Equal(2, Copies().Length);
        fluint.Workspace.Documents.Remove(closed);
        fluint.Settle();
        Assert.Single(Copies());

        fluint.Host.Documents.Save(exported, "levels/b.level");
        fluint.End();
        Assert.False(Directory.Exists(fluint.Files.Folder) && Directory.EnumerateFileSystemEntries(fluint.Files.Folder).Any());
        Assert.Empty(Start().Kept.Offers);
    }

    [Fact]
    public void WhoIgnoresAnOfferGetsItAgain()
    {
        Crashed("tower");
        for (var i = 0; i < 3; i++)
        {
            var fluint = Start();
            Assert.Single(fluint.Kept.Offers);
            fluint.Kept.PutOff();
            Assert.True(fluint.Kept.IsPutOff);
            fluint.End();
        }

        Assert.False(Start().Kept.IsPutOff);
    }

    [Fact]
    public void ThrownAwayIsGoneOnlyWhenFluintIsClosed()
    {
        Crashed("tower");
        var first = Start();
        var offer = first.Kept.Offers[0];
        first.Kept.ThrowAway(offer);
        Assert.Empty(first.Kept.Offers);
        Assert.Empty(Start().Kept.Offers);
        first.Kept.BringBack(Assert.Single(first.Kept.ThrownAway));
        Assert.Empty(first.Kept.ThrownAway);
        Assert.Single(first.Kept.Offers);
        Assert.Single(Start().Kept.Offers);
        first.Kept.Open(first.Kept.Offers[0]); // It is as good as before.
        Assert.Single(first.Workspace.Current!.Objects());
        first.Crash();

        var second = Start();
        second.Kept.ThrowAway(second.Kept.Offers[0]);
        second.End();
        Assert.Empty(Start().Kept.Offers);
        Assert.DoesNotContain(Directory.GetFiles(second.Files.Folder, "*", SearchOption.AllDirectories), file => Path.GetFileName(file) != "alive");
    }

    [Fact]
    public void OnlyOneCanOpenIt()
    {
        Crashed("tower");
        var (first, second) = (Start(), Start());
        var (mine, theirs) = (first.Kept.Offers[0], second.Kept.Offers[0]);
        first.Kept.Open(mine);
        Assert.Equal("gone", Assert.Throws<LevelEditException>(() => second.Kept.Open(theirs)).Code);
        Assert.Empty(second.Kept.Offers);
        Assert.Empty(second.Workspace.Documents);
    }

    [Fact]
    public void NothingUnsavedIsReplacedByIt()
    {
        Crashed("tower");
        var fluint = Start();
        fluint.Build(fluint.New(), "mine");
        Assert.Equal("not_saved", Assert.Throws<LevelEditException>(() => fluint.Kept.Open(fluint.Kept.Offers[0])).Code);
        Assert.Single(fluint.Kept.Offers);
    }

    [Theory]
    [InlineData("nothing at all")]
    [InlineData("{\"fluint_kept\":1}\nx")]
    [InlineData("[1]\nx")]
    [InlineData("")]
    [InlineData(null)] // The end is missing.
    public void ACopyThatCannotBeReadIsSaidOnceAndNotDeleted(string? content)
    {
        Crashed("good");
        Crashed("bad");
        var bad = Copies().OrderBy(File.GetLastWriteTimeUtc).Last();
        File.WriteAllText(bad, content ?? File.ReadAllText(bad)[..^20]);
        var fluint = Start();
        Assert.Single(fluint.Kept.Offers);
        Assert.Contains("cannot be read", fluint.Kept.Problem);
        Assert.Single(Directory.GetFiles(fluint.Files.Folder, "*.unreadable"));
        var next = Start();
        Assert.Single(next.Kept.Offers);
        Assert.Null(next.Kept.Problem);
    }

    [Fact]
    public void WithoutRoomItSaysSoAndTriesAgain_AndWorkGoesOn()
    {
        var full = new Full();
        var fluint = Start(files: full);
        var level = fluint.New();
        fluint.Build(level, "one");
        fluint.Pass(3);
        Assert.Contains("full", fluint.Kept.Problem);
        fluint.Pass(20);
        fluint.Build(level, "two");
        Assert.Equal(1, full.Attempts);
        full.HasRoom = true;
        fluint.Pass(15);
        Assert.Null(fluint.Kept.Problem);
        Assert.Contains("one", full.Written);
        Assert.Contains("two", full.Written);
    }

    [Fact]
    public void AFolderThatCannotBeWrittenIsNoReasonToStop()
    {
        File.WriteAllText(Path.Combine(_root, "kept"), "a file where the folder should be");
        var fluint = Start();
        var level = fluint.New();
        fluint.Build(level, "one");
        fluint.Pass(3);
        Assert.Contains("Save it often", fluint.Kept.Problem);
        fluint.Host.Documents.Save(level, "levels/house.level");
    }

    [Fact]
    public void TheHostOfASharedLevelKeepsItAndAGuestDoesNot()
    {
        var fluint = Start();
        var (hosted, joined) = (fluint.New(), fluint.New());
        fluint.Build(hosted, "hosted");
        fluint.Build(joined, "joined");
        hosted.Sharing = new LevelSharing(LevelSharingState.Hosting, LevelSharing.HostNumber);
        joined.Sharing = new LevelSharing(LevelSharingState.Joined, 2);
        fluint.Pass(20);
        Assert.NotNull(fluint.Kept.KeptAt(hosted));
        Assert.Null(fluint.Kept.KeptAt(joined));
        Assert.Contains("hosted", File.ReadAllText(Assert.Single(Copies())));
    }

    [Fact]
    public void AnotherVersionOfTheModuleGoesOnWhereTheOldOneWas()
    {
        var fluint = Start();
        var level = fluint.New();
        fluint.Build(level, "one");
        fluint.Pass(3);
        var copy = Assert.Single(Copies());
        fluint.Kept.PutOff();
        fluint.Swap();
        Assert.True(fluint.Kept.IsPutOff);
        Assert.Equal(copy, Assert.Single(Copies()));
        Assert.NotNull(fluint.Kept.KeptAt(level));
        fluint.Build(level, "two");
        fluint.Pass(3);
        Assert.Equal(copy, Assert.Single(Copies()));
        Assert.Contains("two", File.ReadAllText(copy));
        fluint.Workspace.Documents.Clear();
        fluint.Settle();
        Assert.Empty(Copies());
    }

    [Fact]
    public void TheDraftOfALevelIsWhatSavingItWouldWrite()
    {
        var fluint = Start();
        var level = fluint.New();
        level.Registry.Set(level.Registry.Create(), new UnknownComponents(PropertyMap.Empty.With("somebody.else", "{ \"a\":\n 1 }")));
        var draft = fluint.Host.Documents.Draft(false);
        var follower = new LevelFollower(level, false);
        var random = new Random(3);
        for (var i = 0; i < 40; i++)
        {
            fluint.Build(level, $"block-{i}");
            if (random.Next(3) == 0)
            {
                var all = level.Objects();
                level.Registry.Destroy(all[random.Next(all.Count)]);
            }

            if (random.Next(4) == 0)
            {
                Compare();
            }
        }

        Compare();

        void Compare()
        {
            Assert.True(follower.Read(TimeSpan.MaxValue));
            foreach (var _ in draft.Taking(follower.Take()))
            {
            }

            using var stream = new MemoryStream();
            draft.WriteTo(stream);
            Assert.Equal(fluint.Host.Documents.ToBytes(level), stream.ToArray());
            Assert.Equal(stream.Length, draft.Length);
        }
    }

    [Fact]
    public void AgentsSeeAndOpenItButThrowNothingAway()
    {
        Crashed("tower");
        var fluint = Start();
        Assert.Contains("a level that was never saved", Ask("kept").Message);
        Assert.NotEqual(CommandStatus.Success, Ask("kept-throw-away").Status);
        Assert.Single(fluint.Kept.Offers);
        Assert.Equal(CommandStatus.Failure, Ask("kept-open", new { number = 2 }).Status);
        Assert.Equal(CommandStatus.Success, Ask("kept-open").Status);
        Assert.Single(fluint.Workspace.Current!.Objects());
        Assert.Contains("kept at", Ask("kept").Message);

        CommandResult Ask(string name, object? arguments = null)
        {
            return fluint.Host.Packet.GetSingleton<ICommandGateway>().Invoke(CommandCaller.Agent("ann", "1"), name, arguments == null ? default : JsonSerializer.SerializeToElement(arguments));
        }
    }

    private string[] Copies()
    {
        return Directory.Exists(Path.Combine(_root, "kept")) ? Directory.GetFiles(Path.Combine(_root, "kept"), "*.kept", SearchOption.AllDirectories) : [];
    }

    private Fluint Start(string project = "project", IKeptFiles? files = null)
    {
        var fluint = new Fluint(Path.Combine(_root, "kept"), Directory.CreateDirectory(Path.Combine(_root, project)).FullName, _clock, files);
        _all.Add(fluint);
        return fluint;
    }

    private void Crashed(string block)
    {
        var fluint = Start();
        fluint.Build(fluint.New(), block);
        fluint.Pass(3);
        fluint.Crash();
    }

    /// <summary>One running program without a window.</summary>
    private sealed class Fluint
    {
        private readonly Clock _clock;
        private readonly IKeptFiles? _given;
        private bool _hasEnded;

        public Fluint(string kept, string project, Clock clock, IKeptFiles? files)
        {
            (_clock, _given, Files, Workspace) = (clock, files, new KeptFiles(kept), new LevelWorkspace(project));
            Host = NewHost();
        }

        public KeptFiles Files { get; }

        public LevelWorkspace Workspace { get; }

        public TestHost Host { get; private set; }

        public IKeptWork Kept => Host.Packet.GetSingleton<IKeptWork>();

        public LevelDocument New()
        {
            var level = Host.Documents.Create();
            Workspace.Documents.Add(level);
            Workspace.Current ??= level;
            return level;
        }

        public void Build(LevelDocument level, string name)
        {
            var session = level.Sessions.Count > 0 ? level.Sessions[0] : level.OpenSession("somebody");
            var height = level.Objects().Count;
            var result = Host.Editor.ExecuteJson(session, $$"""{"op":"create_box","name":"{{name}}","min":[0,{{height}},0],"max":[1,{{height + 1}},1]}""");
            Assert.True(result.Ok, result.Error?.Message);
        }

        /// <summary>Time goes by, with a frame in every half of a second.</summary>
        public void Pass(double seconds, int framesInASecond = 2)
        {
            for (var i = 0; i < seconds * framesInASecond; i++)
            {
                _clock.Now += TimeSpan.FromSeconds(1.0 / framesInASecond);
                Settle();
            }
        }

        /// <summary>Until what was begun has ended. No time goes by.</summary>
        public void Settle()
        {
            for (var i = 0; i < 3; i++)
            {
                Kept.Update(); // One begins it, one takes what came of it, and one more finds nothing.
            }
        }

        public void Swap()
        {
            Host.Dispose();
            Host = NewHost();
        }

        /// <summary>The system lets go of its files, and nothing else happens.</summary>
        public void Crash()
        {
            _hasEnded = true;
            Files.Dispose();
        }

        public void End()
        {
            if (!_hasEnded)
            {
                Host.Dispose();
                Crash();
            }
        }

        private TestHost NewHost()
        {
            return new TestHost("base-commands", Workspace, more: services =>
            {
                services.AddInstance(_given ?? Files);
                services.AddInstance<TimeProvider>(_clock);
                services.AddInstance<IBackground>(new AtOnce());
            });
        }
    }

    /// <summary>Everything beside the picture is done as soon as it is begun, so that no test has to wait. KeptWorkCrashTests has real threads.</summary>
    private sealed class AtOnce : IBackground
    {
        public IBackgroundWork Start(string name, Func<bool> step, BackgroundKind kind = BackgroundKind.Usual)
        {
            try
            {
                while (step())
                {
                }

                return new Work(null);
            }
            catch (Exception exception)
            {
                return new Work(exception);
            }
        }

        private sealed class Work(Exception? problem) : IBackgroundWork
        {
            public bool HasEnded => true;

            public bool Wait(TimeSpan patience)
            {
                return problem == null ? true : throw problem;
            }
        }
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Now { get; set; } = TimeSpan.FromDays(1);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            return Now.Ticks;
        }
    }

    private sealed class Full : IKeptFiles
    {
        private int _attempts;

        public bool HasRoom { get; set; }

        public int Attempts => _attempts;

        public string Written { get; private set; } = "";

        public IReadOnlyList<KeptFile> ThrownAway => [];

        public IReadOnlyList<KeptFile> FindLeft()
        {
            return [];
        }

        public void Write(string name, Action<Stream> write)
        {
            _attempts++;
            if (!HasRoom)
            {
                throw new IOException("No space left on device", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);
            }

            using var stream = new MemoryStream();
            write(stream);
            Written = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }

        public void Remove(string name)
        {
        }

        public Stream Open(KeptFile file)
        {
            throw new FileNotFoundException();
        }

        public bool TryTake(KeptFile file, string name)
        {
            return false;
        }

        public bool TryThrowAway(KeptFile file)
        {
            return false;
        }

        public bool TryBringBack(KeptFile file)
        {
            return false;
        }

        public string SetAside(KeptFile file)
        {
            return "";
        }
    }
}
