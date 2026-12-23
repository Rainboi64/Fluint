using System.Reflection;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.SDK.Base;
using Fluint.SDK.Commands.Base;

namespace Fluint.Commands.Tests;

/// <summary>
///     The gateway: what a caller is offered, what happens when it asks for more, and what is written down.
///     Sample is Write, Ping is Read, Forward declares nothing (so it is Dangerous), Sql is Read but Restricted.
/// </summary>
public class GatewayTests
{
    private static readonly CommandCaller Agent = CommandCaller.Agent("test-agent", "session-1");

    private static readonly Type[] Commands = [typeof(Sample), typeof(Ping), typeof(Forward), typeof(Sql)];

    private static string[] Names(ICommandGateway gateway, CommandCaller caller)
    {
        return gateway.List(caller).Select(command => command.Descriptor.Name).ToArray();
    }

    // ---- the access policy ----

    [Fact]
    public void AnAgent_IsOfferedReadAndWrite_ButNotDangerousOrRestricted()
    {
        var gateway = Packets.Create(Commands).GetSingleton<ICommandGateway>();

        Assert.Equal(["help", "list", "ping", "sample"], Names(gateway, Agent));
    }

    [Fact]
    public void TheConsole_IsOfferedEverything()
    {
        var gateway = Packets.Create(Commands).GetSingleton<ICommandGateway>();

        Assert.Equal(["forward", "help", "list", "ping", "sample", "sql"], Names(gateway, CommandCaller.Console));
    }

    [Fact]
    public void TheAllowlist_OpensExactlyTheCommandsItNames()
    {
        var configuration = new FakeConfiguration().AllowForAgents("Forward");
        var gateway = Packets.Create(configuration, Commands).GetSingleton<ICommandGateway>();

        Assert.Equal(["forward", "help", "list", "ping", "sample"], Names(gateway, Agent));

        // Read on every call: the owner edits the file and it applies without a restart.
        configuration.AllowForAgents("sql");
        Assert.Contains("sql", Names(gateway, Agent));
    }

    [Fact]
    public void WithoutAConfiguration_NothingIsOnTheAllowlist()
    {
        var policy = new CommandAccessPolicy();
        var dangerous = new Forward().Descriptor;

        Assert.False(policy.IsAllowed(Agent, dangerous));
        Assert.True(policy.IsAllowed(CommandCaller.Console, dangerous));
        Assert.True(policy.IsAllowed(Agent, new Ping().Descriptor));
    }

    // ---- invoking ----

