//
// HostileTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Multiplayer.Tests;

/// <summary>A guest with a program of their own, who sends whatever they like.</summary>
public sealed class HostileTests : IDisposable
{
    private const string Pose = """{"position":[0,0,0],"rotation":[0,0,0,1]}""";
    private readonly World _world = new();
    private readonly Player _eve;
    private readonly string _crate;
    private long _number;

    public HostileTests()
    {
        _world.Box(_world.HostSession, "crate");
        _crate = World.Id(_world.Level, "crate").ToString();
        _eve = _world.Join("Eve");
    }

    public void Dispose()
    {
        _world.Dispose();
    }

    [Theory]
    [InlineData("""{"fluint.transform":{"value":{"position":[NaN,0,0],"rotation":[0,0,0,1]}}}""")]
    [InlineData("""{"fluint.transform":{"value":{"position":["NaN",0,0],"rotation":[0,0,0,1]}}}""")]
    [InlineData("""{"fluint.transform":{"value":{"position":[1e30,0,0],"rotation":[0,0,0,1]}}}""")]
    [InlineData("""{"fluint.transform":{"value":{"position":[1e300,0,0],"rotation":[0,0,0,1]}}}""")]
    [InlineData("""{"fluint.transform":{"value":{"position":[0,0,0],"rotation":[0,0,0,0]}}}""")]
    [InlineData("""{"fluint.transform":{"value":{"position":[0,0,0]}}}""")]
    [InlineData("""{"fluint.transform":{"value":null}, "fluint.name":{"value":{}}}""")]
    [InlineData("""{"fluint.name":{"value":{"value":null}}}""")]
    [InlineData("""{"fluint.name":{"value":{"value":"@all"}}}""")]
    [InlineData("""{"fluint.name":{"value":{"value":"a\nb"}}}""")]
    [InlineData("""{"fluint.name":{"value":{"value":"\ud800"}}}""")]
    [InlineData("""{"fluint.solid":{"value":{}}}""")]
    [InlineData("""{"fluint.solid":{"value":{"solid":null}}}""")]
    [InlineData("""{"fluint.solid":{"value":{"solid":{"orientation":"outward","next_vertex":0,"next_face":0,"vertices":[],"faces":[]}}}}""")]
    [InlineData("""{"fluint.solid":{"value":{"solid":{"orientation":"outward","next_vertex":0,"next_face":0,"vertices":[[0,0,0,0],[1,1,0,0],[2,0,1,0]],"faces":[null]}}}}""")]
    [InlineData("""{"fluint.solid":{"value":{"solid":{"orientation":"outward","next_vertex":0,"next_face":0,"vertices":[[0,0,0,0],[1,1,0,0],[2,0,1,0]],"faces":[{"id":0,"vertices":[0,1,2],"material":""}]}}}}""")]
    [InlineData("""{"fluint.solid":{"value":{"solid":{"orientation":"outward","next_vertex":2147483647,"next_face":0,"vertices":[[2147483646,0,0,0]],"faces":[]}}}}""")]
    [InlineData("""{"fluint.entity":{"value":{"class_name":"x","properties":null}}}""")]
    [InlineData("""{"fluint.material":{"value":{"material":"x","color":"red"}}}""")]
    [InlineData("""{"fluint.member":{"value":{"group":"none"}}}""")]
    [InlineData("""{"fluint.grid":{"value":{"name":"g","east":2000000000,"up":2000000000,"south":2000000000,"at":[0,0,0],"cell":1}}}""")]
    [InlineData("""{"fluint.grid":{"value":{"name":"g","east":10,"up":1,"south":0,"at":[0,0,0],"cell":1}}}""")]
    [InlineData("""{"fluint.grid":{"value":{"name":"g","east":10,"up":1,"south":10,"at":[1e30,0,0],"cell":1}}}""")]
    [InlineData("""{"fluint.grid":{"value":{"east":10,"up":1,"south":10,"at":[0,0,0],"cell":1}}}""")]
    [InlineData("""{"fluint.value":{"value":{"name":"v","type":"spell","grid":"","about":""}}}""")]
    [InlineData("""{"fluint.value":{"value":{"name":null,"type":"number"}}}""")]
    [InlineData("""{"fluint.cells":{"value":{"value":"v","tile":-1,"is_by_hand":true,"cells":""}}}""")]
    [InlineData("""{"fluint.cells":{"value":{"value":"v","tile":0,"is_by_hand":true,"cells":null}}}""")]
    [InlineData("""{"fluint.surface":{"value":{"value":null,"material":""}}}""")]
    [InlineData("""{"fluint.joint_keys":{"value":{"items":[{"key":"escape","does":"speed","value":60}]}}}""")]
    [InlineData("""{"fluint.joint_keys":{"value":{"items":[{"key":"w","does":"speed","value":"NaN"}]}}}""")]
    [InlineData("""{"fluint.joint_keys":{"value":{"items":[{"key":123456,"does":"speed","value":60}]}}}""")]
    [InlineData("""{"fluint.unknown":{"value":{"values":{"a":1}}}}""")]
    [InlineData("""{"bad name!":{"value":1}}""")]
    public void BadValuesAreRefusedAndNothingElseHappens(string parts)
    {
        var before = World.State(_world.Level);

        if (parts.Contains("[NaN") || parts.Contains("ud800"))
        {
            // Not even JSON, or not text: these end the connection.
            Assert.True(TrySend(Create(NewId(1), parts)) is not null || Answer() is Refused);
        }
        else
        {
            Send(Create(NewId(1), parts));
            Assert.IsType<Refused>(Answer());
        }

        Assert.Equal(before, World.State(_world.Level));
    }

