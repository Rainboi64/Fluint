//
// ConnectedTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.UI.Panels;
using Xunit;

namespace Fluint.Chat.Tests;

/// <summary>An agent that is connected over MCP answers, played by calls through the gateway like those of the MCP server.</summary>
public sealed class ConnectedTests : IDisposable
{
    private const string Connected = "Connected agent";

    private static readonly CommandCaller Agent = CommandCaller.Agent("some-agent", "one");
    private static readonly CommandCaller Second = CommandCaller.Agent("other-agent", "two");

    private readonly Program _program = new();

    public void Dispose()
    {
        _program.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWaitingAgentGetsTheMessage_BuildsAndAnswers(bool hasWindow)
    {
        using var program = new Program(hasWindow);
        program.Edit("""{"op":"create_box","name":"door","min":[0,0,0],"max":[1,2,1]}""");
        var door = program.Do(() => program.Level.IdOf(program.Level.FindByName("door")[0]));
        var wait = Task.Run(() => Say(program, Agent, "chat-wait"));
        await Program.Until(() => program.Chats.StateOf(Connected)!.IsReady);
        Assert.Equal("some-agent is waiting for a message.", program.Chats.StateOf(Connected)!.Text);

        var answer = program.Send("Add a crate", program.Do(() => program.Chats.Start(Connected)), door);
        var message = await wait;
        Assert.Contains("Ann writes:\n\nAdd a crate\n", message);
        Assert.Contains($"\"door\" ({door})", message);
        Assert.Contains("Open level: ", message);

        // Not finished, so it comes again and not to somebody else.
        Assert.Contains("Add a crate", Say(program, Agent, "chat-wait"));
        Assert.Contains("Nothing yet", Say(program, Second, "chat-wait", new { seconds = 0 }));

        Say(program, Agent, "chat-answer", new { text = "I am on it." });
        await Program.Until(() => program.Text(answer) == "I am on it.");
        await Task.WhenAll(Task.Run(() => Build(program, Agent, "a")), Task.Run(() => Build(program, Agent, "b")));
        Build(program, Second, "elsewhere");
        Say(program, Agent, "chat-answer", new { text = "Two crates.", done = true });
        await program.Finished(answer);
        Build(program, Agent, "later");

        Assert.Equal(("I am on it.\n\nTwo crates.", null), (program.Text(answer), program.Failure(answer)));
        Assert.Equal(["level-edit", "level-edit"], program.Below<ToolCall>(answer).Select(call => call.Command));
        Assert.Equal(2, program.Below<LevelChange>(answer).Count);
        program.Do(() => program.Chats.Undo(answer));
        Assert.Equal(["door", "elsewhere", "later"], program.Names());

        // The next message knows what was before.
        program.Send("And now?", program.ChatOf(answer));
        Assert.Contains("Two crates.", Say(program, Agent, "chat-wait"));
    }

    [Fact]
    public async Task StopIsHeardWithTheNextCall_WhichDoesNothing()
    {
        var answer = await Taken("Build a town");
        _program.Do(() =>
        {
            _program.Chats.Stop(_program.World.Get<ChildOf>(answer)!.Value.Parent);
            return true;
        });
        await _program.Finished(answer);
        Assert.Equal("Stopped.", _program.Failure(answer));

        foreach (var name in new[] { "a", "b" })
        {
            var refused = _program.Command("level-edit", JsonDocument.Parse(AnswerTests.Box(name)).RootElement, Agent);
            Assert.Equal(CommandStatus.Failure, refused.Status);
            Assert.Contains("stopped", refused.Message);
        }

        Assert.Empty(_program.Names());
        Assert.Contains("stopped", Say(_program, Agent, "chat-wait"));
        Assert.Contains("Nothing yet", Say(_program, Agent, "chat-wait", new { seconds = 0 }));
        Build(_program, Agent, "free");
    }

    [Fact]
    public async Task AnAgentThatLeavesEndsItsAnswer_AndWithoutOneNothingWaits()
    {
        var answer = await Taken("Hello");
        _program.Gateway.Leave(Agent);
        await _program.Finished(answer);
        Assert.Contains("some-agent has gone", _program.Failure(answer));

        var state = _program.Chats.StateOf(Connected)!;
        Assert.False(state.IsReady);
        Assert.Equal("claude \"answer the chat in Fluint\"", state.Start);
        var alone = _program.Send("Anybody?", _program.Do(() => _program.Chats.Start(Connected)));
        await _program.Finished(alone);
        Assert.Contains("No agent is waiting", _program.Failure(alone));
    }

    [Fact]
    public async Task OnlyConnectedAgentsCanAnswer_AndOnlyWhatTheyWereAsked()
    {
        Assert.Equal(CommandStatus.Failure, _program.Command("chat-wait").Status);
        Assert.Equal(CommandStatus.Failure, _program.Command("chat-answer", new { text = "Hi" }, Agent).Status);
        Assert.Equal(CommandStatus.Failure, _program.Command("chat-send", new { text = "Hi" }, Agent).Status);

        var result = "";
        await _program.Ask("Hello", async (answer, _) => result = await answer.Run("chat-wait", "{}"));
        Assert.StartsWith(ChatWorld.FailedPrefix, result);
    }

    [Fact]
    public void AWaitingAgentIsChosenWhileClaudeHasNoKey_AndThePanelSaysWhoIsThere()
    {
        Assert.Equal("Claude", _program.Do(() => _program.Chats.AgentFor("Claude")));
        _program.Do(() => _program.Chats.Start(Connected));
        var seen = Look();
        Assert.Contains("No agent is waiting", seen.All);
        Assert.Contains(seen.Seen, control => control is { Id: "start", IsPersonOnly: true });

        Say(_program, Agent, "chat-wait", new { seconds = 0 });
        Assert.Equal(Connected, _program.Do(() => _program.Chats.AgentFor("Claude")));
        Assert.Equal("Fake", _program.Do(() => _program.Chats.AgentFor("Fake")));
        Assert.Contains("some-agent is waiting for a message.", Look().All);
    }

    private FakeUi Look()
    {
        var ui = new FakeUi();
        _program.Dispatcher.Invoke(() => _program.Packet.GetInstances<IEditorPanel>().Single(panel => panel.Id == "chat").Draw(ui));
        return ui;
    }

    private async Task<StableId> Taken(string text)
    {
        var wait = Task.Run(() => Say(_program, Agent, "chat-wait"));
        await Program.Until(() => _program.Chats.StateOf(Connected)!.IsReady);
        var answer = _program.Send(text, _program.Do(() => _program.Chats.Start(Connected)));
        Assert.Contains(text, await wait);
        return answer;
    }

    private static string Say(Program program, CommandCaller caller, string command, object? arguments = null)
    {
        var result = program.Command(command, arguments, caller);
        Assert.True(result.Status == CommandStatus.Success, result.Message);
        return result.Message;
    }

    private static void Build(Program program, CommandCaller caller, string name)
    {
        Say(program, caller, "level-edit", JsonDocument.Parse(AnswerTests.Box(name)).RootElement);
    }
}
