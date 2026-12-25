//
// AnswerTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Chat.Tests;

/// <summary>What happens between a message and the end of its answer.</summary>
public sealed class AnswerTests : IDisposable
{
    private readonly Program _program = new();

    public void Dispose()
    {
        _program.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAgentAnswersAndBuilds(bool hasWindow)
    {
        using var program = new Program(hasWindow);
        var answer = await program.Ask("Make a crate", async (answer, _) =>
        {
            Assert.Equal("Make a crate", answer.Question);
            Assert.Equal("small", answer.Model);
            Assert.Empty(answer.Before);
            Assert.Contains(answer.Commands, command => command.Descriptor.Name == "level-edit");
            answer.Write("I will ");
            var result = await answer.Run("level-edit", Box("crate"));
            Assert.Contains("crate", result);
            answer.Write("make one.");
            answer.Spent(0.01m);
            answer.Spent(0.02m);
        });

        Assert.Null(program.Failure(answer));
        Assert.Equal("I will make one.", program.Text(answer));
        Assert.Equal(["crate"], program.Names());
        Assert.Equal(0.03m, program.Do(() => program.World.Get<Cost>(answer))!.Value.Dollars);
        var call = Assert.Single(program.Below<ToolCall>(answer));
        Assert.Equal(("level-edit", ToolCallState.Done), (call.Command, call.State));
        var change = Assert.Single(program.Below<LevelChange>(answer));
        Assert.Equal(program.Do(() => program.Level.IdOf(program.Level.Objects()[0])), Assert.Single(change.Objects));

        var chat = program.ChatOf(answer);
        Assert.Equal("Ann", program.Do(() => program.World.PlayerOf(chat)));
        Assert.Equal("Make a crate", program.Do(() => program.World.Get<Agent>(chat))!.Value.Title);
        Assert.Equal(1, program.Do(() => program.Level.Registry.EntityCount)); // Nothing of the chat is in the level.
    }

    [Fact]
    public async Task TheNextAnswerKnowsTheEarlierMessages()
    {
        var first = await _program.Ask("One", async (answer, _) =>
        {
            answer.Write("1");
            await answer.Run("level-edit", Box("a"));
        });
        IReadOnlyList<ChatTurn> before = [];
        await _program.Ask("Two", (answer, _) =>
        {
            before = answer.Before;
            return Task.CompletedTask;
        }, _program.ChatOf(first));

        Assert.Equal([("Ann", false, "One"), ("Fake", true, "1")], before.Select(turn => (turn.Author.Name, turn.Author.IsAgent, turn.Text)));
        Assert.Equal("level-edit", Assert.Single(before[1].Calls).Command);
    }

    [Fact]
    public async Task StopInTheMiddleEndsOnlyThatAnswer()
    {
        _program.Script.Answer = async (answer, stop) =>
        {
            answer.Write("so far");
            await Task.Delay(Timeout.Infinite, stop);
        };
        var (stopped, other) = (_program.Send("a"), _program.Send("b"));
        await Program.Until(() => _program.Text(stopped) == "so far" && _program.Text(other) == "so far");

        // Whoever sets the component stops the answer; Stop does nothing else.
        _program.Do(() =>
        {
            _program.World.Registry.TryGetEntity(_program.World.Get<ChildOf>(stopped)!.Value.Parent, out var chat);
            _program.World.Registry.Set(chat, new StopRequested());
            return true;
        });
        await _program.Finished(stopped);

        Assert.Equal(("so far", "Stopped."), (_program.Text(stopped), _program.Failure(stopped)));
        Assert.False(_program.Do(() => _program.World.Has<StopRequested>(_program.World.Get<ChildOf>(stopped)!.Value.Parent)));
        Assert.True(_program.Do(() => _program.World.Has<Answering>(other)));

        // The chat goes on.
        var next = await _program.Ask("again", (answer, _) =>
        {
            answer.Write("yes");
            return Task.CompletedTask;
        }, _program.ChatOf(stopped));
        Assert.Equal(("yes", null), (_program.Text(next), _program.Failure(next)));

        _program.Do(() =>
        {
            _program.Chats.Stop(_program.World.Get<ChildOf>(other)!.Value.Parent);
            return true;
        });
        await _program.Finished(other);
    }

    [Fact]
    public async Task AModuleThatThrowsSaysWhyAndKeepsItsText()
    {
        var plain = await _program.Ask("a", (answer, _) =>
        {
            answer.Write("half");
            throw new InvalidOperationException("no luck");
        });
        Assert.Equal(("half", "Fake failed: no luck"), (_program.Text(plain), _program.Failure(plain)));

        var known = await _program.Ask("b", (_, _) => throw new ChatException("There is no key yet."));
        Assert.Equal("There is no key yet.", _program.Failure(known));

        var nothing = await _program.Ask("c", (_, _) => null!);
        Assert.NotNull(_program.Failure(nothing));
    }

    [Fact]
    public async Task AModuleThatHangsAndWritesAfterStopIsLeftBehind()
    {
        var mayGoOn = new ManualResetEventSlim();
        var after = new TaskCompletionSource<Exception?>();
        _program.Script.Answer = async (answer, _) =>
        {
            answer.Write("before");
            mayGoOn.Wait(); // Does not look at stop, and blocks its thread as well.
            answer.Write(" after");
            answer.Spent(5);
            after.SetResult(await Record.ExceptionAsync(() => answer.Run("level-edit", Box("late"))));
        };
        var id = _program.Send("a");
        await Program.Until(() => _program.Text(id) == "before");
        _program.Do(() =>
        {
            _program.Chats.Stop(_program.World.Get<ChildOf>(id)!.Value.Parent);
            return true;
        });
        await _program.Finished(id);
        Assert.Equal("Stopped.", _program.Failure(id));

        mayGoOn.Set();
        Assert.IsAssignableFrom<OperationCanceledException>(await after.Task);
        _program.Do(() => true); // Whatever it has left for the main thread is done by now.
        Assert.Equal("before", _program.Text(id));
        Assert.Empty(_program.Names());
        Assert.Empty(_program.Below<ToolCall>(id));
        Assert.Null(_program.Do(() => _program.World.Get<Cost>(id)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoAnswersAtTheSameTimeDoNotMixUp(bool hasWindow)
    {
        using var program = new Program(hasWindow);
        var both = new Barrier(2);
        program.Script.Answer = async (answer, _) =>
        {
            both.SignalAndWait(Patient.Limit);
            for (var i = 0; i < 20; i++)
            {
                answer.Write(answer.Question);
                await answer.Run("level-edit", Box($"{answer.Question}{i}"));
            }
        };
        var (a, b) = (program.Send("a"), program.Send("b"));
        await program.Finished(a);
        await program.Finished(b);

        Assert.Equal((new string('a', 20), new string('b', 20)), (program.Text(a), program.Text(b)));
        Assert.Equal(40, program.Names().Count);
        Assert.Equal(20, program.Below<LevelChange>(a).Count);
        program.Do(() => program.Chats.Undo(a));
        Assert.Equal(20, program.Names().Count);
        Assert.All(program.Names(), name => Assert.StartsWith("b", name));
    }

    [Fact]
    public void OnlyOneAnswerPerChatAtATime()
    {
        _program.Script.Answer = (_, stop) => Task.Delay(Timeout.Infinite, stop);
        var first = _program.Send("a");
        var chat = _program.ChatOf(first);
        Assert.Equal("still_answering", Assert.Throws<LevelEditException>(() => _program.Send("b", chat)).Code);
        Assert.Equal("still_answering", Assert.Throws<LevelEditException>(() => _program.Do(() => _program.Chats.Undo(first))).Code);
    }

    [Fact]
    public async Task UndoTakesBackExactlyThisMessage()
    {
        _program.Edit("""{"op":"create_box","name":"mine","min":[5,0,0],"max":[6,1,1]}""");
        var first = await _program.Ask("a", async (answer, _) =>
        {
            await answer.Run("level-edit", Box("one"));
            await answer.Run("level-edit", Box("two"));
        });
        var second = await _program.Ask("b", (answer, _) => answer.Run("level-edit", Box("three")), _program.ChatOf(first));
        _program.Edit("""{"op":"create_box","name":"later","min":[7,0,0],"max":[8,1,1]}""");

        Assert.Empty(_program.Do(() => _program.Chats.Undo(first)));
        Assert.Equal(["later", "mine", "three"], _program.Names());
        Assert.All(_program.Below<LevelChange>(first), change => Assert.True(change.IsUndone));
        Assert.Equal("nothing_to_undo", Assert.Throws<LevelEditException>(() => _program.Do(() => _program.Chats.Undo(first))).Code);

        // One card of the other message.
        var card = _program.Do(() => _program.World.ChildrenOf(second).Single(id => _program.World.Has<LevelChange>(id)));
        _program.Do(() => _program.Chats.Undo(card));
        Assert.Equal(["later", "mine"], _program.Names());
    }

    [Fact]
    public async Task UndoLeavesWhatThePersonChangedSince()
    {
        _program.Edit("""{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1]}""");
        _program.Edit("""{"op":"create_box","name":"b","min":[3,0,0],"max":[4,1,1]}""");
        var answer = await _program.Ask("Move both", (answer, _) => answer.Run("level-edit", Operations("""{"op":"translate","objects":["a","b"],"by":[0,2,0]}""")));
        Assert.Equal(2f, Bottom("a"));
        _program.Edit("""{"op":"translate","objects":["a"],"by":[0,3,0]}""");

        var note = Assert.Single(_program.Do(() => _program.Chats.Undo(answer)));

        Assert.Equal((5f, 0f), (Bottom("a"), Bottom("b")));
        Assert.Contains("a: Ann changed it since.", note);

        float Bottom(string name)
        {
            return _program.Do(() => _program.Level.BoundsOf(_program.Level.FindByName(name)[0])!.Value.Min.Y);
        }
    }

    [Fact]
    public async Task WhatTheAgentTakesBackItselfIsNotThereAnyMore()
    {
        var answer = await _program.Ask("a", async (answer, _) =>
        {
            await answer.Run("level-edit", Box("a"));
            Assert.DoesNotContain("Failed", await answer.Run("level-history", """{"do":"undo"}"""));
        });
        Assert.True(Assert.Single(_program.Below<LevelChange>(answer)).IsUndone);
        Assert.Empty(_program.Names());
    }

    [Fact]
    public async Task AgentsGetTheSameRightsAsOverMcp()
    {
        var results = new List<string>();
        var answer = await _program.Ask("a", async (answer, _) =>
        {
            results.Add(await answer.Run("level-export", """{"path":"x","format":"gltf"}""")); // Dangerous, if it exists here.
            results.Add(await answer.Run("no-such-command", ""));
            results.Add(await answer.Run("level-edit", "{ not json"));
            results.Add(await answer.Run("level-edit", "{}"));
        });
        Assert.Null(_program.Failure(answer));
        Assert.All(results.Skip(1), result => Assert.StartsWith(ChatWorld.FailedPrefix, result));
        Assert.All(_program.Below<ToolCall>(answer).Skip(1), call => Assert.Equal(ToolCallState.Failed, call.State));

        var offered = _program.Script.Answers.First().Commands.Select(command => command.Descriptor.Name);
        Assert.Equal(_program.Gateway.List(CommandCaller.Agent("mcp", "1")).Select(command => command.Descriptor.Name), offered);
    }

    [Fact]
    public async Task AGuestWhoMayOnlyLookHasAnAgentThatMayOnlyLook()
    {
        _program.Do(() =>
        {
            var sharing = new LevelSharing(LevelSharingState.Joined, 2);
            sharing.SetPeople([
                new LevelPerson { Number = 1, Name = "Hana", Color = "#ffffff", Access = LevelAccess.Build },
                new LevelPerson { Number = 2, Name = "Ann", Color = "#ffffff", Access = LevelAccess.Look, AgentAccess = LevelAccess.Build }
            ], false);
            _program.Level.Sharing = sharing;
            return true;
        });
        var (edit, look) = ("", "");
        var answer = await _program.Ask("a", async (answer, _) =>
        {
            edit = await answer.Run("level-edit", Box("a"));
            look = await answer.Run("level-describe", "");
        });
        Assert.StartsWith(ChatWorld.FailedPrefix, edit);
        Assert.Contains("look", edit);
        Assert.DoesNotContain(ChatWorld.FailedPrefix, look);
        Assert.Empty(_program.Names());
        Assert.Empty(_program.Below<LevelChange>(answer));
    }

    [Fact]
    public async Task AnAgentCannotUseTheChatItself()
    {
        var problems = new List<string>();
        var chat = _program.Do(() => _program.Chats.Start("Fake"));
        await _program.Ask("a", (answer, _) =>
        {
            // As if a command of the agent called it.
            var context = new CommandContext(CommandCaller.Agent("Fake", "1"), (_, _) => CommandResult.Success, (_, _) => CommandResult.Success);
            using (CommandContext.Enter(context))
            {
                foreach (var attempt in new Action[]
                         {
                             () => _program.Chats.Send(chat, "go on"), () => _program.Chats.Start(), () => _program.Chats.Stop(chat),
                             () => _program.Chats.Choose(chat, "Other"), () => _program.Chats.Undo(chat)
                         })
                {
                    problems.Add(Assert.Throws<LevelEditException>(attempt).Code);
                }
            }

            return Task.CompletedTask;
        });
        Assert.Equal(Enumerable.Repeat("person_only", 5), problems);
    }

    [Fact]
    public async Task TheAgentAndTheModelCanBeChosen()
    {
        var chat = _program.Do(() => _program.Chats.Start("fake", "large"));
        Assert.Equal("large", _program.Do(() => _program.World.Get<Model>(chat))!.Value.Name);
        _program.Do(() =>
        {
            _program.Chats.Choose(chat, "Other");
            return true;
        });
        var answer = await _program.Ask("Who?", chat: chat);
        Assert.Equal("I am the other one.", _program.Text(answer));
        Assert.Contains("Fake", Assert.Throws<LevelEditException>(() => _program.Do(() => _program.Chats.Start("nobody"))).Hint);
    }

    internal static string Box(string name)
    {
        return Operations($$"""{"op":"create_box","name":"{{name}}","min":[0,0,0],"max":[1,1,1]}""");
    }

    internal static string Operations(string json)
    {
        return System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { ["operations"] = System.Text.Json.JsonDocument.Parse($"[{json}]").RootElement });
    }
}
