//
// WritingTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Chat;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Chat.Tests;

/// <summary>A call is seen while the agent still writes it, and is only a picture until it has come.</summary>
public sealed class WritingTests : IDisposable
{
    private const string Two = """{"label":"Two crates","operations":[{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1]},{"op":"create_box","name":"b","min":[2,0,0],"max":[3,1,1]}]}""";
    private static readonly string First = Two[..(Two.IndexOf("},", StringComparison.Ordinal) + 1)];
    private static readonly string Second = Two[First.Length..];

    private readonly Program _program = new();

    public void Dispose()
    {
        _program.Dispose();
    }

    private LevelPreview? Preview => _program.Do(() => _program.Level.Sessions.Select(session => session.Preview).SingleOrDefault(preview => preview != null));

    private string[] Shown()
    {
        return _program.Do(() => Preview is not { } preview ? []
            : preview.Changed.Select(id => (preview.Document.Registry.TryGetEntity(id, out var entity) ? preview.Document : _program.Level) is var level
                                           && level.Registry.TryGetEntity(id, out entity) ? level.NameOf(entity) : "?").Order().ToArray());
    }

    private Writing[] Written(StableId answer)
    {
        return [.. _program.Below<Writing>(answer)];
    }

    /// <summary>Goes on when the test says so, and the test when it has got there.</summary>
    private sealed class Turns
    {
        private readonly SemaphoreSlim _agent = new(0), _test = new(0);

        public async Task Agent()
        {
            _test.Release();
            await _agent.WaitAsync(Patient.Limit);
        }

        public Task Arrived()
        {
            return _test.WaitAsync(Patient.Limit);
        }

        public void Go()
        {
            _agent.Release();
        }
    }

    [Fact]
    public async Task EachOperationIsShownWhenItIsComplete_AndTheCallTakesItsPlaceInOneStep()
    {
        var turns = new Turns();
        _program.Script.Answer = async (answer, _) =>
        {
            var draft = answer.Draft("level-edit");
            await turns.Agent();
            draft.Write(First);
            await turns.Agent();
            draft.Write(Second);
            await turns.Agent();
            await answer.Run("level-edit", Two);
            await turns.Agent();
        };
        var id = _program.Send("Two crates");
        await turns.Arrived();
        await Program.Until(() => Written(id) is [{ Label: "", Count: 0 }]);
        Assert.Equal(("level-edit", ToolCallState.Running), _program.Below<ToolCall>(id).Select(call => (call.Command, call.State)).Single());
        Assert.Null(Preview);

        turns.Go();
        await turns.Arrived();
        await Program.Until(() => Shown() is ["a"]);
        Assert.Equal(new Writing("Two crates", 1), Written(id).Single());
        var agent = _program.Do(() => _program.Level.Sessions.Single(session => session.Kind == LevelUserKind.Agent));
        Assert.Equal(0.5f, agent.Work.Pointer!.Position.X);
        Assert.Empty(agent.Work.Changed);

        turns.Go();
        await turns.Arrived();
        await Program.Until(() => Shown() is ["a", "b"]);
        Assert.Equal(2.5f, agent.Work.Pointer!.Position.X);

        // Nothing of it is in the level, in anybody's history or in the file of the chat.
        Assert.Empty(_program.Names());
        Assert.False(_program.Level.IsModified);
        Assert.Empty(agent.History.Undo);

        // Whatever picture is made: it has the preview or the real thing, and never both or neither.
        var pictures = new List<(int, int)>();
        turns.Go();
        while (_program.Names().Count == 0)
        {
            pictures.Add(_program.Do(() => (_program.Level.Objects().Count, Shown().Length)));
        }

        await turns.Arrived();
        pictures.Add(_program.Do(() => (_program.Level.Objects().Count, Shown().Length)));
        Assert.All(pictures, picture => Assert.True(picture is (0, 2) or (2, 0), picture.ToString()));
        Assert.Null(Preview);
        turns.Go();
        await _program.Finished(id);

        Assert.Equal(["a", "b"], _program.Names());
        Assert.Single(agent.History.Undo);
        Assert.Equal((Two, ToolCallState.Done), _program.Below<ToolCall>(id).Select(call => (call.Input, call.State)).Single());
        Assert.Empty(Written(id));
        Assert.Single(_program.Below<LevelChange>(id));
    }

    [Theory]
    [InlineData("stopped")]
    [InlineData("given up")]
    [InlineData("over")]
    [InlineData("failed")]
    public async Task WhenTheCallDoesNotCome_NothingIsLeftOfIt(string how)
    {
        var turns = new Turns();
        _program.Script.Answer = async (answer, stop) =>
        {
            var draft = answer.Draft("level-edit");
            draft.Write(First);
            await turns.Agent();
            switch (how)
            {
                case "stopped":
                    await Task.Delay(-1, stop);
                    break;
                case "given up":
                    draft.Dispose();
                    draft.Write(Second);
                    await turns.Agent();
                    break;
                case "failed":
                    await answer.Run("level-edit", """{"operations":[{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1]},{"op":"nonsense"}]}""");
                    await turns.Agent();
                    break;
            }
        };
        var id = _program.Send("One crate");
        await turns.Arrived();
        await Program.Until(() => Shown() is ["a"]);
        if (how == "stopped")
        {
            _program.Do(() =>
            {
                _program.Chats.Stop(_program.World.Get<ChildOf>(id)!.Value.Parent);
                return true;
            });
        }
        else
        {
            turns.Go();
            if (how != "over")
            {
                await turns.Arrived(); // In the middle of the answer, not only at its end.
                await Program.Until(() => Preview == null);
                turns.Go();
            }
        }

        await _program.Finished(id);
        Assert.Null(Preview);
        Assert.Empty(_program.Names());
        Assert.Empty(Written(id));
        Assert.Equal(how == "failed" ? 1 : 0, _program.Below<ToolCall>(id).Count);
    }

