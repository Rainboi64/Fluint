using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.SDK.Commands.Base;

namespace Fluint.Commands.Tests;

/// <summary>
///     A running command knows who called it, and a command that runs other commands runs them for that
///     same caller, under that caller's rights. 'forward' is the Dangerous command no agent may reach here.
/// </summary>
public class CallerTests
{
    private static readonly CommandCaller Agent = CommandCaller.Agent("test-agent", "session-1");

    private static readonly Type[] Commands =
    [
        typeof(WhoCalled), typeof(Forward), typeof(Repeat), typeof(Write), typeof(Async), typeof(Load), typeof(NaiveWrapper)
    ];

    /// <summary>The agent is allowed the wrappers themselves, and still not 'forward'.</summary>
    private static ModulePacket PacketWithWrappersAllowed()
    {
        return Packets.Create(new FakeConfiguration().AllowForAgents("repeat", "write", "async", "load"), Commands);
    }

    private static CommandAuditEntry[] AuditOf(ModulePacket packet, string command)
    {
        lock (Packets.Audit(packet))
        {
            return Packets.Audit(packet).Where(entry => entry.Command == command).ToArray();
        }
    }

    private static CommandAuditEntry WaitForAudit(ModulePacket packet, string command)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (DateTime.UtcNow < deadline)
        {
            if (AuditOf(packet, command) is [var entry, ..])
            {
                return entry;
            }

            Thread.Sleep(10);
        }