    [Fact]
    public void AGoodOneWorksSoTheOthersFailForTheRightReason()
    {
        Send(Create(NewId(1), $$$$$"""{"fluint.transform":{"value":{{{{{Pose}}}}}},"fluint.name":{"value":{"value":"fine"}},"mod.thing":{"value":[1]}}"""));
        Assert.IsType<Accepted>(Answer());
        Assert.Single(_world.Level.FindByName("fine"));
    }

    [Fact]
    public void NewObjectsNeedAnIdOfTheirOwn()
    {
        foreach (var id in new[] { "1-ff", "abc-1", NewId(0), $"{_eve.Level.Registry.PeerId:x}-ffffffffffffffff" })
        {
            Send(Create(id, """{"fluint.name":{"value":{"value":"mine"}}}"""));
            Assert.Contains("not one of yours", Assert.IsType<Refused>(Answer()).Reason);
        }

        Send(Create(_crate, """{"fluint.name":{"value":{"value":"mine"}}}"""));
        Assert.Contains("exists already", Assert.IsType<Refused>(Answer()).Reason);
        Assert.Empty(_world.Level.FindByName("mine"));
    }

    [Fact]
    public void RightsAndHoldsAreCheckedByTheHost()
    {
        var delete = Edit("", DeleteCrate());
        _world.Host.Allow(_eve.Number, LevelAccess.Look, false);
        Send(delete());
        Assert.Contains("only look", Assert.IsType<Refused>(Answer()).Reason);

        _world.Host.Allow(_eve.Number, LevelAccess.Build, false);
        _world.Host.Allow(_eve.Number, LevelAccess.Look, true);
        Send(Edit(",\"x\":0", DeleteCrate())().Replace(",\"x\":0", "").Replace("\"agent\":false", "\"agent\":true"));
        Assert.Contains("agents", Assert.IsType<Refused>(Answer()).Reason);

        _world.Editor.Begin(_world.HostSession, "move", [World.Id(_world.Level, "crate")]);
        Send(delete());
        Assert.Contains("moved by Hana", Assert.IsType<Refused>(Answer()).Reason);
        _world.Editor.Commit(_world.HostSession);
        Send(delete());
        Assert.IsType<Accepted>(Answer());
        Assert.Empty(_world.Level.Objects());
    }