    [Fact]
    public async Task OfSeveralAtOnce_EachGivesWayToItsOwnCall()
    {
        static string Box(string name, int x)
        {
            return $$"""{"operations":[{"op":"create_box","name":"{{name}}","min":[{{x}},0,0],"max":[{{x + 1}},1,1]}]}""";
        }

        var turns = new Turns();
        _program.Script.Answer = async (answer, _) =>
        {
            answer.Draft("level-edit").Write(Box("a", 0));
            answer.Draft("level-edit").Write(Box("b", 2));
            await turns.Agent();
            await answer.Run("level-edit", Box("b", 2).Replace(":", ": ")); // Whoever passes it on writes it in their own way.
            await turns.Agent();
            await answer.Run("level-edit", Box("a", 0));
        };
        var id = _program.Send("Two crates");
        await turns.Arrived();
        await Program.Until(() => Shown() is ["a", "b"]);
        turns.Go();
        await turns.Arrived();
        Assert.Equal(["b"], _program.Names());
        Assert.Equal(["a"], Shown());
        turns.Go();
        await _program.Finished(id);
        Assert.Equal(["a", "b"], _program.Names());
        Assert.Null(Preview);
    }

    [Fact]
    public async Task WhatCannotBeTriedOutIsLeftOut_AndNoFileIsWritten()
    {
        const string call = """
                            {"operations":[
                              {"op":"create_box","name":"door","min":[0,0,0],"max":[1,2,0.1]},
                              {"op":"nonsense"},
                              {"op":"translate","objects":["nothing"],"by":[1,0,0]},
                              {"op":"make_prefab","objects":["door"],"prefab":"door"},
                              {"op":"create_box","name":"step","min":[0,0,1],"max":[1,0.2,2]}]}
                            """;
        var turns = new Turns();
        _program.Script.Answer = async (answer, _) =>
        {
            answer.Draft("level-edit").Write(call);
            await turns.Agent();
        };
        var id = _program.Send("A door");
        await turns.Arrived();
        await Program.Until(() => Shown() is ["door", "step"]);
        Assert.Equal(5, Written(id).Single().Count);
        Assert.Null(_program.Files.Find("prefabs/door.prefab"));
        turns.Go();
        await _program.Finished(id);
    }

    [Fact]
    public async Task WhatIsChangedAndDeletedIsKnownToo()
    {
        _program.Edit("""[{"op":"create_box","name":"old","min":[0,0,0],"max":[1,1,1]},{"op":"create_box","name":"other","min":[4,0,0],"max":[5,1,1]},{"op":"create_box","name":"rest","min":[8,0,0],"max":[9,1,1]}]""");
        var turns = new Turns();
        _program.Script.Answer = async (answer, _) =>
        {
            answer.Draft("level-edit").Write("""{"operations":[{"op":"delete","objects":["old"]},{"op":"translate","objects":["other"],"by":[0,3,0]}""");
            await turns.Agent();
        };
        var id = _program.Send("Tidy up");
        await turns.Arrived();
        await Program.Until(() => Shown() is ["old", "other"]);
        Assert.Equal(["old", "other", "rest"], _program.Names());
        turns.Go();
        await _program.Finished(id);
    }

    [Fact]
    public async Task ItIsNotInTheFileOfTheChat()
    {
        var turns = new Turns();
        _program.Script.Answer = async (answer, _) =>
        {
            answer.Write("Look.");
            answer.Draft("level-edit").Write(First);
            await turns.Agent();
        };
        var id = _program.Send("One crate");
        await turns.Arrived();
        string Saved()
        {
            var path = _program.Do(() => _program.World.Get<ChatFile>(_program.World.Get<ChildOf>(id)!.Value.Parent)?.Path);
            return path != null && File.Exists(path = Path.Combine(_program.Folder, path)) ? File.ReadAllText(path) : ""; // It has its name before it is written.
        }

        await Program.Until(() => Saved().Contains("Look."));
        Assert.DoesNotContain("level-edit", Saved());
        turns.Go();
        await _program.Finished(id);
        Assert.DoesNotContain("level-edit", Saved());
    }

    [Fact]
    public async Task WithoutAWindowThereIsNobodyToShowItTo_AndTheCallWorks()
    {
        using var program = new Program(false);
        var id = await program.Ask("Two crates", async (answer, _) =>
        {
            var draft = answer.Draft("level-edit");
            foreach (var character in Two)
            {
                draft.Write(character.ToString());
            }

            await answer.Run("level-edit", Two);
        });
        Assert.Null(program.Failure(id));
        Assert.Equal(["a", "b"], program.Names());
        Assert.Single(program.Below<ToolCall>(id));
        Assert.All(program.Level.Sessions, session => Assert.Null(session.Preview));
    }
}
