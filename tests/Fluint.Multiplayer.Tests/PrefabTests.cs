//
// PrefabTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Multiplayer.Tests;

/// <summary>Copies of prefabs in a shared level: two programs, each with a project folder of its own.</summary>
public sealed class PrefabTests : IDisposable
{
    private const string Door = "prefabs/door.prefab";
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-shared-prefabs-").FullName;
    private readonly TestHost _annModules;
    private readonly World _world;
    private readonly Player _ann;
    private long _number;

    public PrefabTests()
    {
        _world = new World(project: Directory.CreateDirectory(Path.Combine(_folder, "hana")).FullName);
        _annModules = new TestHost(Directory.CreateDirectory(Path.Combine(_folder, "ann")).FullName);
        _world.Box(_world.HostSession, "leaf");
        _world.Box(_world.HostSession, "crate", 5);
        _world.Must(_world.HostSession, """{"op":"make_prefab","objects":["leaf"],"prefab":"door","name":"door-1"}""");
        _ann = _world.Join("Ann");
    }

    public void Dispose()
    {
        _world.Dispose();
        _annModules.Dispose();
        Directory.Delete(_folder, true);
    }

    public static TheoryData<string> HostileLinks =>
    [
        """{}""",
        """{"path":null}""",
        """{"path":""}""",
        """{"path":".prefab/../../x.prefab"}""",
        """{"path":"../outside.prefab"}""",
        """{"path":"/etc/passwd"}""",
        """{"path":"/etc/x.prefab"}""",
        """{"path":"~/x.prefab"}""",
        """{"path":"C:/x.prefab"}""",
        """{"path":"prefabs\\\\door.prefab"}""",
        """{"path":"prefabs//door.prefab"}""",
        """{"path":"prefabs/./door.prefab"}""",
        """{"path":".git/x.prefab"}""",
        """{"path":"prefabs/a\nb.prefab"}""",
        """{"path":"prefabs/a\u0000.prefab"}""",
        """{"path":"levels/secret.level"}""",
        """{"path":"prefabs/door.prefab","size":[0,1,1]}""",
        """{"path":"prefabs/door.prefab","size":[1e30,1,1]}""",
        """{"path":"prefabs/door.prefab","size":[1e-30,1,1]}""",
        """{"path":"prefabs/door.prefab","size":["NaN",1,1]}""",
        """{"path":"prefabs/door.prefab","size":[1e300,1,1]}""",
        """{"path":7}""",
        $$"""{"path":"prefabs/{{new string('a', 100_000)}}.prefab"}""",
        $$"""{"path":"{{string.Concat(Enumerable.Repeat("a/", 5000))}}x.prefab"}"""
    ];

    [Theory]
    [MemberData(nameof(HostileLinks))]
    public void AGuestCannotSendABadLink(string link)
    {
        var before = World.State(_world.Level);
        Send(Create(1, link));
        Assert.IsType<Refused>(Answer());
        Assert.Equal(before, World.State(_world.Level));
        _world.Modules.Prefabs.Update(_world.Level);

        Send(Create(2, """{"path":"prefabs/door.prefab","size":[-1,2,1]}"""));
        Assert.IsType<Accepted>(Answer());
    }

