//
// ProgramTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Fluint.Layer;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Modularity;
using Fluint.Layer.Multiplayer;
using Fluint.Layer.Networking;
using Fluint.Layer.Threading;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Multiplayer.Tests;

/// <summary>Whole programs, found by the module loader and connected over this computer's own network.</summary>
public sealed class ProgramTests(ITestOutputHelper output) : IDisposable
{
    private readonly List<Program> _programs = [];

    public void Dispose()
    {
        _programs.ForEach(program => program.Dispose());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoProgramsBuildTogether(bool hasWindow)
    {
        var (host, guest) = (Start(hasWindow), Start(hasWindow));
        var level = host.NewLevel();
        host.Edit("""{"op":"create_box","name":"crate","min":[0,0,0],"max":[1,1,1]}""");
        var invitation = host.Multiplayer.Host(level, "Hana");
        Assert.StartsWith("127.0.0.1:", invitation);
        var copy = await guest.Multiplayer.JoinAsync(invitation, "Ann");
        Assert.Same(copy, guest.Host.Workspace.Current);
        Assert.Equal("only_looking", guest.Edit("""{"op":"create_box","name":"a","min":[2,0,0],"max":[3,1,1]}""").Error?.Code);

        host.Multiplayer.Allow(2, LevelAccess.Build);
        await Until(() => guest.Read(() => copy.Sharing!.Find(2)?.Access == LevelAccess.Build));
        Assert.True(guest.Edit("""{"op":"create_box","name":"a","min":[2,0,0],"max":[3,1,1]}""").Ok);
        Assert.True(host.Edit("""{"op":"create_box","name":"b","min":[4,0,0],"max":[5,1,1]}""").Ok);
        await Until(() => guest.Read(() => copy.Sharing!.Unconfirmed == 0 && copy.Registry.EntityCount == 3) && host.Read(() => level.Registry.EntityCount == 3));

        Assert.Equal(host.Read(() => World.State(level)), guest.Read(() => World.State(copy)));
        Assert.False(guest.Read(() => copy.IsModified));
        guest.Multiplayer.Leave();
        Assert.Empty(guest.Host.Workspace.Documents);
        await Until(() => host.Read(() => level.Sharing!.People.Length == 1));
        host.Multiplayer.Leave();
        Assert.Null(level.Sharing);
        Assert.True(host.Edit("""{"op":"delete","objects":["a"]}""").Ok);
    }

    [Fact]
    public async Task AChangeArrivesWithinAFrameOrTwo()
    {
        var (host, guest, level, copy) = await Joined();
        var times = new List<double>();
        for (var i = 0; i < 50; i++)
        {
            var expected = guest.Read(() => copy.Registry.EntityCount) + 1;
            var time = Stopwatch.StartNew();
            host.Edit($$"""{"op":"create_box","min":[{{i * 2}},0,0],"max":[{{i * 2 + 1}},1,1]}""");
            await Until(() => copy.Registry.EntityCount == expected);
            times.Add(time.Elapsed.TotalMilliseconds);
        }

        times.Sort();
        output.WriteLine($"median {times[25]:0.0} ms, worst {times[^1]:0.0} ms");
        Measured.Under(250, times[25], "until a change arrives");
    }

    [Fact]
    public async Task AWrongCodeDoesNotGetInAndTheLevelStaysOpenForOthers()
    {
        var (host, guest) = (Start(), Start());
        var invitation = host.Multiplayer.Host(host.NewLevel(), "Hana");
        var wrong = await Assert.ThrowsAsync<LevelEditException>(() => guest.Multiplayer.JoinAsync(invitation[..^1] + (invitation[^1] == 'A' ? 'B' : 'A'), "Ann"));
        Assert.Contains("code is wrong", wrong.Message);
        Assert.NotNull(await guest.Multiplayer.JoinAsync(invitation, "Ann"));
        Assert.Equal("already_shared", (await Assert.ThrowsAsync<LevelEditException>(() => guest.Multiplayer.JoinAsync(invitation, "Ann"))).Code);
    }

    [Theory]
    [InlineData("192.168.1.5:80/AAAAA-AAAAA")]
    [InlineData("0.0.0.0:80/AAAAA-AAAAA")]
    [InlineData("example.com:80/AAAAA-AAAAA")]
    [InlineData("127.0.0.1:1/AAAAA-AAAAA")]
    public async Task OnlyThisComputerCanBeReached(string invitation)
    {
        Assert.Equal("no_answer", (await Assert.ThrowsAsync<LevelEditException>(() => Start().Multiplayer.JoinAsync(invitation, "Ann"))).Code);
    }

    [Fact]
    public async Task GarbageAndHalfMessagesHurtNobody()
    {
        var (host, guest, level, copy) = await Joined();
        var port = int.Parse(host.Multiplayer.Invitation!.Split(':', '/')[1]);
        var random = new Random(1);
        var strangers = new List<TcpClient>();
        for (var i = 0; i < 40; i++)
        {
            var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port);
            strangers.Add(client);
            var bytes = new byte[random.Next(1, 600)];
            random.NextBytes(bytes);
            if (i % 3 == 0)
            {
                bytes = [0x7f, 0xff, 0xff, 0xff, .. bytes]; // Claims to be two gigabytes long.
            }
            else if (i % 3 == 1 && bytes.Length > 4)
            {
                BinaryPrimitives.WriteInt32BigEndian(bytes, bytes.Length + 100); // Promises more than it sends.
            }

            try
            {
                await client.GetStream().WriteAsync(bytes);
            }
            catch (IOException)
            {
            }
        }

        host.Edit("""{"op":"create_box","name":"still","min":[0,0,0],"max":[1,1,1]}""");
        await Until(() => guest.Read(() => copy.FindByName("still").Count == 1));
        strangers.ForEach(client => client.Dispose());
        Assert.Equal(2, host.Read(() => level.Sharing!.People.Length));

        // Once the strangers are gone or timed out, others can come in again.
        Assert.NotNull(await Start().Multiplayer.JoinAsync(host.Multiplayer.Invitation!, "Late"));
    }

