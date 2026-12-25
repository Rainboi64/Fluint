//
// SlowCommandTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Threading;
using Assert = Xunit.Assert;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>A command that keeps the window from drawing is named in the log, and one that nobody waits for any more does not begin.</summary>
public class SlowCommandTests
{
    private static CommandResult Ask(ModulePacket packet, string command, CancellationToken cancellation = default)
    {
        return packet.GetSingleton<ICommandGateway>().Invoke(CommandCaller.Agent("tester", null), command, (string[])[], cancellation);
    }

    private static string[] WarningsOf(ModulePacket packet)
    {
        return [.. ((RecordingLogger)packet.GetSingleton<ILogger>()).Warnings];
    }

    [Theory]
    [InlineData("slow-on-main", "slow-on-main")]
    [InlineData("slow-part-on-main", "slow-part-on-main")] // Of a command on its caller's thread that part counts.
    [InlineData("runs-slow", "slow-on-main")] // Once, and with the name of the one that was slow.
    public void OneThatTakesLongOnTheMainThread_LeavesOneWarning(string asked, string named)
    {
        var packet = TestPacket.Create(typeof(SlowOnMain), typeof(SlowPartOnMain), typeof(RunsSlow));
        using var loop = new TestLoop(packet.GetSingleton<IMainThreadDispatcher>(), true);
        Assert.Equal(CommandStatus.Success, Ask(packet, asked).Status);
        // The answer is there a moment before the warning.
        Patient.Until(() => WarningsOf(packet).Length > 0);
        Ask(packet, "list");
        var warning = Assert.Single(WarningsOf(packet));
        Assert.EndsWith($", {named}", warning);
        Assert.InRange(int.Parse(warning.Split(", ")[^2]), 500, 180_000);
    }

    [Fact]
    public void QuickOnesAndThoseOnOtherThreads_LeaveNone()
    {
        var packet = TestPacket.Create(typeof(WhereAmI), typeof(SlowOnCaller));
        using var loop = new TestLoop(packet.GetSingleton<IMainThreadDispatcher>(), true);
        Ask(packet, "slow-on-caller");
        Ask(packet, "whereami");
        Assert.DoesNotContain(WarningsOf(packet), warning => warning.Contains("slow-on-caller"));
    }

    [Fact]
    public async Task OneThatIsCancelledWhileItWaits_DoesNotBegin()
    {
        var packet = TestPacket.Create(typeof(WhereAmI));
        using var loop = new TestLoop(packet.GetSingleton<IMainThreadDispatcher>());
        using var cancel = new CancellationTokenSource();
        var call = Task.Run(() => Ask(packet, "whereami", cancel.Token));
        cancel.Cancel();
        await Patient.UntilAsync(() =>
        {
            loop.RunFrame();
            return call.IsCompleted;
        });
        var result = await call;
        Assert.Equal((CommandStatus.Failure, "The command was cancelled."), (result.Status, result.Message));
        Assert.Equal(0, packet.GetInstances<WhereAmI>().Single().Ran.CurrentCount);
    }

    [Command("slow-on-main", "Takes long.", Access = CommandAccess.Read)]
    public class SlowOnMain : Command<NoArguments>
    {
        public override CommandResult Run(NoArguments arguments)
        {
            Thread.Sleep(600);
            return CommandResult.Success;
        }
    }

    [Command("slow-on-caller", "Takes long.", Access = CommandAccess.Read)]
    [CommandThread(CommandThread.Caller)]
    public class SlowOnCaller : Command<NoArguments>
    {
        public override CommandResult Run(NoArguments arguments)
        {
            Thread.Sleep(600);
            return CommandResult.Success;
        }
    }

    [Command("slow-part-on-main", "Takes long.", Access = CommandAccess.Read)]
    [CommandThread(CommandThread.Caller)]
    public class SlowPartOnMain(IMainThreadDispatcher dispatcher) : Command<NoArguments>
    {
        public override CommandResult Run(NoArguments arguments)
        {
            return Context.OnMain(dispatcher, () =>
            {
                Thread.Sleep(600);
                return CommandResult.Success;
            });
        }
    }

    [Command("runs-slow", "Runs one that takes long.", Access = CommandAccess.Read)]
    public class RunsSlow : Command<NoArguments>
    {
        public override CommandResult Run(NoArguments arguments)
        {
            return Context.Run("slow-on-main", (string[])[]);
        }
    }
}
