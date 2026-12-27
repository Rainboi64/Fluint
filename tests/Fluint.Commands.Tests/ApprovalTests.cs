using Fluint.Graphics.API.Common.Input;
using Fluint.Layer.Approvals;
using Fluint.Layer.Commands;
using Fluint.Layer.Input;
using Fluint.SDK.Base;
using Fluint.SDK.Commands.Base;

namespace Fluint.Commands.Tests;

/// <summary>Who may answer a question, and that a yes is good for exactly one run.</summary>
public class ApprovalTests
{
    private readonly FakeScript _script = new();
    private readonly ApprovalRequests _requests;

    public ApprovalTests()
    {
        _requests = new ApprovalRequests(_script);
    }

    private static ApprovalQuestion About(string subject)
    {
        return new ApprovalQuestion { Kind = "module", Subject = subject, AskedBy = "test", Facts = "", Warning = "" };
    }

    private ApprovalRequest WaitFor(int id, ApprovalState state)
    {
        Patient.Until(() => _requests.Find(id)!.State == state, now: () => _requests.Find(id)!.ToString(), what: $"question {id} is {state}");
        return _requests.Find(id)!;
    }

    [Fact]
    public void WithoutAWindow_TheAnswerIsNo_AndSaysWhy()
    {
        var request = _requests.Ask(About("A"), () => throw new InvalidOperationException("must not run"));

        Assert.Equal(ApprovalState.Refused, request.State);
        Assert.Contains("window", request.Text);
        using var window = _requests.ShowQuestions();
        Assert.False(_requests.Allow(request.Id));
    }

    [Fact]
    public void AYes_RunsItOnce_AndUndoOnce()
    {
        using var window = _requests.ShowQuestions();
        var (runs, undos) = (0, 0);
        var id = _requests.Ask(About("A"), () =>
        {
            Interlocked.Increment(ref runs);
            return new ApprovalOutcome(true, "done", () =>
            {
                Interlocked.Increment(ref undos);
                return new ApprovalOutcome(true, "undone");
            });
        }).Id;

        Assert.Equal(0, runs);
        Assert.True(_requests.Allow(id));
        Assert.False(_requests.Allow(id));
        Assert.True(WaitFor(id, ApprovalState.Done).CanUndo);
        Assert.False(_requests.Allow(id));
        Assert.True(_requests.Undo(id));
        Assert.False(WaitFor(id, ApprovalState.Undone).CanUndo);
        Assert.False(_requests.Undo(id));
        Assert.Equal((1, 1), (runs, undos));
    }