    [Fact]
    public async Task WhoeverIsStillAtTheDoorIsSentAwayWhenTheSharingEnds()
    {
        var host = Start();
        host.Multiplayer.Host(host.NewLevel(), "Hana");
        var port = int.Parse(host.Multiplayer.Invitation!.Split(':', '/')[1]);
        using var stranger = new TcpClient();
        await stranger.ConnectAsync(IPAddress.Loopback, port);
        await stranger.GetStream().WriteAsync(new byte[] { 0 }); // The beginning of a message that never comes.
        await Task.Delay(300); // Until they are being greeted. If that takes longer, this test proves less, but it does not fail.

        host.Multiplayer.Leave();

        using var patience = new CancellationTokenSource(Patient.Limit);
        try
        {
            Assert.Equal(0, await stranger.GetStream().ReadAsync(new byte[1], patience.Token));
        }
        catch (IOException)
        {
            // Closed in the other way.
        }
    }

    [Fact]
    public async Task WhenAProgramDiesTheOtherIsToldAndCanJoinAgain()
    {
        var (host, guest, level, copy) = await Joined();
        guest.Edit("""{"op":"create_box","name":"mine","min":[0,0,0],"max":[1,1,1]}""");
        host.Dispose();
        await Until(() => guest.Read(() => !copy.Sharing!.IsActive));
        Assert.Contains("replaced a module", guest.Read(() => copy.Sharing!.EndReason));
        Assert.Contains(copy, guest.Host.Workspace.Documents);

        var other = Start();
        var again = await guest.Multiplayer.JoinAsync(other.Multiplayer.Host(other.NewLevel(), "Hana"), "Ann");
        Assert.Equal([again], guest.Host.Workspace.Documents);
        await Until(() => guest.Read(() => again.Sharing!.Find(2) != null)); // Who is there comes after the level.
        Assert.Equal(LevelAccess.Look, guest.Read(() => again.Sharing!.Find(2)!.Access));
    }