    [Fact]
    public void AllowedCall_RunsThroughTheRunner_AndIsWrittenToTheAuditLog()
    {
        var packet = Packets.Create(Commands);
        var gateway = packet.GetSingleton<ICommandGateway>();

        var result = gateway.Invoke(Agent, "sample", Packets.Json("""{"name":"crate","count":2}"""));

        Assert.Equal(CommandStatus.Success, result.Status);
        Assert.Equal("crate", packet.GetInstances<Sample>().Single().Last.Name);

        var entry = Assert.Single(Packets.Audit(packet));
        Assert.Equal(Agent, entry.Caller);
        Assert.Equal("sample", entry.Command);
        Assert.Equal(CommandAccess.Write, entry.Access);
        Assert.Equal("""{"name":"crate","count":2}""", entry.Arguments);
        Assert.Equal(CommandAuditOutcome.Ran, entry.Outcome);
        Assert.Equal(CommandStatus.Success, entry.Status);
        Assert.Null(entry.Error);
        Assert.True(entry.Time > DateTimeOffset.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public void RefusedCall_DoesNotRun_AndLooksLikeACommandThatDoesNotExist()
    {
        var packet = Packets.Create(Commands);
        var gateway = packet.GetSingleton<ICommandGateway>();

        var denied = gateway.Invoke(Agent, "forward", Packets.Json("""{"command":"exit"}"""));
        var unknown = gateway.Invoke(Agent, "no-such-command", default(JsonElement));

        Assert.Equal(CommandStatus.Failure, denied.Status);
        Assert.Equal("The command 'forward' is not available.", denied.Message);
        Assert.Equal("The command 'no-such-command' is not available.", unknown.Message);

        // The log knows the difference, and that neither ran.
        var entries = Packets.Audit(packet);
        Assert.Equal([CommandAuditOutcome.Denied, CommandAuditOutcome.Unknown], entries.Select(entry => entry.Outcome));
        Assert.Equal(CommandAccess.Dangerous, entries[0].Access);
        Assert.Null(entries[1].Access);
        Assert.All(entries, entry => Assert.Null(entry.Status));
    }

    [Fact]
    public void RestrictedCommand_IsRefusedToAnAgent_UntilItIsAllowed()
    {
        var configuration = new FakeConfiguration();
        var gateway = Packets.Create(configuration, Commands).GetSingleton<ICommandGateway>();

        Assert.Equal("The command 'sql' is not available.", gateway.Invoke(Agent, "sql", default(JsonElement)).Message);

        configuration.AllowForAgents("sql");

        // Allowed now; it fails for another reason (this test host opened no database), which proves it ran.
        Assert.Contains("did not open an application database", gateway.Invoke(Agent, "sql", default(JsonElement)).Message);
    }

    [Fact]
    public void ConsoleCall_MayRunDangerousCommands_AndIsAuditedWithItsWords()
    {
        var packet = Packets.Create(Commands);
        var gateway = packet.GetSingleton<ICommandGateway>();

        var result = gateway.Invoke(CommandCaller.Console, "forward", ["echo", "--hi"]);

        Assert.Equal(CommandStatus.Success, result.Status);

        var entry = Assert.Single(Packets.Audit(packet));
        Assert.Equal(CommandCallerKind.Console, entry.Caller.Kind);
        Assert.Equal("""["echo","--hi"]""", entry.Arguments);
    }

    [Fact]
    public void FailedCall_IsAuditedWithItsError()
    {
        var packet = Packets.Create(Commands);

        var result = packet.GetSingleton<ICommandGateway>().Invoke(Agent, "sample", Packets.Json("""{"name":"crate"}"""));

        Assert.Equal(CommandStatus.Failure, result.Status);

        var entry = Assert.Single(Packets.Audit(packet));
        Assert.Equal(CommandAuditOutcome.Ran, entry.Outcome);
        Assert.Equal(CommandStatus.Failure, entry.Status);
        Assert.StartsWith("missing required parameter 'count'", entry.Error);
    }

    // ---- one shared set of commands ----

    [Fact]
    public void RunnerGatewayAndHelp_AllSeeTheSameCommands_WhoeverCreatedThem()
    {
        var packet = Packets.Create(typeof(Ping));
        var registry = packet.GetSingleton<ICommandRegistry>();

        // Two runners, as 'repeat' and 'write' would each create one. Neither holds a list of its own.
        Assert.Equal("pong", packet.CreateTransient<ICommandRunner>().Run("ping", []).Message);
        Assert.Equal("pong", packet.CreateTransient<ICommandRunner>().Run("ping", []).Message);

        Assert.Equal(registry.Commands.Select(command => command.Name), Names(packet.GetSingleton<ICommandGateway>(), CommandCaller.Console));
        Assert.Same(packet.GetInstances<Ping>().Single(), registry.Find("ping"));
    }

    [Fact]
    public void Refresh_TellsListenersOnlyWhenTheSetOfCommandsChanged()
    {
        var packet = Packets.Create(typeof(Ping));
        var registry = packet.GetSingleton<ICommandRegistry>();
        var gateway = packet.GetSingleton<ICommandGateway>();

        var raised = 0;
        gateway.CommandsChanged += () => raised++;

        registry.Refresh();
        Assert.Equal(1, raised);

        // Nothing was loaded or unloaded in between.
        registry.Refresh();
        Assert.Equal(1, raised);
    }

    // ---- the audit log file ----

    [Fact]
    public void FileAuditLog_AppendsOneJsonObjectPerLine_ReadableByTheOwnerOnly()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fluint-audit-{Guid.NewGuid():N}", "audit.jsonl");

        try
        {
            var log = new FileCommandAuditLog(path);

            log.Record(new CommandAuditEntry
            {
                Time = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero), Caller = Agent, Command = "sample",
                Access = CommandAccess.Write, Arguments = """{"name":"a+b"}""", Outcome = CommandAuditOutcome.Ran,
                Status = CommandStatus.Success, DurationMilliseconds = 1.26
            });
            log.Record(new CommandAuditEntry
            {
                Time = DateTimeOffset.UtcNow, Caller = CommandCaller.Console, Command = "exit",
                Arguments = new string('x', FileCommandAuditLog.MaxArgumentsLength + 100), Outcome = CommandAuditOutcome.Denied
            });

            var lines = File.ReadAllLines(path);
            Assert.Equal(2, lines.Length);

            var first = JsonDocument.Parse(lines[0]).RootElement;
            Assert.Equal("2026-12-23T10:00:00.0000000Z", first.GetProperty("time").GetString());
            Assert.Equal("test-agent", first.GetProperty("caller").GetString());
            Assert.Equal("agent", first.GetProperty("kind").GetString());
            Assert.Equal("session-1", first.GetProperty("session").GetString());
            Assert.Equal("write", first.GetProperty("access").GetString());
            Assert.Equal("""{"name":"a+b"}""", first.GetProperty("arguments").GetString());
            Assert.Equal("ran", first.GetProperty("outcome").GetString());
            Assert.Equal("success", first.GetProperty("status").GetString());
            Assert.Equal(1.3, first.GetProperty("ms").GetDouble());

            var second = JsonDocument.Parse(lines[1]).RootElement;
            Assert.Equal("denied", second.GetProperty("outcome").GetString());
            Assert.False(second.TryGetProperty("session", out _));
            Assert.Equal(FileCommandAuditLog.MaxArgumentsLength + 1, second.GetProperty("arguments").GetString()!.Length);

            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    // ---- JSON Schema ----

    [Fact]
    public void Schema_DescribesEveryParameter_AndIsWhatTheBinderAccepts()
    {
        var gateway = Packets.Create(typeof(Sample)).GetSingleton<ICommandGateway>();

        var schema = gateway.List(Agent).Single(command => command.Descriptor.Name == "sample").InputSchema;

        const string expected =
            """
            {"type":"object","properties":{
              "name":{"type":"string","description":"A name."},
              "count":{"type":"integer","minimum":0,"maximum":10,"description":"A whole number."},
              "scale":{"type":"number","description":"A fraction.","default":1.5},
              "visible":{"type":"boolean","description":"A switch.","default":false},
              "shape":{"type":"string","enum":["cube","sphere","rounded_cube"],"description":"One of a few words.","default":"cube"},
              "output_file":{"type":"string","description":"A file. (A file path.)"},
              "ids":{"type":"array","items":{"type":"integer"},"description":"Any number of whole numbers."}},
             "required":["name","count"],"additionalProperties":false}
            """;

        Assert.Equal(JsonSerializer.Serialize(JsonDocument.Parse(expected).RootElement), schema.GetRawText());
    }

    [Fact]
    public void Schema_OfACommandWithoutParameters_IsAnObjectThatAllowsNothing()
    {
        Assert.Equal("""{"type":"object","additionalProperties":false}""",
            CommandSchema.ForArguments(new Ping().Descriptor).GetRawText());
    }

    [Fact]
    public void Schema_IsGeneratedForACommandFromAnotherAssembly()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fluint.Commands.Tests.ExternalModule.dll");
        var greet = Assembly.LoadFrom(path).GetType("Fluint.Commands.Tests.ExternalModule.Greet", true)!;

        var gateway = Packets.Create(greet).GetSingleton<ICommandGateway>();
        var schema = gateway.List(Agent).Single(command => command.Descriptor.Name == "greet").InputSchema;

        const string expected =
            """
            {"type":"object","properties":{
              "name":{"type":"string","description":"Who to greet."},
              "times":{"type":"integer","minimum":1,"maximum":5,"description":"How many times.","default":1},
              "mood":{"type":"string","enum":["friendly","very_formal"],"description":"The tone of the greeting.","default":"friendly"}},
             "required":["name"],"additionalProperties":false}
            """;

        Assert.Equal(JsonSerializer.Serialize(JsonDocument.Parse(expected).RootElement), schema.GetRawText());

        // And the call goes all the way through: gateway, runner, binder, the command in the other DLL.
        var result = gateway.Invoke(Agent, "greet", Packets.Json("""{"name":"Ada","mood":"very_formal"}"""));
        Assert.Equal("Good day, Ada.", result.Message);
    }
}
