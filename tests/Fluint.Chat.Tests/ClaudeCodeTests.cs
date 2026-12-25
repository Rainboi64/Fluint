//
// ClaudeCodeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.Configuration;
using Fluint.Layer.Ecs;
using Xunit;

namespace Fluint.Chat.Tests;

/// <summary>A small script stands for the program. The real one is never started here.</summary>
public sealed class ClaudeCodeTests : IDisposable
{
    private const string Name = "Installed Claude Code";
    private const string Init = """{"type":"system","subtype":"init","tools":["mcp__fluint__level"],"mcp_servers":[{"name":"fluint","status":"connected"}]}""";
    private const string Done = """{"type":"result","subtype":"success","is_error":false,"result":"x"}""";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("fluint-fake-");
    private readonly Settings _settings = new();
    private readonly Door _door = new();
    private readonly Program _program;

    public ClaudeCodeTests()
    {
        _settings.Value.Program = Path.Combine(_folder.FullName, "claude");
        _settings.Value.Enabled = true;
        _program = new Program(services: services =>
        {
            services.AddInstance<IConfigurationManager>(_settings);
            services.AddInstance(_door);
            services.AddModule(typeof(FakeServer));
        });
    }

    public void Dispose()
    {
        _program.Dispose();
        _folder.Delete(true);
    }

    [Fact]
    public async Task ItAnswersInPieces_AndWhatItDoesInFluintIsNoted()
    {
        Script($$"""
            printf '%s\n' "$@" > {{_folder.FullName}}/arguments
            while [ $# -gt 0 ]; do [ "$1" = --mcp-config ] && cat "$2" > {{_folder.FullName}}/access; shift; done
            cat > {{_folder.FullName}}/prompt
            echo '{{Init}}'
            echo 'something else'
            {{Say("Building.")}}
            while [ ! -f {{_folder.FullName}}/built ]; do sleep 0.02; done
            {{Say("Done.")}}
            echo '{{Done}}'
            sleep 30
            """);
        var answer = Send("Add a crate");
        await Program.Until(() => _program.Text(answer) == "Building.");
        var guest = Assert.IsType<CommandCaller>(_door.Guest);
        Assert.Equal(CommandStatus.Success, _program.Command("level-edit", JsonDocument.Parse(AnswerTests.Box("crate")).RootElement, guest).Status);
        Assert.Equal(CommandStatus.Failure, _program.Command("chat-wait", null, guest).Status);
        File.WriteAllText(Path.Combine(_folder.FullName, "built"), "");
        await _program.Finished(answer);

        Assert.Equal(("Building.\n\nDone.", null), (_program.Text(answer), _program.Failure(answer)));
        Assert.Single(_program.Below<LevelChange>(answer));
        Assert.True(_door.IsClosed);
        Assert.Contains("Add a crate", Read("prompt"));
        Assert.Contains("Bearer secret-token", Read("access"));
        Assert.DoesNotContain("secret-token", Read("arguments"));
        Assert.Contains("--tools\n\n--restricted\n", Read("arguments"));
        Assert.Contains("--permission-mode\ndontAsk\n--allowedTools\nmcp__fluint\n", Read("arguments"));

        // The next one knows what was before.
        Script($"cat > {_folder.FullName}/prompt; echo '{Init}'; echo '{Done}'");
        await _program.Finished(Send("And now?", _program.ChatOf(answer)));
        Assert.Contains("You: Building.\n\nDone.\n[ran level-edit", Read("prompt"));
    }

    [Fact]
    public async Task ACallIsShownWhileItIsWritten_AndGoesWhenItNeverArrives()
    {
        const string call = """{"label":"Crates","operations":[{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1]},{"op":"create_box","name":"b","min":[2,0,0],"max":[3,1,1]}]}""";
        var half = call.IndexOf("},", StringComparison.Ordinal) + 2;
        File.WriteAllLines(Path.Combine(_folder.FullName, "one"), [Starts(0, "use_1", "mcp__fluint__level-edit"), Writes(0, call[..20]), Writes(0, call[20..half])]);
        File.WriteAllLines(Path.Combine(_folder.FullName, "two"), [Writes(0, call[half..])]);
        File.WriteAllLines(Path.Combine(_folder.FullName, "three"), [Starts(1, "use_2", "mcp__fluint__level-edit"), Writes(1, call[..half].Replace("\"a\"", "\"c\"") + " oh")]);
        File.WriteAllLines(Path.Combine(_folder.FullName, "four"),
            ["""{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"use_2","is_error":true,"content":"InputValidationError"}]}}"""]);
        Script($"cat > /dev/null; echo '{Init}'; " + string.Concat(new[] { "one", "two", "three", "four", "five" }.Select(step =>
            $"cat {_folder.FullName}/{step}; while [ ! -f {_folder.FullName}/{step}.seen ]; do sleep 0.02; done; ")) + $"echo '{Done}'");
        File.WriteAllText(Path.Combine(_folder.FullName, "five"), "");
        var answer = Send("Two crates");
        await Program.Until(() => _program.Below<Writing>(answer) is [{ Label: "Crates", Count: 1 }] && Shown() == 1);
        Seen("one");
        await Program.Until(() => _program.Below<Writing>(answer) is [{ Count: 2 }] && Shown() == 2);

        // It comes from the program itself, over MCP.
        Assert.Equal(CommandStatus.Success, _program.Command("level-edit", JsonDocument.Parse(call).RootElement, _door.Guest!).Status);
        Assert.Equal((0, 1, 0), (Shown(), _program.Below<ToolCall>(answer).Count, _program.Below<Writing>(answer).Count));
        Seen("two");
        await Program.Until(() => Shown() == 1);
        Seen("three");
        await Program.Until(() => Shown() == 0 && _program.Below<Writing>(answer).Count == 0);
        Seen("four");
        Seen("five");
        await _program.Finished(answer);
        Assert.Null(_program.Failure(answer));
        Assert.Equal(["a", "b"], _program.Names());
        Assert.Single(_program.Below<ToolCall>(answer));

        void Seen(string step)
        {
            File.WriteAllText(Path.Combine(_folder.FullName, step + ".seen"), "");
        }

        int Shown()
        {
            return _program.Do(() => _program.Level.Sessions.Sum(session => session.Preview?.Changed.Count() ?? 0));
        }

        static string Starts(int index, string id, string name)
        {
            return JsonSerializer.Serialize(new { type = "stream_event", @event = new { type = "content_block_start", index, content_block = new { type = "tool_use", id, name, input = new { } } } });
        }

        static string Writes(int index, string more)
        {
            return JsonSerializer.Serialize(new { type = "stream_event", @event = new { type = "content_block_delta", index, delta = new { type = "input_json_delta", partial_json = more } } });
        }
    }