    [Fact]
    public async Task AGuestKeepsACopyOnlyWhenTheHostAllowsIt()
    {
        var (host, guest, _, copy) = await Joined();
        host.Multiplayer.AllowCopies(true);
        await Until(() => guest.Read(() => copy.Sharing!.MaySave));
        guest.Multiplayer.Leave();
        Assert.Null(copy.Sharing);
        Assert.True(copy.IsModified);
        Assert.Same(copy, guest.Host.Workspace.Current);
    }

    [Fact]
    public async Task ARemovedPersonNeedsTheNewInvitation()
    {
        var (host, guest, _, copy) = await Joined();
        var old = host.Multiplayer.Invitation!;
        var renewed = host.Multiplayer.Remove(2);
        await Until(() => guest.Read(() => !copy.Sharing!.IsActive));
        Assert.Contains("code is wrong", (await Assert.ThrowsAsync<LevelEditException>(() => guest.Multiplayer.JoinAsync(old, "Ann"))).Message);
        Assert.NotNull(await guest.Multiplayer.JoinAsync(renewed, "Ann"));
    }

    [Fact]
    public async Task ClosingTheLevelEndsTheSharing()
    {
        var (host, guest, level, copy) = await Joined();
        host.Read(() => host.Host.Workspace.Documents.Remove(level));
        await Until(() => guest.Read(() => !copy.Sharing!.IsActive));
        Assert.Contains("stopped sharing", guest.Read(() => copy.Sharing!.EndReason));
    }

    [Fact]
    public async Task AnAgentCannotOpenTheLevelOrRaiseRights()
    {
        var agent = CommandCaller.Agent("bot", "1");
        var (host, _, level, _) = await Joined();
        var gateway = host.Host.Packet.GetSingleton<ICommandGateway>();
        Assert.Equal(["share-people"], gateway.List(agent).Select(command => command.Descriptor.Name).Where(name => name.StartsWith("share", StringComparison.Ordinal)));

        // Also not when somebody put these commands on the list of allowed ones.
        var context = new CommandContext(agent, (_, _) => CommandResult.Success, (_, _) => CommandResult.Success);
        foreach (var (name, arguments) in new (string, object)[]
                 {
                     ("share-host", new { }), ("share-allow", new { person = 2, access = "build", agents = true }),
                     ("share-remove", new { person = 2 }), ("share-copies", new { allowed = true })
                 })
        {
            var result = host.Host.Packet.CreateTransient<ICommandRunner>().Run(name, JsonSerializer.SerializeToElement(arguments), context);
            Assert.Equal(CommandStatus.Failure, result.Status);
            Assert.Contains("Only the person", result.Message);
        }

        Assert.Equal(LevelAccess.Look, host.Read(() => level.Sharing!.Find(2)!.AgentAccess));

        var people = gateway.Invoke(agent, "share-people", default(JsonElement));
        Assert.Equal(CommandStatus.Success, people.Status);
        Assert.DoesNotContain(host.Multiplayer.Invitation!, people.Message + people.Data);
    }

