//
// FileTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Chat;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Xunit;

namespace Fluint.Chat.Tests;

/// <summary>The chats in the project folder.</summary>
public sealed class FileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-chat-files-").FullName;

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }

    [Fact]
    public async Task AChatIsTheSameAfterARestart()
    {
        string before;
        StableId id;
        using (var program = new Program(folder: _folder))
        {
            program.Edit("""{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1]}""");
            var selected = program.Do(() => program.Level.IdOf(program.Level.Objects()[0]));
            program.Script.Answer = async (answer, _) =>
            {
                answer.Write("First line.\n\n| Third, with \"quotes\", <<<<<<< and ünï — العربية 🙂\n");
                await answer.Run("level-edit", AnswerTests.Box("b"));
                answer.Spent(0.0123m);
            };
            id = program.Send("Make it\ntaller: ../../etc?", null, selected);
            await program.Finished(id);
            before = Describe(program);
        }

        var file = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "chats")));
        Assert.StartsWith("make-it-", Path.GetFileName(file));
        var lines = await File.ReadAllLinesAsync(file);
        Assert.Contains("| Make it", lines);
        Assert.Contains("| taller: ../../etc?", lines);
        Assert.Contains("| | Third, with \"quotes\", <<<<<<< and ünï — العربية 🙂", lines);

        using var next = new Program(folder: _folder);
        next.Do(() =>
        {
            next.Chats.Refresh();
            return true;
        });
        Assert.Equal(before, Describe(next));
        Assert.Contains("Fluint was closed", Assert.Throws<LevelEditException>(() => next.Do(() => next.Chats.Undo(id))).Message);

        // Going on changes only the end of the file.
        await next.Ask("And now?", (answer, _) =>
        {
            answer.Write("Now this.");
            return Task.CompletedTask;
        }, next.ChatOf(id));
        next.Close();
        Assert.Equal(lines, (await File.ReadAllLinesAsync(file)).Take(lines.Length));
    }

    [Fact]
    public async Task WhereThePersonLookedGoesAlong_AndIsKept()
    {
        LookingAt? seen;
        StableId id;
        using (var program = new Program(folder: _folder))
        {
            // Without a window there is no view, and nothing is made up.
            await program.Ask("Before");
            Assert.True(program.Script.Answers.TryDequeue(out var none));
            Assert.Null(none.LookingAt);

            program.Do(() => program.Workspace.Map.IsOpen = true);
            id = await program.Ask("Build it here");
            Assert.True(program.Script.Answers.TryDequeue(out var answer));
            seen = answer.LookingAt;
            Assert.NotNull(seen);
            Assert.StartsWith("Looking at a new level in the ", seen.ToString());
            Assert.Contains("Looking at a new level", JsonSerializer.Serialize(program.Command("chat-read", new { chat = program.ChatOf(id).ToString() }).Data));
        }

        using var next = new Program(folder: _folder);
        next.Do(() =>
        {
            next.Chats.Refresh();
            return true;
        });
        await next.Ask("And now?", chat: next.ChatOf(id));
        Assert.True(next.Script.Answers.TryDequeue(out var later));
        Assert.Contains(later.Before, turn => turn.LookingAt == seen);
        Assert.Null(later.LookingAt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosingInTheMiddleOfAnAnswerKeepsWhatThereIs(bool hangs)
    {
        StableId id;
        var end = new TaskCompletionSource();
        using (var program = new Program(folder: _folder))
        {
            program.Script.Answer = async (answer, stop) =>
            {
                answer.Write("so far");
                await (hangs ? end.Task : Task.Delay(Timeout.Infinite, stop));
            };
            id = program.Send("a");
            await Program.Until(() => program.Text(id) == "so far");
        }

        end.SetResult();
        using var next = new Program(folder: _folder);
        Refresh(next);
        Assert.Equal(("so far", "Fluint was closed before the answer was finished."), (next.Text(id), next.Failure(id)));
        Assert.False(next.Do(() => next.World.Has<Answering>(id)));
    }

    [Fact]
    public async Task AHalfWrittenAnswerSurvivesACrash()
    {
        using var program = new Program(folder: _folder);
        program.Script.Answer = async (answer, stop) =>
        {
            answer.Write("one ");
            await answer.Run("level-edit", AnswerTests.Box("b"));
            answer.Write("two");
            await Task.Delay(Timeout.Infinite, stop);
        };
        var id = program.Send("a");
        var file = "";
        await Program.Until(() => program.ChatFiles().Length > 0 && (file = File.ReadAllText(program.ChatFiles()[0])).Contains("two"));
        Assert.DoesNotContain("{\"done\"", file);

        // A crash: nothing is closed, and the next program finds what was on the disk.
        var copy = Directory.CreateDirectory(Path.Combine(_folder, "after")).FullName;
        Directory.CreateDirectory(Path.Combine(copy, "chats"));
        await File.WriteAllTextAsync(Path.Combine(copy, "chats", "a.chat"), file);
        using var next = new Program(folder: copy);
        Refresh(next);
        Assert.Equal(("one two", "Fluint was closed before the answer was finished."), (next.Text(id), next.Failure(id)));
        Assert.Single(next.Below<ToolCall>(id));
        Assert.Single(next.Below<LevelChange>(id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a chat")]
    [InlineData("{\"fluint_chat\":99,\"id\":\"1-1\"}")]
    [InlineData("{\"fluint_chat\":1,\"id\":\"1-1\",\"player\":\"Ann\",\"agent\":\"Fake\",\"title\":\"x\"}\n| text without a message")]
    [InlineData("{\"fluint_chat\":1,\"id\":\"1-1\",\"player\":\"Ann\",\"agent\":\"Fake\",\"title\":\"x\"}\n{\"message\":\"1-1\",\"player\":\"Ann\"}")]
    [InlineData("{\"fluint_chat\":1,\"id\":\"1-1\",\"player\":\"Ann\",\"agent\":\"Fake\",\"title\":\"x\"}\n{\"message\":\"1-2\",\"pla")]
    [InlineData("{\"fluint_chat\":1,\"id\":\"1-1\",\"player\":\"Ann\",\"agent\":\"Fake\",\"title\":\"x\"}\n<<<<<<< HEAD\n{\"message\":\"1-2\",\"player\":\"Ann\"}")]
    [InlineData("{\"fluint_chat\":1,\"id\":5}")]
    [InlineData("[]")]
    public async Task ADamagedFileIsShownAndNeverOverwritten(string content)
    {
        Directory.CreateDirectory(Path.Combine(_folder, "chats"));
        var path = Path.Combine(_folder, "chats", "bad.chat");
        await File.WriteAllTextAsync(path, content);
        using var program = new Program(folder: _folder);
        Refresh(program);

        var bad = Assert.Single(program.Do(() => program.World.Agents()));
        Assert.Contains("chats/bad.chat", program.Failure(bad));
        Assert.Equal("damaged_file", Assert.Throws<LevelEditException>(() => program.Send("hello", bad)).Code);
        await program.Ask("The others still work");
        program.Close();
        Assert.Equal(content, await File.ReadAllTextAsync(path));
        Assert.Equal(2, program.ChatFiles().Length);
    }

    [Fact]
    public async Task WhatOthersChangeInTheFilesArrives()
    {
        using var program = new Program(folder: _folder);
        var id = await program.Ask("a");
        var text = await program.Saved();
        await Program.Until(() => File.ReadAllText(program.ChatFiles()[0]).Contains("\"done\""));
        text = await program.Saved();

        // Somebody else's chat comes with Git. Everyone sees it, but it is not this person's to continue.
        await File.WriteAllTextAsync(Path.Combine(_folder, "chats", "bob.chat"), text.Replace("Ann", "Bob").Replace(id.Peer.ToString("x"), "abc"));
        await Program.Until(() => program.Do(() =>
        {
            program.Chats.Refresh();
            return program.World.Agents().Count == 2;
        }));
        var theirs = program.Do(() => program.World.Agents().Single(chat => program.World.PlayerOf(chat) == "Bob"));
        Assert.Equal("not_yours", Assert.Throws<LevelEditException>(() => program.Send("hello", theirs)).Code);

        File.Delete(Path.Combine(_folder, "chats", "bob.chat"));
        await Program.Until(() => program.Do(() =>
        {
            program.Chats.Refresh();
            return program.World.Agents().Count == 1;
        }));
        Assert.Equal("Hello.", program.Text(id));
    }

    [Fact]
    public async Task AReplacedChatModuleGoesOnWithEverything()
    {
        using var program = new Program(false, _folder);
        var id = await program.Ask("a", (answer, _) => answer.Run("level-edit", AnswerTests.Box("b")));
        program.Close();

        // The same workspace, and all modules new.
        using var modules = program.Restart();
        modules.GetSingleton<IChats>().Refresh();
        Assert.Empty(modules.GetSingleton<IChats>().Undo(id));
        Assert.Empty(program.Level.Objects());
    }

    private static void Refresh(Program program)
    {
        program.Do(() =>
        {
            program.Chats.Refresh();
            return true;
        });
    }

    private static string Describe(Program program)
    {
        return program.Do(() =>
        {
            var world = program.World;
            return string.Join('\n', world.Agents().Select(chat => Of(chat, "")));

            string Of(StableId id, string indent)
            {
                world.Registry.TryGetEntity(id, out var entity);
                var components = world.Registry.GetComponents(entity).Where(component => component.Value is not (ChatFile or ChildOf))
                    .Select(component => component.Value is LevelChange change ? $"{change.Label} {change.Level} {change.IsUndone} {string.Join(',', change.Objects)}"
                        : component.Value is Attached attached ? string.Join(',', attached.Objects) : component.Value.ToString()).Order(StringComparer.Ordinal);
                return string.Join('\n', world.ChildrenOf(id).Select(child => Of(child, indent + "  ")).Prepend($"{indent}{id} {string.Join(" / ", components)}"));
            }
        });
    }
}