    [Fact]
    public async Task StopEndsTheProgram_AndShutsItOut()
    {
        Script($"echo $$ > {_folder.FullName}/id; echo '{Init}'; {Say("So far.")}; sleep 60");
        var answer = Send("Wait");
        await Program.Until(() => _program.Text(answer) == "So far.");
        _program.Do(() =>
        {
            _program.Chats.Stop(_program.World.Get<ChildOf>(answer)!.Value.Parent);
            return true;
        });
        await _program.Finished(answer);
        Assert.Equal("Stopped.", _program.Failure(answer));
        await Program.Until(() => _door.IsClosed && !IsRunning(int.Parse(Read("id"))));
    }

    [Theory]
    [InlineData("""{"type":"system","subtype":"init","tools":["Bash"],"mcp_servers":[{"name":"fluint","status":"connected"}]}""", "do not belong to Fluint (Bash)")]
    [InlineData("""{"type":"system","subtype":"init","tools":[],"mcp_servers":[{"name":"fluint","status":"failed"}]}""", "could not connect to Fluint")]
    [InlineData("""{"type":"result","is_error":true,"result":"Not logged in · Please run /login"}""", "is not signed in")]
    [InlineData("nothing", "ended without an answer: bad luck")]
    public async Task ProblemsArePlainText(string line, string expected)
    {
        Script($"cat > /dev/null; echo 'bad luck' >&2; echo '{line}'");
        var answer = Send("Hello");
        await _program.Finished(answer);
        Assert.Contains(expected, _program.Failure(answer));
    }

    [Fact]
    public void NobodySeesItUntilThePersonSwitchesItOn_WhichAnAgentCannot()
    {
        Assert.Equal(CommandStatus.Success, _program.Command("chat-claude-code", new { state = "off" }).Status);
        Assert.DoesNotContain(Name, _program.Chats.Agents);
        Assert.Equal(CommandStatus.Failure, _program.Command("chat-claude-code", new { state = "on" }, CommandCaller.Agent("a", "1")).Status);
        Assert.DoesNotContain(Name, _program.Chats.Agents);
        Assert.Equal(CommandStatus.Success, _program.Command("chat-claude-code", new { state = "on" }).Status);
        Assert.Contains(Name, _program.Chats.Agents);
        Assert.False(_program.Chats.StateOf(Name)!.IsReady); // There is no program yet.
        Assert.False(new ClaudeCodeConfiguration().Enabled);
    }

    private StableId Send(string text, StableId? chat = null)
    {
        return _program.Send(text, chat ?? _program.Do(() => _program.Chats.Start(Name)));
    }

    private void Script(string body)
    {
        File.WriteAllText(_settings.Value.Program, $"#!/bin/sh\n{body}\n");
        File.SetUnixFileMode(_settings.Value.Program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private string Read(string file)
    {
        return File.ReadAllText(Path.Combine(_folder.FullName, file));
    }

    private static string Say(string text)
    {
        const string start = """{"type":"stream_event","event":{"type":"content_block_start","content_block":{"type":"text"}}}""";
        const string piece = """{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"TEXT"}}}""";
        return $"echo '{start}'; echo '{piece.Replace("TEXT", text)}'";
    }

    private static bool IsRunning(int id)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>What the fake server saw.</summary>
    public sealed class Door
    {
        public CommandCaller? Guest { get; set; }

        public bool IsClosed { get; set; }
    }

    public sealed class FakeServer(Door door) : ICommandServer
    {
        public bool CanInvite => true;

        public void Start()
        {
        }

        public CommandInvitation Invite(CommandCaller caller)
        {
            (door.Guest, door.IsClosed) = (caller, false);
            return new CommandInvitation("http://127.0.0.1:1/mcp", "secret-token", () => door.IsClosed = true);
        }
    }

    private sealed class Settings : IConfigurationManager
    {
        public ClaudeCodeConfiguration Value { get; } = new();

        public T Get<T>() where T : IConfiguration
        {
            return typeof(T) == typeof(ClaudeCodeConfiguration) ? (T)(object)Value : Activator.CreateInstance<T>();
        }

        public void Add(IConfiguration configuration)
        {
        }

        public void Save()
        {
        }

        public bool Contains<T>() where T : IConfiguration
        {
            return true;
        }
    }
}
