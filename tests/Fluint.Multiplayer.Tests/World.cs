//
// World.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Concurrent;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Storage;
using Xunit;

namespace Fluint.Multiplayer.Tests;

/// <summary>The modules as the program sees them.</summary>
internal sealed class TestHost : IDisposable
{
    private static readonly ConcurrentDictionary<string, ModuleManifest> Manifests = new();

    public TestHost(string? project = null)
    {
        var manifest = Manifests.GetOrAdd("base", name => ModulesManager.GenerateManifest(Path.Combine(AppContext.BaseDirectory, name)));
        Workspace = new LevelWorkspace(project ?? Path.Combine(AppContext.BaseDirectory, "projects"));
        Modules = LoadedOnce.LoadManifest(manifest, configure: services =>
        {
            services.AddInstance<ILevelFileStore>(new LevelFileStore());
            services.AddInstance(Workspace);
        });
        Packet = Modules.GenerateModulePacket(null);
    }

    public LevelWorkspace Workspace { get; }

    public ModuleCollection Modules { get; }

    public ModulePacket Packet { get; }

    public IPrefabs Prefabs => Packet.GetSingleton<IPrefabs>();

    public ILevelEditor Editor => Packet.GetSingleton<ILevelEditor>();

    public void Dispose()
    {
        Packet.Dispose();
    }
}

/// <summary>
///     A host and guests in one test, connected by lines that deliver only when the test says so. Everything goes through
///     bytes, like on a real connection.
/// </summary>
internal sealed class World : IDisposable
{
    private readonly TestHost _modules;

    /// <param name="peer">The first half of the ids of what the host creates.</param>
    /// <param name="project">The host's project folder, for tests with prefabs.</param>
    public World(ulong peer = 1, string? project = null)
    {
        _modules = new TestHost(project);
        Level = new LevelDocument(peer);
        HostSession = Level.OpenSession("host");
        Host = new HostSide(Level, new MapState(), "Hana", _modules.Prefabs, Clock);
    }

    public TestHost Modules => _modules;

    public ILevelEditor Editor => _modules.Editor;

    public LevelDocument Level { get; }

    public LevelSession HostSession { get; }

    public HostSide Host { get; }

    public List<Player> Players { get; } = [];

    public long Now { get; set; } = 1000;

    /// <summary>With this the host measures how long requests take: no time at all, however busy the computer is, unless a test says otherwise.</summary>
    public HostClock Clock { get; } = new();

    public void Dispose()
    {
        _modules.Dispose();
    }

    public Player Join(string name, LevelAccess access = LevelAccess.Build, LevelAccess agents = LevelAccess.Build)
    {
        var player = new Player(name);
        Players.Add(player);
        Host.Welcome(player.AtHost, name, Now);
        Settle();
        Assert.Null(player.Side.EndReason);
        player.Session = player.Level.OpenSession(name);
        player.Agent = player.Level.OpenSession($"{name}-bot", LevelUserKind.Agent);
        Host.Allow(player.Number, access, false);
        Host.Allow(player.Number, agents, true);
        Settle();
        return player;
    }

    /// <summary>Lets everything arrive and be answered.</summary>
    public void Settle()
    {
        for (var i = 0; i < 40; i++)
        {
            Now += 100;
            Host.Pump(Now);
            foreach (var player in Players)
            {
                player.Deliver(int.MaxValue, int.MaxValue);
                player.Side.Pump(Now);
                player.Deliver(int.MaxValue, int.MaxValue);
            }
        }
    }

    public EditResult Do(LevelSession session, string json)
    {
        return Editor.ExecuteJson(session, json);
    }

    public EditResult Must(LevelSession session, string json)
    {
        var result = Do(session, json);
        Assert.True(result.Ok, result.Error?.Message);
        return result;
    }

    public void Box(LevelSession session, string name, int x = 0)
    {
        Must(session, $$"""{"op":"create_box","name":"{{name}}","min":[{{x}},0,0],"max":[{{x + 1}},1,1]}""");
    }

    public void AssertSame()
    {
        foreach (var player in Players)
        {
            Assert.Null(player.Side.EndReason);
            Assert.Equal(0, player.Level.Sharing!.Unconfirmed);
            Assert.Equal(State(Level), State(player.Level));
        }
    }

    public static StableId Id(LevelDocument level, string name)
    {
        return level.IdOf(Assert.Single(level.FindByName(name)));
    }

    /// <summary>Everything in the level, as the text that would be in its file.</summary>
    public static string State(LevelDocument level)
    {
        return string.Join('\n', level.Everything().SelectMany(entity => level.Registry.GetComponents(entity)
            .Select(record => $"{record.EntityId} {record.TypeName} {LevelJson.Serialize(record.Value)}").Prepend(level.IdOf(entity).ToString())));
    }
}

/// <summary>A guest's program, and both ends of its connection.</summary>
internal sealed class Player(string name, MapState map)
{
    public Player(string name) : this(name, new MapState())
    {
    }

    /// <summary>The views on their screen.</summary>
    public MapState Map => map;

    private readonly Queue<byte[]> _toGuest = [];
    private readonly Queue<byte[]> _toHost = [];

    public string Name => name;

    public GuestSide Side { get; } = new(new Line(false), map);

    public Line AtHost { get; } = new(true);

    public LevelDocument Level => Side.Document!;

    public int Number => Level.Sharing!.Me;

    public LevelSession Session { get; set; } = null!;

    public LevelSession Agent { get; set; } = null!;

    public IEnumerable<string> Notices => Level.Sharing!.Notices.Select(notice => notice.Text);

    /// <summary>Moves this many messages to each side, in order.</summary>
    public void Deliver(int toHost, int toGuest)
    {
        Move(Side.Line, _toHost, AtHost, toHost);
        Move(AtHost, _toGuest, Side.Line, toGuest);
    }

    private static void Move(Line from, Queue<byte[]> way, Line to, int count)
    {
        while (from.TryTake(out var bytes))
        {
            way.Enqueue(bytes);
        }

        while (count-- > 0 && way.TryDequeue(out var bytes))
        {
            to.Receive(bytes);
        }
    }
}

internal sealed class HostClock : TimeProvider
{
    private long _time;

    /// <summary>What goes by before each of the next looks at the clock, in milliseconds. Nothing after that.</summary>
    public Queue<long> Next { get; } = [];

    public override long TimestampFrequency => 1000;

    public override long GetTimestamp()
    {
        return _time += Next.TryDequeue(out var more) ? more : 0;
    }
}