    [Theory]
    [MemberData(nameof(HostileLinks))]
    public void ABadLinkOfAHostIsAPlaceholderOrEndsTheConnection(string link)
    {
        // What is not a link at all ends the connection before it gets into the level.
        if (Record.Exception(() => LevelJson.Deserialize<PrefabLink>(link)) != null || LevelJson.Deserialize<PrefabLink>(link).Path == null)
        {
            Assert.Throws<InvalidDataException>(() => _ann.Side.Line.Receive(Encoding.UTF8.GetBytes(Edited(link))));
            return;
        }

        // As a change, and then in the copy of the level that somebody gets who joins.
        _ann.Side.Line.Receive(Encoding.UTF8.GetBytes(Edited(link)));
        _ann.Side.Pump(_world.Now);
        LookAt(_ann.Level);

        Assert.Null(_ann.Side.EndReason);
        Assert.NotEmpty(_ann.Level.FindByName("bad"));

        var entity = _world.Level.Registry.Create();
        _world.Level.Registry.Set(entity, new ObjectName("bad"));
        _world.Level.Registry.Set(entity, LevelJson.Deserialize<PrefabLink>(link));
        LookAt(_world.Level);
        var bob = new Player("Bob");
        _world.Players.Clear();
        _world.Players.Add(bob);
        _world.Host.Welcome(bob.AtHost, "Bob", _world.Now);
        _world.Settle();
        Assert.Null(bob.Side.EndReason);
        LookAt(bob.Level);
        Assert.Equal(World.State(_world.Level), World.State(bob.Level));
        Assert.All(bob.Level.PrefabProblems(), item => Assert.InRange(item.Problem.Length, 1, 2000));

        string Edited(string value)
        {
            return $$$$$"""{"is":"edited","sequence":{{{{{_world.Host.Sequence + 1}}}}},"person":1,"agent":false,"objects":[{"id":"1-ffff","created":true,"parts":{"fluint.name":{"value":{"value":"bad"}},"fluint.prefab":{"value":{{{{{value}}}}} } } }]}""";
        }

        void LookAt(LevelDocument? level)
        {
            for (var i = 0; i < 3 && level != null; i++)
            {
                _annModules.Prefabs.Update(level);
                _ = level.PrefabProblems().ToList();
                _ = level.Objects().SelectMany(found => level.PiecesOf(found)).ToList();
            }
        }
    }

    [Fact]
    public void HalfALetterInAPathIsRefused()
    {
        // JSON cannot carry it, but a value that a module of the host has made can have it.
        var entity = _world.Level.Registry.Create();
        _world.Level.Registry.Set(entity, new PrefabLink("prefabs/\ud800.prefab", new Vector3(float.NaN, 1, 1)));
        _world.Modules.Prefabs.Update(_world.Level);
        Assert.Contains(_world.Level.PrefabProblems(), item => item.Copy == entity);
    }

    [Theory]
    [InlineData("""{"id":"9-1","fluint.name":{"value":"a"},"fluint.solid":{}}""")]
    [InlineData("""{"id":"9-1","fluint.name":{},"fluint.solid":{}}""")]
    [InlineData("""{"id":"9-1","fluint.name":{"value":"a"},"fluint.entity":{}}""")]
    [InlineData("""{"id":"9-1","fluint.name":{"value":"a"},"fluint.prefab":{}}""")]
    [InlineData("""{"id":"9-1","fluint.name":{"value":"a"},"fluint.prefab":{"path":"prefabs/door.prefab","size":[0,0,0]}}""")]
    [InlineData("not json")]
    public void ADamagedFileIsAPlaceholderToo(string line)
    {
        File.WriteAllText(Path.Combine(_folder, "ann", "bad.prefab"),
            $$"""{"fluint_prefab":1,"unit":"metre","axes":"right-handed, x east, y up, z south"}{{'\n'}}{{line}}{{'\n'}}""");
        var level = new LevelDocument();
        level.Registry.Set(level.Registry.Create(), new PrefabLink("bad.prefab"));
        _annModules.Prefabs.Update(level);
        _ = level.Objects().SelectMany(found => level.PiecesOf(found)).ToList();
        Assert.NotEmpty(level.PrefabProblems());
    }

