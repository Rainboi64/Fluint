//
// ClaudeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.Configuration;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Secrets;
using Xunit;

namespace Fluint.Chat.Tests;

public sealed class ClaudeTests : IDisposable
{
    // Not a key of anybody. It only has to be found again if it leaks.
    private const string Key = "test-key-that-must-not-leak-4711";

    private readonly Settings _settings = new();
    private readonly KeyStore _store = new();
    private readonly FakeClaude _server = new();
    private readonly Program _program;

    public ClaudeTests()
    {
        // What the SDK would take by itself. Fluint must not.
        Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "key-from-the-environment");
        Environment.SetEnvironmentVariable("ANTHROPIC_AUTH_TOKEN", "token-from-the-environment");
        Environment.SetEnvironmentVariable("ANTHROPIC_BASE_URL", "http://127.0.0.1:9");
        _settings.Claude.Address = _server.Address;
        _store.Write("claude.api-key", Key);
        _program = new Program(services: services =>
        {
            services.AddInstance<ISecrets>(new Secrets.Secrets(_store, null));
            services.AddInstance<IConfigurationManager>(_settings);
        });
    }

    public void Dispose()
    {
        _program.Dispose();
        _server.Dispose();
    }

    [Fact]
    public async Task TheTextArrivesWhileItIsWritten_AndTheCostIsWhatTheApiReports()
    {
        var goOn = new TaskCompletionSource();
        _server.Then(async reply =>
        {
            await reply.Begin(1000, 2000, 10_000);
            await reply.Thought("signed");
            await reply.Text("Hel");
            await goOn.Task;
            await reply.Text("lo.");
            await reply.End(output: 500);
        });
        var answer = Send("Hello");
        await Program.Until(() => _program.Text(answer) == "Hel");
        goOn.SetResult();
        await _program.Finished(answer);

        Assert.Null(_program.Failure(answer));
        Assert.Equal("Hel\n\nlo.", _program.Text(answer));
        // 1000 × $4 + 2000 × $5 + 10000 × $0.20 + 500 × $20, for a million each.
        Assert.Equal(0.026m, _program.Do(() => _program.World.Get<Cost>(answer)?.Dollars));

        var (headers, body) = Assert.Single(_server.Requests);
        Assert.Contains(Key, headers);
        Assert.DoesNotContain("from-the-environment", headers);
        Assert.Equal("claude-opus-5-6", (string?)body["model"]);
        Assert.True((bool?)body["stream"]);
        Assert.DoesNotContain(Key, body.ToJsonString());
    }

    [Fact]
    public async Task ToolsAreCommands_AndTheThoughtsGoBackAsTheyCame()
    {
        _server.Then(async reply =>
        {
            await reply.Begin();
            await reply.Thought("signature-1");
            await reply.Text("I look first.");
            await reply.Tool("use_1", "level", "{}");
            await reply.Tool("use_2", "no-such-command", "{\"a\":1}");
            await reply.End("tool_use");
        }).Then(async reply =>
        {
            await reply.Begin();
            await reply.Text("Done.");
            await reply.End();
        }).Then(async reply =>
        {
            await reply.Begin();
            await reply.Text("Yes.");
            await reply.End();
        });
        var first = Send("Look");
        await _program.Finished(first);

        Assert.Null(_program.Failure(first));
        Assert.Equal("I look first.\n\nDone.", _program.Text(first));
        Assert.Equal([ToolCallState.Done, ToolCallState.Failed], _program.Below<ToolCall>(first).Select(call => call.State));

        var requests = _server.Requests.ToArray();
        var tools = requests[0].Body["tools"]!.AsArray().Select(tool => (string)tool!["name"]!).ToList();
        Assert.Contains("level-edit", tools);
        Assert.DoesNotContain("chat-send", tools);
        Assert.Equal("object", (string?)requests[0].Body["tools"]![0]!["input_schema"]!["type"]);

        var messages = requests[1].Body["messages"]!.AsArray();
        Assert.Equal(3, messages.Count);
        Assert.Equal(["thinking", "text", "tool_use", "tool_use"], messages[1]!["content"]!.AsArray().Select(block => (string)block!["type"]!));
        Assert.Equal("signature-1", (string?)messages[1]!["content"]![0]!["signature"]);
        var results = messages[2]!["content"]!.AsArray();
        Assert.Equal(["use_1", "use_2"], results.Select(result => (string)result!["tool_use_id"]!));
        Assert.False((bool?)results[0]!["is_error"] ?? false);
        Assert.True((bool?)results[1]!["is_error"]);

        // The next message brings the earlier ones along.
        var second = _program.Send("Really?", _program.ChatOf(first));
        await _program.Finished(second);
        Assert.Null(_program.Failure(second));
        messages = _server.Requests.ToArray()[2].Body["messages"]!.AsArray();
        Assert.Equal(["user", "assistant", "user", "assistant", "user"], messages.Select(message => (string)message!["role"]!));
        Assert.Equal("Really?", (string?)messages[4]!["content"]);
    }

    [Fact]
    public async Task ACallIsShownWhileClaudeWritesIt()
    {
        var goOn = new TaskCompletionSource();
        _server.Then(async reply =>
        {
            await reply.Begin();
            await reply.Text("A crate.");
            var end = await reply.Writes("use_1", "level-edit", "", """{"label": "Cra""", """te", "operations": [{"op":"create_box","name":"cr""", """ate","min":[0,0,0],"max":[1,1,1]}""");
            await goOn.Task;
            await reply.Event("content_block_delta", new { type = "content_block_delta", index = 1, delta = new { type = "input_json_delta", partial_json = "]}" } });
            await end();
            await reply.End("tool_use");
        }).Then(async reply =>
        {
            await reply.Begin();
            await reply.End();
        });
        var answer = Send("A crate");
        await Program.Until(() => _program.Below<Writing>(answer) is [{ Label: "Crate", Count: 1 }]);
        Assert.Single(_program.Do(() => _program.Level.Sessions.Single(session => session.Preview != null).Preview!.Changed.ToList()));
        Assert.Empty(_program.Names());
        goOn.SetResult();
        await _program.Finished(answer);
        Assert.Null(_program.Failure(answer));
        Assert.Equal(["crate"], _program.Names());
        Assert.Equal(ToolCallState.Done, _program.Below<ToolCall>(answer).Single().State);

        // Without this the API keeps a long list back until its end.
        Assert.All(_server.Requests.First().Body["tools"]!.AsArray(), tool => Assert.True((bool?)tool!["eager_input_streaming"]));
    }

    [Theory]
    [InlineData("tool_use")]
    [InlineData("max_tokens")]
    public async Task ACallThatIsNoJsonIsRefused_AndNotTheWholeAnswer(string reason)
    {
        _server.Then(async reply =>
        {
            await reply.Begin();
            await (await reply.Writes("use_1", "level-edit", """{"operations": [{"op":"create_box","min":[0,0,0],"max":[1,1,1]}, {"op":"cre"""))();
            await reply.End(reason);
        }).Then(async reply =>
        {
            await reply.Begin();
            await reply.Text("Once more.");
            await reply.End();
        });
        var answer = Send("A crate");
        await _program.Finished(answer);
        Assert.Empty(_program.Names());
        Assert.All(_program.Level.Sessions, session => Assert.Null(session.Preview));
        if (reason == "max_tokens")
        {
            Assert.Contains("too long", _program.Failure(answer));
            return;
        }

        Assert.Null(_program.Failure(answer));
        Assert.Equal("Once more.", _program.Text(answer).Trim());
        var result = _server.Requests.Last().Body["messages"]!.AsArray().Last()!["content"]![0]!;
        Assert.True((bool?)result["is_error"]);
        Assert.Contains("not JSON", (string?)result["content"]);
    }

    [Fact]
    public async Task StopEndsTheRequest_AndWhatWasPaidIsKnown()
    {
        var isGone = new TaskCompletionSource();
        _server.Then(async reply =>
        {
            await reply.Begin(1_000_000);
            try
            {
                while (true)
                {
                    await reply.Text("more ");
                    await Task.Delay(10);
                }
            }
            catch (Exception)
            {
                isGone.SetResult();
            }
        });
        var answer = Send("Talk");
        await Program.Until(() => _program.Text(answer).Length > 10);
        _program.Do(() =>
        {
            _program.Chats.Stop(_program.World.Get<ChildOf>(answer)!.Value.Parent);
            return true;
        });
        await _program.Finished(answer);
        await isGone.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Stopped.", _program.Failure(answer));
        Assert.Equal(4m, _program.Do(() => _program.World.Get<Cost>(answer)?.Dollars));
    }

    [Fact]
    public async Task WithoutAKeyItSaysWhatToDo()
    {
        _store.Remove("claude.api-key");
        var answer = Send("Hello");
        await _program.Finished(answer);
        Assert.Contains("needs an API key first", _program.Failure(answer));
        Assert.Contains("platform.claude.com", _program.Failure(answer));
        Assert.Empty(_server.Requests);
    }

    [Theory]
    [InlineData(400, "refused the request (400): wrong •••")]
    [InlineData(401, "does not accept the API key")]
    [InlineData(402, "cannot pay")]
    [InlineData(404, "refused the request (404)")]
    public async Task AnErrorIsExplainedInPlainWords(int status, string expected)
    {
        _server.Then(reply => reply.Error(status, "wrong " + Key));
        var answer = Send("Hello");
        await _program.Finished(answer);
        Assert.Contains(expected, _program.Failure(answer));
    }

    [Theory]
    [InlineData("refusal", "declined")]
    [InlineData("max_tokens", "too long")]
    [InlineData("something_new", "something_new")]
    public async Task AnAnswerThatEndsEarlySaysWhy(string reason, string expected)
    {
        _server.Then(async reply =>
        {
            await reply.Begin();
            await reply.Tool("use_1", "level-new", "{}");
            await reply.End(reason);
        });
        var answer = Send("Hello");
        await _program.Finished(answer);
        Assert.Contains(expected, _program.Failure(answer));
        Assert.Empty(_program.Below<ToolCall>(answer));
    }

    [Fact]
    public async Task AnErrorInTheMiddleKeepsWhatWasWritten()
    {
        _server.Then(async reply =>
        {
            await reply.Begin();
            await reply.Text("Half");
            await reply.Event("error", new { type = "error", error = new { type = "overloaded_error", message = "Overloaded" } });
        });
        var answer = Send("Hello");
        await _program.Finished(answer);
        Assert.Equal("Half", _program.Text(answer));
        Assert.NotNull(_program.Failure(answer));
        Assert.DoesNotContain("Exception", _program.Failure(answer));
    }

    [Fact]
    public async Task TheKeyIsNotSentToAnotherAddress()
    {
        using var other = new FakeClaude();
        _server.Then(reply =>
        {
            reply.Redirect(other.Address + "/v1/messages");
            return Task.CompletedTask;
        });
        var answer = Send("Hello");
        await _program.Finished(answer);
        Assert.NotNull(_program.Failure(answer));
        Assert.Empty(other.Requests);

        foreach (var address in new[] { "http://example.org", "nonsense", "" })
        {
            _settings.Claude.Address = address;
            var next = Send("Hello");
            await _program.Finished(next);
            Assert.Contains("not safe for a key", _program.Failure(next));
        }
    }

    [Fact]
    public async Task AModelWithoutAKnownPriceIsNotUsed()
    {
        var chat = _program.Do(() => _program.Chats.Start("Claude", "claude-of-tomorrow"));
        var answer = _program.Send("Hello", chat);
        await _program.Finished(answer);
        Assert.Contains("claude-sonnet-5-6", _program.Failure(answer));
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task ALongPromptIsDearerWithHaiku()
    {
        foreach (var (input, read, expected) in new[] { (100_000, 0, 0.01m), (50_000, 50_001, 0.02750005m) })
        {
            _server.Then(async reply =>
            {
                await reply.Begin(input, 0, read);
                await reply.End(output: 0);
            });
            var answer = _program.Send("Hello", _program.Do(() => _program.Chats.Start("Claude", "claude-haiku-5-5")));
            await _program.Finished(answer);
            Assert.Equal(expected, _program.Do(() => _program.World.Get<Cost>(answer)?.Dollars));
        }
    }

    /// <summary>The worst case: the server knows the key and sends it back in every place there is.</summary>
    [Fact]
    public async Task TheKeyIsInNoFileAndNoAnswer()
    {
        _server.Then(async reply =>
        {
            await reply.Begin();
            await reply.Text("Your key is " + Key, " or " + Key[..10], Key[10..]);
            await reply.Tool("use_1", "level-edit", JsonSerializer.Serialize(new { operations = Key }));
            await reply.Tool("use_2", Key, "{}");
            await reply.End("tool_use");
        }).Then(reply => reply.Error(400, Key));
        var answer = Send("Hello");
        var chat = _program.ChatOf(answer);
        await _program.Finished(answer);
        Assert.Contains("•••", _program.Text(answer));
        Assert.Contains("•••", _program.Failure(answer));

        // Nor from the person, who pasted it into the wrong field.
        Assert.Equal("secret_in_text", Assert.Throws<LevelEditException>(() => _program.Send("It is " + Key, chat)).Code);

        foreach (var command in new[] { "chat-list", "chat-read" })
        {
            var result = _program.Command(command, command == "chat-read" ? new { chat = chat.ToString() } : null);
            Assert.DoesNotContain(Key, result.Message + JsonSerializer.Serialize(result.Data));
        }

        Assert.All(_program.Below<ToolCall>(answer), call => Assert.DoesNotContain(Key, call.ToString()));
        _program.Close();
        Assert.NotEmpty(_program.ChatFiles());
        foreach (var file in Directory.EnumerateFiles(_program.Folder, "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain(Key, await File.ReadAllTextAsync(file));
        }
    }

    private StableId Send(string text)
    {
        return _program.Send(text, _program.Do(() => _program.Chats.Start("Claude")));
    }

    private sealed class Settings : IConfigurationManager
    {
        public ClaudeConfiguration Claude { get; } = new();

        public T Get<T>() where T : IConfiguration
        {
            return typeof(T) == typeof(ClaudeConfiguration) ? (T)(object)Claude : default!;
        }

        public void Add(IConfiguration configuration)
        {
        }

        public void Save()
        {
        }

        public bool Contains<T>() where T : IConfiguration
        {
            return typeof(T) == typeof(ClaudeConfiguration);
        }
    }
}