    [Fact]
    public void WhoClaimsToHaveSeenSomethingElseIsRefused()
    {
        Send(Edit("", $$$$$"""{"id":"{{{{{_crate}}}}}","parts":{"fluint.transform":{"was":"000000000000000000000000","value":{{{{{Pose}}}}}}}}""")());
        Assert.Contains("at the same moment", Assert.IsType<Refused>(Answer()).Reason);
        Send(Edit("", $$$$$"""{"id":"{{{{{_crate}}}}}","deleted":true,"parts":{}}""")());
        Assert.IsType<Refused>(Answer());
        Assert.Single(_world.Level.Objects());
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[1,2")]
    [InlineData("""{"is":"run_command","name":"exit"}""")]
    [InlineData("""{"is":"edit"}""")]
    [InlineData("""{"is":"edit","number":1,"agent":false,"drag":0,"objects":null}""")]
    [InlineData("""{"is":"edit","number":1,"agent":false,"drag":0,"objects":[null]}""")]
    [InlineData("""{"is":"edit","number":1,"agent":false,"drag":0,"objects":[],"path":"/etc/passwd"}""")]
    [InlineData("""{"is":"edit","number":1,"agent":false,"drag":0,"objects":[{"id":"a-1","parts":null}]}""")]
    [InlineData("""{"is":"edit","number":1,"agent":false,"drag":0,"objects":[{"id":"a-1","parts":{"x":null}}]}""")]
    [InlineData("""{"is":"edit","number":1,"agent":false,"drag":0,"objects":[{"id":"a-1","parts":{}},{"id":"a-1","parts":{}}]}""")]
    [InlineData("""{"is":"look","person":null,"agent":null}""")]
    [InlineData("""{"is":"look","person":{"selected":[],"camera":[0,0,0,0,0,0,0],"pointer":{"x":"NaN","y":0,"z":0,"number":1,"age":0}},"agent":{"selected":[],"camera":[0,0,0,0,0,0,0]}}""")]
    [InlineData("""{"is":"look","person":{"selected":[],"camera":[0,0,0,0,0,0,0],"pointer":{"x":0,"y":0,"z":0,"number":1,"age":0,"view":7}},"agent":{"selected":[],"camera":[0,0,0,0,0,0,0]}}""")]
    [InlineData("""{"is":"look","person":{"selected":[],"camera":[0,0,0,0,0,0,1e30]},"agent":{"selected":[],"camera":[0,0,0,0,0,0,0]}}""")]
    [InlineData("""{"is":"begin","number":1,"agent":false,"drag":1,"objects":["none"]}""")]
    public void NonsenseIsNoMessage(string text)
    {
        Assert.Throws<InvalidDataException>(() => _eve.AtHost.Receive(Encoding.UTF8.GetBytes(text)));
    }

    [Theory]
    [InlineData("""{"is":"edit","number":99,"agent":false,"drag":0,"objects":[]}""")]
    [InlineData("""{"is":"edit","number":1,"agent":false,"drag":7,"objects":[]}""")]
    [InlineData("""{"is":"begin","number":1,"agent":false,"drag":-1,"objects":[]}""")]
    [InlineData("""{"is":"accepted","number":1,"sequence":1}""")]
    [InlineData("""{"is":"look","person":{"selected":[],"view":"<b>","camera":[0,0,0,0,0,0,0]},"agent":{"selected":[],"camera":[0,0,0,0,0,0,0]}}""")]
    [InlineData("""{"is":"look","person":{"selected":[],"camera":[0,0,0,0,0,0,0],"pointer":{"x":1e30,"y":0,"z":0,"number":1,"age":0}},"agent":{"selected":[],"camera":[0,0,0,0,0,0,0]}}""")]
    [InlineData("""{"is":"look","person":{"selected":[],"camera":[0,0,0,0,0,0,0],"pointer":{"x":1e300,"y":0,"z":0,"number":1,"age":0}},"agent":{"selected":[],"camera":[0,0,0,0,0,0,0]}}""")]
    [InlineData("""{"is":"look","person":{"selected":[],"camera":[0,0,0,0,0,0,0],"pointer":{"x":0,"y":0,"z":0,"number":1,"age":-5}},"agent":{"selected":[],"camera":[0,0,0,0,0,0,0]}}""")]
    [InlineData("""{"is":"look","person":{"selected":[],"camera":[0,0,0,0,0,0,0],"pointer":{"x":0,"y":0,"z":0,"number":1,"age":9000000000000000000}},"agent":{"selected":[],"camera":[0,0,0,0,0,0,0]}}""")]
    [InlineData("""{"is":"look","person":{"selected":[],"camera":[0,0,0,0,0,0,0],"pointer":{"x":0,"y":0,"z":0,"number":1,"age":0,"note":"012345678901234567890123456789012345678901234567890123456789012345678901234567890"}},"agent":{"selected":[],"camera":[0,0,0,0,0,0,0]}}""")]
    [InlineData("""{"is":"welcome","you":1,"peer":"1"}""")]
    [InlineData("""{"is":"hello","version":1,"code":"x","name":"y"}""")]
    public void WhoBreaksTheRulesIsDisconnectedAndNobodyElse(string text)
    {
        var ben = _world.Join("Ben");
        _eve.AtHost.Receive(Encoding.UTF8.GetBytes(text));
        _world.Host.Pump(_world.Now);

        Assert.Equal(["Hana", "Ben"], _world.Host.Sharing.People.Select(person => person.Name));
        _world.Players.Remove(_eve);
        _world.Box(ben.Session, "still-works", 4);
        _world.Settle();
        _world.AssertSame();
    }

    [Fact]
    public void RandomBytesNeverDoMoreThanEndTheConnection()
    {
        var random = new Random(5);
        var good = Encoding.UTF8.GetBytes(Create(NewId(1), $$$$$"""{"fluint.transform":{"value":{{{{{Pose}}}}}},"fluint.name":{"value":{"value":"fine"}}}"""));
        for (var i = 0; i < 20_000; i++)
        {
            var bytes = good.ToArray();
            for (var change = random.Next(1, 6); change > 0; change--)
            {
                bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
            }

            var line = new Line(true);
            try
            {
                line.Receive(bytes[..random.Next(bytes.Length / 2, bytes.Length + 1)]);
            }
            catch (InvalidDataException)
            {
            }
        }
    }

    [Fact]
    public void AShapeThatTakesForeverToDrawIsRefused()
    {
        var corners = Enumerable.Range(0, 400).ToArray();
        var vertices = string.Join(',', corners.Select(i => FormattableString.Invariant($"[{i},{Math.Cos(i):0.###},{Math.Sin(i):0.###},0]")));
        var face = $$$$$"""{"id":0,"vertices":[{{{{{string.Join(',', corners)}}}}}],"material":"","mapping":{"space":"world","align":"face","scale":[1,1],"offset":[0,0],"rotation":0}}""";
        Send(Create(NewId(1), $$$$$"""{"fluint.solid":{"value":{"solid":{"orientation":"outward","next_vertex":0,"next_face":0,"vertices":[{{{{{vertices}}}}}],"faces":[{{{{{face}}}}}]}}}}"""));
        Assert.Contains("corners", Assert.IsType<Refused>(Answer()).Reason);
    }

    [Fact]
    public void NobodyCanFillTheMemory()
    {
        var text = new string('x', 60_000);
        var accepted = 0;
        Message? answer = null;
        for (var i = 1; i < 100_000 && answer is not Refused; i++)
        {
            // Many at once, as many objects as fit.
            var objects = Enumerable.Range(0, 60).Select(n => $$$$$"""{"id":"{{{{{NewId(i * 100 + n)}}}}}","created":true,"parts":{"mod.a":{"value":"{{{{{text}}}}}"}}}""");
            Send(Edit("", string.Join(',', objects))());
            answer = Answer();
            accepted++;
        }

        Assert.Contains("too much", Assert.IsType<Refused>(answer).Reason);
        Assert.InRange(accepted * 60L * text.Length, Limits.GrowthPerGuest / 2, Limits.GrowthPerGuest * 2);
    }

    [Fact]
    public void SomebodyWhoDoesNotReadCostsOnlySoMuch()
    {
        for (var i = 0; i < 5000; i++)
        {
            _world.Must(_world.HostSession, """{"op":"translate","objects":["crate"],"by":[1,0,0]}""");
            _world.Host.Pump(_world.Now++);
        }

        var waiting = 0;
        while (_eve.AtHost.TryTake(out _))
        {
            waiting++;
        }

        Assert.True(waiting <= Limits.BehindMessages + 10, $"{waiting} messages were waiting.");
    }

    [Fact]
    public void SomebodyWhoAsksWithoutReadingTheAnswersIsDisconnected()
    {
        _world.Host.Allow(_eve.Number, LevelAccess.Look, false);
        for (var i = 0; i < Limits.BehindMessages * 2 && !_eve.AtHost.IsEnded; i++)
        {
            Send(Create(NewId(i + 1), "{}"));
            _world.Host.Pump(_world.Now += 50);
        }

        Assert.True(_eve.AtHost.IsEnded);
        _world.Host.Pump(_world.Now);
        Assert.Single(_world.Host.Sharing.People);
    }

    [Fact]
    public void AGuestCannotHoldEverythingInManyDrags()
    {
        for (var drag = 1; drag <= Limits.DragsPerGuest + 1; drag++)
        {
            Send($$"""{"is":"begin","number":{{++_number}},"agent":false,"drag":{{drag}},"objects":[]}""");
        }

        for (var drag = 1; drag <= Limits.DragsPerGuest; drag++)
        {
            Assert.IsType<Accepted>(Answer());
        }

        Assert.IsType<Refused>(Answer());
    }

    [Fact]
    public void SendingFastMakesTheSenderWait()
    {
        var clock = new StoppedClock();
        var allowance = new Connection.Allowance(clock);
        var wait = TimeSpan.Zero;
        for (var i = 0; i < Limits.MessagesPerSecond * 3; i++)
        {
            wait = allowance.Use(10);
        }

        Assert.Equal(2, wait.TotalSeconds, 6);
        clock.Seconds = 2; // Whoever has waited may go on.
        Assert.Equal(1.0 / Limits.MessagesPerSecond, allowance.Use(10).TotalSeconds, 6);
        Assert.Equal(TimeSpan.Zero, new Connection.Allowance(clock).Use(1000));
        Assert.Equal(2, new Connection.Allowance(clock).Use(Limits.BytesPerSecond * 3).TotalSeconds, 6);
    }

    private sealed class StoppedClock : TimeProvider
    {
        public long Seconds { get; set; }

        public override long TimestampFrequency => 1;

        public override long GetTimestamp()
        {
            return Seconds;
        }
    }

    [Fact]
    public void CodesCannotBeTriedOut()
    {
        var now = 0L;
        var code = new JoinCode(() => now);
        Assert.Matches("^[2-9A-HJ-NP-Z]{5}-[2-9A-HJ-NP-Z]{5}$", code.Value);
        Assert.Equal(CodeAnswer.Right, code.Try(code.Value.ToLowerInvariant().Replace("-", "")));
        for (var i = 0; i < Limits.WrongCodes; i++)
        {
            Assert.Equal(CodeAnswer.Wrong, code.Try($"AAAAA-AAAA{i}"));
        }

        Assert.Equal(CodeAnswer.NotNow, code.Try(code.Value));
        now += Limits.WrongCodesSeconds * 1000;
        Assert.Equal(CodeAnswer.Right, code.Try(code.Value));

        var old = code.Value;
        code.Renew();
        Assert.Equal(CodeAnswer.Wrong, code.Try(old));
    }

    [Fact]
    public void AHostThatSendsNonsenseEndsTheConnectionAndNotTheProgram()
    {
        foreach (var text in new[]
                 {
                     """{"is":"edited","sequence":77,"person":1,"agent":false,"objects":[]}""",
                     """{"is":"accepted","number":5,"sequence":1}""",
                     """{"is":"welcome","you":2,"peer":"5"}""",
                     """{"is":"edit","number":1,"agent":false,"drag":0,"objects":[]}"""
                 })
        {
            using var world = new World();
            var ann = world.Join("Ann");
            ann.Side.Line.Receive(Encoding.UTF8.GetBytes(text));
            ann.Side.Pump(world.Now);
            Assert.Contains("makes no sense", ann.Side.EndReason);
            Assert.False(ann.Level.Sharing!.IsActive);
        }
    }

    private string NewId(int sequence)
    {
        return $"{_eve.Level.Registry.PeerId:x}-{sequence:x}";
    }

    private string Create(string id, string parts)
    {
        return Edit("", $$$$$"""{"id":"{{{{{id}}}}}","created":true,"parts":{{{{{parts}}}}}}""")();
    }

    private Func<string> Edit(string extra, string objects)
    {
        return () => $$"""{"is":"edit","number":{{++_number}},"agent":false,"drag":0{{extra}},"objects":[{{objects}}]}""";
    }

    private string DeleteCrate()
    {
        var parts = LevelParts.Read(_world.Level.Registry, StableId.Parse(_crate))!
            .Select(part => $"\"{part.Key}\":{{\"was\":\"{LevelParts.Fingerprint(LevelParts.TextOf(part.Value))}\"}}");
        return $$$$$"""{"id":"{{{{{_crate}}}}}","deleted":true,"parts":{{{{{{string.Join(',', parts)}}}}}}}""";
    }

    private void Send(string text)
    {
        _eve.AtHost.Receive(Encoding.UTF8.GetBytes(text));
    }

    private Exception? TrySend(string text)
    {
        return Record.Exception(() => Send(text));
    }

    // The next answer to a request.
    private Message? Answer()
    {
        for (var i = 0; i < 3; i++)
        {
            while (_eve.AtHost.TryTake(out var bytes))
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