    [Fact]
    public async Task ThePersonDoesEverythingWithCommands()
    {
        var (host, guest) = (Start(false), Start(false));
        host.NewLevel();
        host.Edit("""{"op":"create_box","name":"crate","min":[0,0,0],"max":[1,1,1]}""");
        var invitation = host.Run("share-host", new { name = "Hana" }).GetProperty("invitation").GetString()!;
        guest.Run("share-join", new { invitation, name = "Ann" });
        host.Run("share-allow", new { person = 2, access = "build" });
        await Until(() => guest.Run("share-people").GetProperty("people")[1].GetProperty("access").GetString() == "build");
        guest.Read(() =>
        {
            var copy = guest.Host.Workspace.Current!;
            guest.Host.Editor.Begin(LevelWorkspace.SessionFor(copy, "ann", LevelUserKind.Person), "move", [World.Id(copy, "crate")]);
            return true;
        });
        await Until(() => host.Run("share-people").GetProperty("holds").GetArrayLength() == 1);
        Assert.Equal("Ann", host.Run("share-people").GetProperty("holds")[0].GetProperty("by").GetString());
        Assert.NotEqual(invitation, host.Run("share-remove", new { person = 2 }).GetProperty("invitation").GetString());
        host.Run("share-leave");
        Assert.Equal("alone", host.Run("share-people").GetProperty("state").GetString());
    }

    [Theory]
    [InlineData(typeof(Multiplayer))]
    [InlineData(typeof(INetworkTransport))]
    public void TheModulesReferenceOnlyTheLayer(Type module)
    {
        var assembly = module == typeof(Multiplayer) ? module.Assembly : Assert.Single(Start().Host.Packet.GetInstances<INetworkTransport>()).GetType().Assembly;
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(),
            reference => reference.Name!.StartsWith("Fluint.", StringComparison.Ordinal) && reference.Name != "Fluint.Layer");