    [Fact]
    public void OnlyPrefabsInsideTheProjectAreRead()
    {
        var hana = Path.Combine(_folder, "hana");
        var prefab = File.ReadAllBytes(Path.Combine(hana, "prefabs", "door.prefab"));
        File.WriteAllBytes(Path.Combine(_folder, "outside.prefab"), prefab);
        File.WriteAllBytes(Path.Combine(hana, "prefabs", "other.level"), prefab);
        Directory.CreateDirectory(Path.Combine(hana, ".hidden"));
        File.WriteAllBytes(Path.Combine(hana, ".hidden", "x.prefab"), prefab);
        File.CreateSymbolicLink(Path.Combine(hana, "prefabs", "link.prefab"), Path.Combine(_folder, "outside.prefab"));
        Directory.CreateSymbolicLink(Path.Combine(hana, "way-out"), _folder);

        // Past the check of what arrives, as if that had a hole.
        foreach (var path in new[]
                 {
                     "../outside.prefab", Path.Combine(_folder, "outside.prefab"), "prefabs/../../outside.prefab", "prefabs/other.level",
                     ".hidden/x.prefab", "prefabs/link.prefab", "way-out/outside.prefab"
                 })
        {
            _world.Level.Registry.Set(_world.Level.Registry.Create(), new PrefabLink(path));
            _world.Modules.Prefabs.Update(_world.Level);
            Assert.True(_world.Level.Prefabs.Contents[path] is { Source: null, Problem: not null }, path);
        }

        Assert.NotNull(_world.Level.Prefabs.Contents[Door].Source);
    }

    [Fact]
    public void SomebodyWithoutTheFileSeesABlockAndCanDoEverythingElse()
    {
        Assert.Equal($"Your project has no \"{Door}\". Copies of it are shown as a block until the file is there.", ProblemAtAnn());
        Assert.True(Assert.Single(_ann.Level.PiecesOf(Find("door-1"))).IsPlaceholder);
        Assert.Empty(_world.Level.PrefabProblems());

        foreach (var json in new[]
                 {
                     """{"op":"translate","objects":["door-1"],"by":[3,0,0]}""", """{"op":"scale","objects":["door-1"],"factor":[2,1,-1]}""",
                     """{"op":"duplicate","objects":["door-1"],"offset":[0,0,4]}""",
                     """{"op":"group","name":"both","objects":["door-1","crate"]}"""
                 })
        {
            Must(json);
            _world.Settle();
            _world.AssertSame();
        }

        // Somebody who has the file and somebody who has not drag it one after the other.
        var id = World.Id(_ann.Level, "door-1");
        _annModules.Editor.Begin(_ann.Session, "move", [id]);
        _world.Settle();
        Assert.Contains("Ann", _world.Do(_world.HostSession, """{"op":"translate","objects":["door-1"],"by":[1,0,0]}""").Error!.Message);
        Must("""{"op":"translate","objects":["door-1"],"by":[1,0,0]}""");
        _annModules.Editor.Commit(_ann.Session);
        _world.Settle();
        _world.Must(_world.HostSession, """{"op":"translate","objects":["door-1"],"by":[1,0,0]}""");
        _world.Settle();
        _world.AssertSame();

        Must("""{"op":"delete","objects":["door-1"]}""");
        _world.Settle();
        _world.AssertSame();
        Assert.Empty(_world.Level.FindByName("door-1"));
        _annModules.Editor.Undo(_ann.Session);
        _world.Settle();
        _world.AssertSame();
        Assert.Single(_world.Level.FindByName("door-1"));
    }

    [Fact]
    public void WhatNeedsTheFileSaysSo()
    {
        Assert.Contains("Your project has no", Do("""{"op":"place_copy","prefab":"door","position":[0,0,9]}""").Error!.Message);
        Assert.Contains("Your project has no", Do("""{"op":"detach_copy","objects":["door-1"]}""").Error!.Message);

        // The file arrives, by whatever way, and is seen without doing anything.
        Directory.CreateDirectory(Path.Combine(_folder, "ann", "prefabs"));
        File.Copy(Path.Combine(_folder, "hana", Door), Path.Combine(_folder, "ann", Door));
        Patient.Until(() => ProblemAtAnn() == null);

        Must("""{"op":"place_copy","prefab":"door","name":"door-2","position":[0,0,9]}""");
        Must("""{"op":"detach_copy","objects":["door-1"]}""");
        _world.Settle();
        _world.AssertSame();
        Assert.False(_world.Level.Registry.Has<PrefabLink>(Assert.Single(_world.Level.FindByName("door-1"))));
    }