        throw new TimeoutException($"No audit entry for '{command}' appeared.");
    }

    // ---- the caller reaches the command ----

    [Fact]
    public void ACommand_SeesTheCallerTheGatewayWasGiven()
    {
        var packet = Packets.Create(Commands);
        var gateway = packet.GetSingleton<ICommandGateway>();
        var command = packet.GetInstances<WhoCalled>().Single();

        Assert.Equal("called by test-agent (session-1)", gateway.Invoke(Agent, "who-called", default(JsonElement)).Message);
        Assert.Equal(Agent, command.LastCaller);
        Assert.Equal(Agent, command.LastAmbientCaller);

        Assert.Equal("called by console", gateway.Invoke(CommandCaller.Console, "who-called", (string[])[]).Message);
        Assert.Equal(CommandCaller.Console, command.LastCaller);

        // Once the call is over, nothing is left behind on this thread.
        Assert.Null(CommandContext.Current);
    }

    [Fact]
    public void WithoutAGateway_TheRunnerCallsForTheConsole()
    {
        var packet = Packets.Create(Commands);

        Assert.Equal("called by console", packet.CreateTransient<ICommandRunner>().Run("who-called", []).Message);
    }

    [Fact]
    public void RunByHand_OutsideAnyRunner_TheCommandIsDetached()
    {
        var command = new WhoCalled();

        command.Run(NoArguments.Instance);

        Assert.Equal(CommandCaller.Console, command.LastCaller);
        Assert.Null(command.LastAmbientCaller);
        Assert.Equal(CommandStatus.Failure, CommandContext.Detached.Run("anything", (string[])[]).Status);
    }

    [Fact]
    public void HandWrittenCommands_GetTheContextWithTheirArguments()
    {
        CommandContext seen = null;
        var descriptor = new CommandDescriptor { Name = "by-hand", Access = CommandAccess.Read };
        var arguments = CommandBinder.FromTokens(descriptor, []);

        Assert.Null(arguments.Context);

        var context = new CommandContext(Agent, (_, _) => CommandResult.Success, (_, _) => CommandResult.Success);
        seen = arguments.WithContext(context).Context;

        Assert.Same(context, seen);
        Assert.Equal(Agent, seen.Caller);
    }

    // ---- wrappers keep the caller and its rights ----

    [Fact]
    public void Repeat_RunsTheInnerCommandAsItsOwnCaller()
    {
        var packet = PacketWithWrappersAllowed();

        var result = packet.GetSingleton<ICommandGateway>().Invoke(Agent, "repeat", Packets.Json("""{"count":2,"command":"who-called"}"""));

        Assert.Equal(CommandStatus.Success, result.Status);
        Assert.Equal("called by test-agent (session-1)\ncalled by test-agent (session-1)", result.Message);

        // The inner calls are in the audit log as the agent's own, next to the 'repeat' that made them.
        Assert.All(AuditOf(packet, "who-called"), entry => Assert.Equal(Agent, entry.Caller));
        Assert.Equal(2, AuditOf(packet, "who-called").Length);
        Assert.Equal(Agent, Assert.Single(AuditOf(packet, "repeat")).Caller);
    }

    [Fact]
    public void Repeat_CannotBeUsedByAnAgent_ToReachADangerousCommand()
    {
        var packet = PacketWithWrappersAllowed();

        var result = packet.GetSingleton<ICommandGateway>().Invoke(Agent, "repeat", (string[])["1", "forward", "exit"]);

        Assert.Equal(CommandStatus.Failure, result.Status);
        Assert.Equal("The command 'forward' is not available.", result.Message);
        Assert.Equal(0, packet.GetInstances<Forward>().Single().Runs);

        var inner = Assert.Single(AuditOf(packet, "forward"));
        Assert.Equal(CommandAuditOutcome.Denied, inner.Outcome);
        Assert.Equal(Agent, inner.Caller);
    }

    [Fact]
    public void TheConsole_MayStillRepeatADangerousCommand()
    {
        var packet = PacketWithWrappersAllowed();

        var result = packet.GetSingleton<ICommandGateway>().Invoke(CommandCaller.Console, "repeat", (string[])["2", "forward", "x"]);

        Assert.Equal(CommandStatus.Success, result.Status);
        Assert.Equal(2, packet.GetInstances<Forward>().Single().Runs);
    }

    [Fact]
    public void Write_CannotBeUsedByAnAgent_ToReachADangerousCommand()
    {
        var packet = PacketWithWrappersAllowed();
        var path = Path.Combine(Path.GetTempPath(), $"fluint-caller-{Guid.NewGuid():N}.txt");

        try
        {
            var refused = packet.GetSingleton<ICommandGateway>().Invoke(Agent, "write", (string[])[path, "forward", "exit"]);

            Assert.Equal(CommandStatus.Failure, refused.Status);
            Assert.Equal(0, packet.GetInstances<Forward>().Single().Runs);
            Assert.Equal(CommandAuditOutcome.Denied, Assert.Single(AuditOf(packet, "forward")).Outcome);

            var allowed = packet.GetSingleton<ICommandGateway>().Invoke(Agent, "write", (string[])[path, "who-called"]);

            Assert.Equal(CommandStatus.Success, allowed.Status);
            Assert.Equal("called by test-agent (session-1)", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Async_KeepsTheCaller_OnItsOwnThread_AndItsRights()
    {
        var packet = PacketWithWrappersAllowed();
        var gateway = packet.GetSingleton<ICommandGateway>();
        var who = packet.GetInstances<WhoCalled>().Single();

        Assert.Equal(CommandStatus.Success, gateway.Invoke(Agent, "async", (string[])["who-called"]).Status);
        Assert.True(who.Ran.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal(Agent, who.LastCaller);

        Assert.Equal(CommandStatus.Success, gateway.Invoke(Agent, "async", (string[])["forward", "exit"]).Status);

        var inner = WaitForAudit(packet, "forward");
        Assert.Equal(CommandAuditOutcome.Denied, inner.Outcome);
        Assert.Equal(Agent, inner.Caller);
        Assert.Equal(0, packet.GetInstances<Forward>().Single().Runs);
    }

    [Fact]
    public void Load_RunsEveryLineOfTheScript_AsTheCallerOfLoad()
    {
        var packet = PacketWithWrappersAllowed();
        var script = Path.Combine(Path.GetTempPath(), $"fluint-caller-{Guid.NewGuid():N}.flntsc");
        File.WriteAllText(script, "forward exit; who-called");

        var output = Console.Out;
        Console.SetOut(TextWriter.Null);

        try
        {
            var result = packet.GetSingleton<ICommandGateway>().Invoke(Agent, "load", (string[])[script]);

            Assert.Equal(CommandStatus.Success, result.Status);
        }
        finally
        {
            Console.SetOut(output);
            File.Delete(script);
        }

        Assert.Equal(CommandAuditOutcome.Denied, Assert.Single(AuditOf(packet, "forward")).Outcome);
        Assert.Equal(0, packet.GetInstances<Forward>().Single().Runs);
        Assert.Equal(Agent, packet.GetInstances<WhoCalled>().Single().LastCaller);
        Assert.Equal(Agent, Assert.Single(AuditOf(packet, "who-called")).Caller);
    }

    [Fact]
    public void AWrapperThatCallsARunnerDirectly_IsHeldToTheSameRule()
    {
        // 'naive-wrapper' is Write, so the agent may use it, and it knows nothing about callers. The runner
        // notices that a command is running and sends the inner call back through that command's caller.
        var packet = Packets.Create(Commands);
        var gateway = packet.GetSingleton<ICommandGateway>();

        var refused = gateway.Invoke(Agent, "naive-wrapper", (string[])["forward", "exit"]);

        Assert.Equal("The command 'forward' is not available.", refused.Message);
        Assert.Equal(0, packet.GetInstances<Forward>().Single().Runs);

        var allowed = gateway.Invoke(Agent, "naive-wrapper", (string[])["who-called"]);

        Assert.Equal("called by test-agent (session-1)", allowed.Message);
    }

    // ---- names are texts from outside ----

    [Theory]
    [InlineData("claude-code", "claude-code")]
    [InlineData(null, "unknown")]
    [InlineData(" \t\u0000\u200b ", "unknown")]
    [InlineData("a\r\nb\u001b[31m", "a b[31m")]
    [InlineData("abc\u202edef", "abcdef")]
    [InlineData("claude (session-1)", "claude session-1")] // Otherwise it could pass for another agent's session.
    public void AnAgentsName_IsOneLine_WithoutInvisibleCharacters(string given, string shown)
    {
        Assert.Equal(shown, CommandCaller.Agent(given, null).Name);
    }

    [Fact]
    public void AnAgentsName_IsCut_AndNeverInTheMiddleOfACharacter()
    {
        Assert.Equal(new string('x', CommandCaller.LongestName - 3) + "...", CommandCaller.Agent(new string('x', 100_000), null).Name);

        var name = CommandCaller.Agent("x" + string.Concat(Enumerable.Repeat("\U0001F600", 50)), null).Name;
        Assert.InRange(name.Length, 1, CommandCaller.LongestName);
        Assert.DoesNotContain("\uFFFD", string.Concat(name.EnumerateRunes()));
    }
}