        // Static fields would survive when the module is replaced. Constants, options and names are fine.
        var state = assembly.GetTypes().Where(type => !type.Name.Contains('<'))
            .SelectMany(type => type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)).Where(field => !field.IsInitOnly && !field.IsLiteral);
        Assert.Empty(state.Where(field => !field.Name.StartsWith('<')));
    }

    [Fact]
    public async Task WithoutANetworkModuleItSaysSo()
    {
        await CannotShare("no_transport", "No network module is loaded");
    }

    [Fact]
    public async Task WithSeveralNetworkModulesItDoesNotGuess()
    {
        await CannotShare("several_transports", "Fluint.Multiplayer.Tests, Fluint.Multiplayer.Tests", typeof(FirstTransport), typeof(SecondTransport));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplacingTheNetworkModuleEndsTheConnectionWithAMessage(bool atTheHost)
    {
        var (host, guest) = (Start(), Start());
        using var hosting = host.OwnMultiplayer();
        using var joining = guest.OwnMultiplayer();
        var level = host.NewLevel();
        var copy = await joining.JoinAsync(hosting.Host(level, "Hana"), "Ann");
        var (program, module) = atTheHost ? (host, hosting) : (guest, joining);

        // Another module that leaves does not matter.
        program.Read(() => module.StopUsing([], TimeSpan.FromSeconds(1))).Dispose();
        Assert.True(guest.Read(() => copy.Sharing!.IsActive));

        program.Read(() => module.StopUsing([.. program.Host.Packet.GetInstances<INetworkTransport>()], TimeSpan.FromSeconds(1))).Dispose();
        if (atTheHost)
        {
            Assert.Contains("network module was replaced", level.Sharing!.EndReason);
            await Until(() => guest.Read(() => !copy.Sharing!.IsActive));
            Assert.Contains("replaced a module", copy.Sharing!.EndReason);
        }
        else
        {
            Assert.Contains("network module was replaced", copy.Sharing!.EndReason);
            await Until(() => host.Read(() => level.Sharing!.People.Length == 1));
            hosting.Leave();
        }

        // And again, with whatever is loaded then.
        Assert.NotNull(await joining.JoinAsync(hosting.Host(level, "Hana"), "Ann"));
    }

    private async Task CannotShare(string code, string message, params Type[] transports)
    {
        var modules = new ModuleCollection();
        foreach (var transport in transports)
        {
            modules.AddInstanced(transport);
        }

        using var packet = modules.GenerateModulePacket(null);
        var program = Start();
        using var multiplayer = program.OwnMultiplayer(packet);
        var level = program.NewLevel();
        for (var i = 0; i < 2; i++) // The first time must leave nothing behind.
        {
            var hosting = Assert.Throws<LevelEditException>(() => multiplayer.Host(level, "Hana"));
            var joining = await Assert.ThrowsAsync<LevelEditException>(() => multiplayer.JoinAsync("127.0.0.1:80/AAAAA-AAAAA", "Ann"));
            Assert.Equal((code, code), (hosting.Code, joining.Code));
            Assert.Contains(message, hosting.Message);
        }

        Assert.Null(level.Sharing);
    }

    private async Task<(Program Host, Program Guest, LevelDocument Level, LevelDocument Copy)> Joined()
    {
        var (host, guest) = (Start(), Start());
        var level = host.NewLevel();
        return (host, guest, level, await guest.Multiplayer.JoinAsync(host.Multiplayer.Host(level, "Hana"), "Ann"));
    }

    private Program Start(bool hasWindow = true)
    {
        var program = new Program(hasWindow);
        _programs.Add(program);
        return program;
    }

    private static Task Until(Func<bool> condition, [CallerArgumentExpression(nameof(condition))] string what = "")
    {
        return Patient.UntilAsync(condition, what: what);
    }

    /// <summary>A program with a main thread that draws frames, or the console one that has none.</summary>
    private sealed class Program : IDisposable
    {
        private readonly Thread? _main;
        private volatile bool _isClosing;

        public Program(bool hasWindow)
        {
            if (!hasWindow)
            {
                return;
            }

            using var ready = new ManualResetEventSlim();
            _main = new Thread(() =>
            {
                using var pump = Dispatcher.BindToCurrentThread();
                ready.Set();
                while (!_isClosing)
                {
                    pump.RunPending();
                    Thread.Sleep(8); // 120 frames a second.
                }
            }) { IsBackground = true };
            _main.Start();
            ready.Wait();
        }

        public TestHost Host { get; } = new();

        public IMultiplayer Multiplayer => Host.Packet.GetSingleton<IMultiplayer>();

        /// <summary>The class itself and not what the container puts in front of it, to do what a swap does.</summary>
        public Multiplayer OwnMultiplayer(ModulePacket? packet = null)
        {
            return new Multiplayer(Host.Workspace, packet ?? Host.Packet, Dispatcher);
        }

        private IMainThreadDispatcher Dispatcher => Host.Packet.GetSingleton<IMainThreadDispatcher>();

        public void Dispose()
        {
            _isClosing = true;
            _main?.Join();
            Host.Dispose();
        }

        public LevelDocument NewLevel()
        {
            return Read(() =>
            {
                var level = new LevelDocument();
                Host.Workspace.Documents.Add(level);
                Host.Workspace.Current = level;
                return level;
            });
        }

        public EditResult Edit(string json)
        {
            return Read(() => Host.Editor.ExecuteJson(LevelWorkspace.SessionFor(Host.Workspace.Current!, "me", LevelUserKind.Person), json));
        }

        public T Read<T>(Func<T> read)
        {
            return Dispatcher.Invoke(read);
        }

        public JsonElement Run(string name, object? arguments = null)
        {
            var result = Host.Packet.CreateTransient<ICommandRunner>().Run(name, JsonSerializer.SerializeToElement(arguments ?? new { }));
            Assert.True(result.Status == CommandStatus.Success, result.Message);
            return Assert.IsType<JsonElement>(result.Data);
        }
    }

    internal class FirstTransport : INetworkTransport
    {
        public INetworkListener Listen(int port)
        {
            throw new InvalidOperationException("Nobody may use this one.");
        }

        public Task<INetworkConnection> ConnectAsync(string address, CancellationToken cancellation)
        {
            throw new InvalidOperationException("Nobody may use this one.");
        }
    }

    internal sealed class SecondTransport : FirstTransport;
}