    [Fact]
    public void AGuestCannotHideTheHostsCopiesBehindTooMany()
    {
        // Heavy enough that 67 copies are over the limit of 1 000 000 objects.
        var level = new LevelDocument();
        for (var i = 0; i < 15_000; i++)
        {
            var entity = level.Registry.Create();
            level.Registry.Set(entity, new ObjectName($"p{i}"));
            level.Registry.Set(entity, Pose.Identity);
        }

        _world.Modules.Packet.GetSingleton<ILevelDocuments>().Save(level, "prefabs/heavy.prefab");
        var answers = new List<Message?>();
        for (var i = 1; i <= 68; i++)
        {
            Send(Create(i, """{"path":"prefabs/heavy.prefab"}"""));
            answers.Add(Answer());
        }

        Assert.All(answers.Take(66), answer => Assert.IsType<Accepted>(answer));
        Assert.All(answers.Skip(66), answer => Assert.Equal("The copies in this level would have too many objects.", Assert.IsType<Refused>(answer).Reason));
        Assert.Empty(_world.Level.Prefabs.Excess);
        Assert.Equal(67, _world.Level.Objects().Count(entity => _world.Level.Registry.Has<PrefabLink>(entity)));
    }

    [Fact]
    public void AGuestCannotNameThousandsOfPrefabs()
    {
        for (var i = 0; i < 3; i++) // Trying again must not help.
        {
            Send(Request(string.Join(',', Enumerable.Range(1, 1100).Select(number => Object(number, $$"""{"path":"prefabs/x{{number}}.prefab"}""")))));
            Assert.Contains("too many different prefabs", Assert.IsType<Refused>(Answer()).Reason);
            Assert.Single(_world.Level.Prefabs.Contents);
        }
    }

    [Fact]
    public void AGuestWhoseRequestsTakeLong_WaitsTwiceAsLong()
    {
        // The host looks when it begins, whether there is time left, and before and after a request. So the first one takes half a second.
        new long[] { 0, 0, 0, 500 }.ToList().ForEach(_world.Clock.Next.Enqueue);
        Send(Create(1, """{"path":"prefabs/door.prefab"}"""));
        Send(Create(2, """{"path":"prefabs/door.prefab"}"""));
        var begin = _world.Now;
        _world.Host.Pump(begin);
        Assert.Equal(1, Answers());
        _world.Host.Pump(begin + 999);
        Assert.Equal(0, Answers());
        _world.Host.Pump(begin + 1000);
        Assert.Equal(1, Answers());

        int Answers()
        {
            var count = 0;
            while (_ann.AtHost.TryTake(out var bytes))
            {
                count += Message.Read(bytes) is Accepted ? 1 : 0;
            }

            return count;
        }
    }

    [Fact]
    public void AGuestCannotPutAPrefabIntoItself()
    {
        _world.Level.Path = Door;
        Send(Create(1, $$"""{"path":"{{Door}}"}"""));
        Assert.Equal("The prefab would contain itself.", Assert.IsType<Refused>(Answer()).Reason);
    }

