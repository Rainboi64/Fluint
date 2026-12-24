//
// CommandTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Chat.Tests;

public sealed class CommandTests : IDisposable
{
    private static readonly string[] PersonOnly = ["chat-send", "chat-stop", "chat-use", "chat-undo"];

    private readonly Program _program = new();

    public void Dispose()
    {
        _program.Dispose();
    }

    [Fact]
    public async Task APersonChatsFromTheConsole()
    {
        _program.Edit("""{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1]}""");
        _program.Do(() => _program.Person.Selection = LevelSelection.Of(_program.Level.IdOf(_program.Level.Objects()[0])));
        _program.Script.Answer = async (answer, _) =>
        {
            answer.Write("Done.");
            answer.Spent(0.05m);
            await answer.Run("level-edit", AnswerTests.Box("b"));
        };
        Assert.Contains("(small, large)", Ok("chat-list").Message);
        Assert.Contains("large", Ok("chat-use", new { agent = "Fake", model = "large" }).Message);
        Assert.Contains("with 1 selected object", Ok("chat-send", new { text = "Copy it" }).Message);
        await Program.Until(() => !Ok("chat-read").Message.Contains("still answering"));

        var read = Data(Ok("chat-read")).GetProperty("messages");
        Assert.Equal(1, read[0].GetProperty("attached").GetArrayLength());
        Assert.Equal("Done.", read[1].GetProperty("text").GetString());
        Assert.Equal("large", _program.Script.Answers.First().Model);
        Assert.Equal(_program.Do(() => _program.Person.Selection.Objects), _program.Script.Answers.First().Attached);
        Assert.Contains("Copy it", Ok("chat-list").Message);
        Assert.Contains("$0.05", Ok("chat-list").Message);

        Assert.Equal("Taken back.", Ok("chat-undo").Message);
        Assert.Equal(["a"], _program.Names());
        Assert.Equal("nothing_to_undo", Fails("chat-undo"));

        // The next one goes into the same chat, unless a new one is asked for.
        Ok("chat-send", new { text = "Again", without_selection = true });
        await Program.Until(() => _program.Script.Answers.Count == 2);
        Assert.Equal(2, _program.Script.Answers.Last().Before.Count);
        Assert.Empty(_program.Script.Answers.Last().Attached);
        Ok("chat-send", new { text = "Something else", @new = true });
        await Program.Until(() => _program.Script.Answers.Count == 3);
        Assert.Empty(_program.Script.Answers.Last().Before);
        Assert.Equal("unknown_chat", Fails("chat-read", new { chat = "nothing like this" }));
        Assert.Equal(2, Data(Ok("chat-list")).GetProperty("chats").GetArrayLength());
    }

    [Fact]
    public async Task StopWorksFromTheConsole()
    {
        _program.Script.Answer = (_, stop) => Task.Delay(Timeout.Infinite, stop);
        Ok("chat-use", new { agent = "Fake" });
        Ok("chat-send", new { text = "Wait" });
        Assert.Equal("Stopping.", Ok("chat-stop").Message);
        await Program.Until(() => Ok("chat-read").Message.Contains("Stopped."));
        Assert.Equal("It is not answering.", Ok("chat-stop").Message);
    }

    [Fact]
    public async Task AnAgentCanReadButNotStartAnswersOrStopOthers()
    {
        await _program.Ask("Hello");
        var agent = CommandCaller.Agent("claude-code", "1");
        var offered = _program.Gateway.List(agent).Select(command => command.Descriptor.Name).ToList();
        Assert.Contains("chat-list", offered);
        Assert.Contains("chat-read", offered);
        Assert.DoesNotContain(offered, PersonOnly.Contains);
        foreach (var name in PersonOnly)
        {
            Assert.Contains("not available", _program.Command(name, new { }, agent).Message);
        }
    }

    [Fact]
    public async Task AnAllowedCommandStillRefusesAgents()
    {
        // Somebody put the commands on the list of allowed ones. The chat itself still says no, also to its own agent.
        using var program = new Program(services: services => services.AddInstance<ICommandAccessPolicy>(new Everything()));
        var answers = new List<string>();
        await program.Ask("Hello", async (answer, _) =>
        {
            answers.Add(await answer.Run("chat-send", """{"text":"Go on","new":true}"""));
            answers.Add(await answer.Run("chat-send", """{"text":"Go on"}"""));
            answers.Add(await answer.Run("chat-use", """{"agent":"Other"}"""));
            answers.Add(await answer.Run("chat-stop", ""));
            answers.Add(await answer.Run("chat-undo", ""));
        });
        Assert.Equal(5, answers.Count);
        Assert.All(answers, answer => Assert.StartsWith(ChatWorld.FailedPrefix, answer));
        Assert.All(answers.Take(4), answer => Assert.Contains("Only the person", answer));
        Assert.Single(program.Script.Answers);
        Assert.Single(program.Do(() => program.World.Agents()));
    }

    private CommandResult Ok(string name, object? arguments = null)
    {
        var result = _program.Command(name, arguments);
        Assert.True(result.Status == CommandStatus.Success, result.Message);
        return result;
    }

    private string? Fails(string name, object? arguments = null)
    {
        var result = _program.Command(name, arguments);
        Assert.Equal(CommandStatus.Failure, result.Status);
        return Data(result).GetProperty("error").GetProperty("code").GetString();
    }

    private static JsonElement Data(CommandResult result)
    {
        return Assert.IsType<JsonElement>(result.Data);
    }

    private sealed class Everything : ICommandAccessPolicy
    {
        public bool IsAllowed(CommandCaller caller, CommandDescriptor command)
        {
            return true;
        }
    }
}
