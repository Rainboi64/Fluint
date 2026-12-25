//
// WindowGoesOnTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Machines;
using Fluint.Layer.Threading;
using Xunit;

namespace Fluint.Machines.Tests;

/// <summary>While an agent checks or runs a machine, the window goes on, and the person can do what they want. The thread of the test is the main thread.</summary>
public sealed class WindowGoesOnTests : IDisposable
{
    // Longer than any test waits.
    private static readonly object Long = new { seconds = 3600, looks = 1000 };

    private readonly MachineHost _host = MachineHost.WithEngine();
    private readonly IMainThreadPump _pump;

    public WindowGoesOnTests()
    {
        _pump = _host.Packet.GetSingleton<IMainThreadDispatcher>().BindToCurrentThread();
    }

    public void Dispose()
    {
        _pump.Dispose();
        _host.Dispose();
    }

    private Task<CommandResult> Ask(string command, object arguments, CancellationToken cancellation = default, string who = "tester")
    {
        var gateway = _host.Packet.GetSingleton<ICommandGateway>();
        return Task.Run(() => gateway.Invoke(CommandCaller.Agent(who, who), command, JsonSerializer.SerializeToElement(arguments), cancellation), CancellationToken.None);
    }

    private CommandResult Draw(Task<CommandResult> call)
    {
        Patient.Until(() => call.IsCompleted, () => _pump.RunPending());
        return call.GetAwaiter().GetResult();
    }

    // Until it has taken what it needs from the level and is at work.
    private void Begin()
    {
        Patient.Until(() => _pump.RunPending() > 0);
    }

    [Fact]
    public void ACheckNeverMovesTheLevel_AndEndsWhenItIsCancelled()
    {
        using var cancel = new CancellationTokenSource();
        var before = (_host.Level.Revision, _host.Motion.Version, _host.Motion.PartsVersion);
        var call = Ask("machine-check", Long, cancel.Token);
        Begin();
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(0, _pump.RunPending());
            Assert.Equal(MotionState.Stopped, _host.Motion.State);
            Thread.Sleep(1);
        }

        Assert.False(call.IsCompleted);
        cancel.Cancel();
        var result = Draw(call);
        Assert.Equal((CommandStatus.Failure, "The command was cancelled."), (result.Status, result.Message));
        Assert.Equal(before, (_host.Level.Revision, _host.Motion.Version, _host.Motion.PartsVersion));
    }

    [Fact]
    public void ThePersonEditsAndPlaysMeanwhile_AndTheAnswerSaysThatTheLevelHasChanged()
    {
        var alone = Draw(Ask("machine-check", new { seconds = 1, looks = 6 }));
        Assert.DoesNotContain("meanwhile", alone.Message);
        var call = Ask("machine-check", new { seconds = 1, looks = 6 });
        Begin();
        _host.Runner.Play(_host.Level);
        _host.Block("new", 0, 20);
        _host.Runner.Follow(_host.Level);
        var result = Draw(call);
        Assert.Equal(MotionState.Playing, _host.Motion.State);
        Assert.Contains("The level was changed meanwhile.", result.Message);
        Assert.StartsWith(alone.Message!, result.Message);
    }

    [Fact]
    public void TheLevelIsClosedMeanwhile()
    {
        var call = Ask("machine-check", new { seconds = 0.5, looks = 2 });
        Begin();
        _host.Workspace.Documents.Remove(_host.Level);
        _host.Workspace.Current = null;
        Assert.Contains("The level was closed meanwhile.", Draw(call).Message);
    }

    [Fact]
    public void TwoChecksAtOnce_SayTheSameAsOneAlone()
    {
        var question = new { seconds = 1, looks = 6 };
        var alone = Draw(Ask("machine-check", question));
        var (one, other) = (Ask("machine-check", question), Ask("machine-check", question, who: "another"));
        Assert.Equal([alone.Message, alone.Message], [Draw(one).Message, Draw(other).Message]);
        Assert.Equal(alone.Data!.ToString(), one.Result.Data!.ToString());
    }

    [Fact]
    public void ARunToAFarTimeGoesInPieces_AndIsTheSame()
    {
        _host.Runner.RunTo(_host.Level, 8);
        var expected = Places();
        _host.Runner.Stop(_host.Level);
        var pieces = 0;
        var call = Ask("machine-run", new { to = 8 });
        Patient.Until(() => call.IsCompleted, () => pieces += _pump.RunPending());
        Assert.Equal(CommandStatus.Success, call.Result.Status);
        Assert.True(pieces > 3, $"{pieces} pieces");
        Assert.Equal(expected, Places());

        string Places()
        {
            return string.Join('\n', _host.Motion.Parts.Select(part => (object)part.Motion).Append(_host.Motion.Step));
        }
    }

    [Fact]
    public void WhoeverStopsTheMachinesMeanwhile_StopsTheRunToo()
    {
        var call = Ask("machine-run", new { to = 1_000_000 });
        Patient.Until(() => _host.Motion.Step > 0, () => _pump.RunPending());
        _host.Runner.Stop(_host.Level);
        var result = Draw(call);
        Assert.Equal(CommandStatus.Failure, result.Status);
        Assert.Contains("stopped the machines meanwhile", result.Message);
        Assert.Equal(MotionState.Stopped, _host.Motion.State);
    }

    [Fact]
    public void ACancelledRunStandsStillWhereItIs()
    {
        using var cancel = new CancellationTokenSource();
        var call = Ask("machine-run", new { to = 1_000_000 }, cancel.Token);
        Patient.Until(() => _host.Motion.Step > 0, () => _pump.RunPending());
        cancel.Cancel();
        Assert.Equal("The command was cancelled.", Draw(call).Message);
        Assert.Equal(MotionState.Paused, _host.Motion.State);
    }
}