    [Fact]
    public void AGuestKeepsNothingUnlessTheHostAllowsIt()
    {
        var documents = _annModules.Packet.GetSingleton<ILevelDocuments>();
        var export = _annModules.Packet.GetSingleton<ILevelExport>();
        var ways = new Action[]
        {
            () => documents.Save(_ann.Level, "levels/kept.level"), () => documents.SaveCopy(_ann.Level, "prefabs/kept.prefab"),
            () => export.Export(_ann.Level, "obj"), () => export.BuildScene(_ann.Level),
            () => Throw(Do("""{"op":"make_prefab","objects":["crate"],"prefab":"crate"}"""))
        };
        foreach (var way in ways)
        {
            var refused = Assert.Throws<LevelEditException>(way);
            Assert.Equal("not_yours", refused.Code);
            Assert.StartsWith("This level belongs to Hana, who does not allow keeping a copy.", refused.Message);
        }

        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_folder, "ann"), "*", SearchOption.AllDirectories));
        _world.Host.AllowCopies(true);
        _world.Settle();
        Assert.All(ways, way => way());
        _world.Settle();
        _world.AssertSame();

        // Also when the connection is gone, and nobody knows any more whose it was.
        _world.Host.AllowCopies(false);
        _world.Settle();
        _world.Host.Stop("Bye.", "Bye.");
        _world.Settle();
        Assert.Contains("belongs to", Assert.Throws<LevelEditException>(ways[0]).Message);

        static void Throw(EditResult result)
        {
            if (result.Error is { } error)
            {
                throw new LevelEditException(error.Code, error.Message);
            }
        }
    }

    [Fact]
    public void MakingAPrefabSaysWhereTheFileIsAndAsksForHoldsFirst()
    {
        _world.Host.AllowCopies(true);
        _world.Settle();
        _world.Editor.Begin(_world.HostSession, "move", [World.Id(_world.Level, "crate")]);
        _world.Settle();
        Assert.Contains("Hana", Do("""{"op":"make_prefab","objects":["crate"],"prefab":"crate"}""").Error!.Message);
        Assert.False(File.Exists(Path.Combine(_folder, "ann", "prefabs", "crate.prefab")));
        _world.Editor.Commit(_world.HostSession);
        _world.Settle();

        Assert.Contains(Must("""{"op":"make_prefab","objects":["crate"],"prefab":"crate"}""").Warnings, warning => warning.Contains("only in your project"));
        _world.Settle();
        _world.AssertSame();
        _world.Modules.Prefabs.Update(_world.Level);
        Assert.Contains(_world.Level.PrefabProblems(), item => item.Problem == "There is no prefab \"prefabs/crate.prefab\".");
    }

    private string? ProblemAtAnn()
    {
        _annModules.Prefabs.Update(_ann.Level);
        return _ann.Level.PrefabProblems().Select(item => item.Problem).FirstOrDefault();
    }

    private Entity Find(string name)
    {
        return Assert.Single(_ann.Level.FindByName(name));
    }

    private EditResult Do(string json)
    {
        return _annModules.Editor.ExecuteJson(_ann.Session, json);
    }

    private EditResult Must(string json)
    {
        var result = Do(json);
        Assert.True(result.Ok, result.Error?.Message);
        return result;
    }

    // ---------------------------------------------------------------------------------------------------------
    // A guest with a program of their own
    // ---------------------------------------------------------------------------------------------------------

    private string Object(int sequence, string link)
    {
        var id = $"{_ann.Level.Registry.PeerId:x}-{sequence + 0xf000:x}";
        return $$$$$"""{"id":"{{{{{id}}}}}","created":true,"parts":{"fluint.name":{"value":{"value":"copy-{{{{{sequence}}}}}"}},"fluint.prefab":{"value":{{{{{link}}}}} } } }""";
    }

    private string Create(int sequence, string link)
    {
        return Request(Object(sequence, link));
    }

    private string Request(string objects)
    {
        return $$"""{"is":"edit","number":{{++_number}},"agent":false,"drag":0,"objects":[{{objects}}]}""";
    }

    private void Send(string text)
    {
        _ann.AtHost.Receive(Encoding.UTF8.GetBytes(text));
    }

    private Message? Answer()
    {
        for (var i = 0; i < 3; i++)
        {
            while (_ann.AtHost.TryTake(out var bytes))
            {
                if (Message.Read(bytes) is Accepted or Refused or Bye)
                {
                    return Message.Read(bytes);
                }
            }

            _world.Now += 1000;
            _world.Host.Pump(_world.Now);
        }

        return null;
    }
}