    [Fact]
    public void ANo_NeverRunsIt_AndTheReasonIsKept()
    {
        using var window = _requests.ShowQuestions();
        var ran = false;
        var id = _requests.Ask(About("A"), () => new ApprovalOutcome(ran = true, "")).Id;

        Assert.True(_requests.Refuse(id, "too big"));
        Assert.False(_requests.Allow(id));
        Assert.Equal("The person said no: too big", _requests.Find(id)!.Text);
        Assert.False(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACommand_CannotAnswer_WhoeverCallsIt(bool isAgent)
    {
        using var window = _requests.ShowQuestions();
        var id = _requests.Ask(About("A"), () => throw new InvalidOperationException("must not run")).Id;
        var caller = isAgent ? CommandCaller.Agent("claude", null) : CommandCaller.Console;

        using (CommandContext.Enter(new CommandContext(caller, (_, _) => null, (_, _) => null)))
        {
            Assert.False(_requests.Allow(id));
            Assert.False(_requests.Refuse(id));
            // What the command starts is still the command.
            Assert.False(Task.Run(() => _requests.Allow(id)).Result);
        }

        Assert.Equal(ApprovalState.Waiting, _requests.Find(id)!.State);
    }

    [Fact]
    public void WhileAnAgentMovesTheMouse_NoAnswerCounts()
    {
        using var window = _requests.ShowQuestions();
        var id = _requests.Ask(About("A"), () => new ApprovalOutcome(true, "")).Id;
        _script.IsAgentPlaying = true;

        Assert.False(_requests.CanAnswer);
        Assert.False(_requests.Allow(id));
        Assert.False(_requests.Refuse(id));

        _script.IsAgentPlaying = false;
        Assert.True(_requests.Allow(id));
    }

    [Fact]
    public void ANewerQuestion_ReplacesTheOldOne_AndClosingTheWindowIsANo()
    {
        var window = _requests.ShowQuestions();
        var old = _requests.Ask(About("A"), () => new ApprovalOutcome(true, "")).Id;
        var other = _requests.Ask(About("B"), () => new ApprovalOutcome(true, "")).Id;
        var latest = _requests.Ask(About("A"), () => new ApprovalOutcome(true, "")).Id;

        Assert.Equal(ApprovalState.Withdrawn, _requests.Find(old)!.State);
        Assert.False(_requests.Allow(old));
        Assert.Equal(ApprovalState.Waiting, _requests.Find(other)!.State);

        window.Dispose();
        window.Dispose();
        Assert.Equal(ApprovalState.Refused, _requests.Find(latest)!.State);
        Assert.False(_requests.CanAsk);
    }

    [Fact]
    public void WhenTheActionThrows_ThePersonAndTheAskerReadWhy()
    {
        using var window = _requests.ShowQuestions();
        var id = _requests.Ask(About("A"), () => throw new InvalidOperationException("it changed")).Id;
        _requests.Allow(id);

        Assert.Equal("it changed", WaitFor(id, ApprovalState.Failed).Text);
    }

    [Fact]
    public void WindowInput_FromAnAgent_NeverCountsAsThePerson_ButFromTheConsoleItDoes()
    {
        var script = new InputScript { IsEnabled = true };
        var requests = new ApprovalRequests(script);
        using var window = requests.ShowQuestions();
        var id = requests.Ask(About("A"), () => new ApprovalOutcome(true, "")).Id;

        // Played like the window does: one step per frame. The whole time, and until the UI has surely seen the click, no
        // answer counts.
        var frames = Play(CommandCaller.Agent("claude", null), () => Assert.False(requests.Allow(id)));
        Assert.True(frames >= 3); // Up, the key down and up again.
        Assert.True(script.TryRelease());
        for (var i = 0; i < 20; i++)
        {
            script.NextFrame();
            Assert.False(requests.Allow(id));
        }

        for (var i = 0; i < 20; i++)
        {
            script.NextFrame();
        }

        Assert.True(requests.CanAnswer);
        Play(CommandCaller.Console, () => Assert.True(requests.CanAnswer));
        Assert.True(requests.Allow(id));

        // Nobody said who asked: not trusted.
        _ = script.PlayAsync([script.Current]);
        script.NextFrame();
        Assert.False(requests.CanAnswer);

        int Play(CommandCaller caller, Action onFrame)
        {
            using var isDone = new ManualResetEventSlim();
            var command = Task.Run(() =>
            {
                using var context = CommandContext.Enter(new CommandContext(caller, (_, _) => null, (_, _) => null));
                var result = new WindowInput(script).Run(new WindowInput.Arguments { Steps = "click 300 200; key Enter" });
                isDone.Set();
                return result;
            });
            Patient.Until(() =>
            {
                script.NextFrame();
                return script.Current is { Buttons.Count: > 0 };
            });
            var count = 0;
            while (!isDone.IsSet && count < 1000)
            {
                onFrame();
                script.NextFrame();
                count++;
                Thread.Sleep(1);
            }

            Assert.Equal(CommandStatus.Success, command.Result.Status);
            return count;
        }
    }

    // Fingers on the touchpad are no buttons, so a frame with a gesture must be known as the agent's just the same.
    [Theory]
    [InlineData("swipe 40 60")]
    [InlineData("pinch 0.2")]
    [InlineData("twist 30")]
    [InlineData("doubletap")]
    public void Gestures_FromAnAgent_NeverCountAsThePerson(string steps)
    {
        var script = new InputScript { IsEnabled = true };
        var requests = new ApprovalRequests(script);
        using var window = requests.ShowQuestions();
        var id = requests.Ask(About("A"), () => throw new InvalidOperationException("must not run")).Id;
        var command = Task.Run(() =>
        {
            using var context = CommandContext.Enter(new CommandContext(CommandCaller.Agent("claude", null), (_, _) => null, (_, _) => null));
            return new WindowInput(script).Run(new WindowInput.Arguments { Steps = steps });
        });

        Patient.Until(() =>
        {
            script.NextFrame();
            return script.Current is { Gestures.IsEmpty: false };
        });
        do
        {
            Assert.False(requests.Allow(id));
            Assert.False(requests.Refuse(id));
            script.NextFrame();
        } while (!command.IsCompleted);

        Assert.Equal(CommandStatus.Success, command.Result.Status);
        Assert.True(script.Current.Gestures.IsEmpty);
        Assert.False(requests.Allow(id));
        Assert.Equal(ApprovalState.Waiting, requests.Find(id)!.State);
    }

    private sealed class FakeScript : IInputScript
    {
        public bool IsEnabled { get; set; }
        public InputScriptFrame Current => null!;
        public InputScriptFrame Previous => null!;
        public bool IsAgentPlaying { get; set; }

        public IDisposable Lead(Func<InputScriptFrame> next, Action taken)
        {
            throw new NotSupportedException();
        }

        public Task PlayAsync(IReadOnlyList<InputScriptFrame> frames)
        {
            return Task.CompletedTask;
        }

        public void NextFrame()
        {
        }

        public bool TryRelease()
        {
            return true;
        }
    }
}
