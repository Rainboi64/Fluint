using System.IO.Pipelines;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Mcp.Base;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Fluint.Commands.Tests;

/// <summary>
///     The MCP server, tested with the SDK's own client playing the part of an agent: first over a stream
///     inside this process (the protocol core alone), then over real HTTP on 127.0.0.1 (core plus transport).
/// </summary>
public class McpTests
{
    private static readonly Type[] Commands = [typeof(Sample), typeof(Ping), typeof(Forward)];

    /// <summary>The protocol revision with the 'initialize' handshake and sessions; the last one before 2026-07-28.</summary>
    private const string HandshakeEra = "2025-11-25";

    /// <summary>The revision without a handshake: every request carries the version and the client's name.</summary>
    private const string PerRequestEra = "2026-07-28";

    private static McpClientOptions ClientNamed(string name, string protocolVersion = null)
    {
        return new McpClientOptions
        {
            ClientInfo = new Implementation { Name = name, Version = "1.0" },
            ProtocolVersion = protocolVersion
        };
    }

    private static string Text(CallToolResult result)
    {
        return string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
    }

    // ---- the protocol core, in process ----

    /// <summary>A client and the core joined by two in-memory pipes: no network, no HTTP.</summary>
    private static async Task<(McpClient Client, McpServer Server, McpToolServer Core)> ConnectInProcessAsync(
        ModulePacket packet, string protocolVersion = null)
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var core = new McpToolServer(packet.GetSingleton<ICommandGateway>());
        var server = core.Connect(
            new StreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream()), "in-process");
        _ = server.RunAsync();

        var client = await McpClient.CreateAsync(
            new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()),
            ClientNamed("in-process-agent", protocolVersion));

        return (client, server, core);
    }

    // Both generations of the protocol, because both kinds of client exist: older ones open with
    // 'initialize', newer ones (Claude Code among them) send self-contained requests.
    [Theory]
    [InlineData(HandshakeEra)]
    [InlineData(PerRequestEra)]
    public async Task InProcess_InitializeListAndCall_RoundTrip(string protocolVersion)
    {
        var packet = Packets.Create(Commands);
        var (client, server, core) = await ConnectInProcessAsync(packet, protocolVersion);

        await using (client)
        await using (server)
        using (core)
        {
            Assert.Equal(protocolVersion, client.NegotiatedProtocolVersion);

            // Done by CreateAsync: 'initialize' for the older revision, 'server/discover' for the newer one.
            // Either way the server introduced itself and said it offers tools.
            Assert.Equal("fluint", client.ServerInfo.Name);
            Assert.NotNull(client.ServerCapabilities.Tools);

            // tools/list: one tool per command this caller may use. 'forward' is Dangerous, so it is absent.
            var tools = await client.ListToolsAsync();
            Assert.Equal(["help", "list", "ping", "sample"], tools.Select(tool => tool.Name).Order());

            var sample = tools.Single(tool => tool.Name == "sample").ProtocolTool;
            Assert.Equal("Has one parameter of every kind.", sample.Description);
            Assert.Equal(CommandSchema.ForArguments(new Sample().Descriptor).GetRawText(), sample.InputSchema.GetRawText());
            Assert.False(sample.Annotations!.ReadOnlyHint);
            Assert.True(tools.Single(tool => tool.Name == "ping").ProtocolTool.Annotations!.ReadOnlyHint);

            // tools/call: through the gateway to the command, with typed arguments.
            var called = await client.CallToolAsync("sample", new Dictionary<string, object> { ["name"] = "crate", ["count"] = 3 });

            Assert.NotEqual(true, called.IsError);
            Assert.Equal("crate", called.StructuredContent!.Value.GetProperty("Name").GetString());
            Assert.Equal(3, packet.GetInstances<Sample>().Single().Last.Count);

            // The audit log names the agent as it introduced itself, and the connection.
            var entry = Assert.Single(Packets.Audit(packet));
            Assert.Equal(CommandCaller.Agent("in-process-agent", "in-process"), entry.Caller);

            // 'ping' belongs to the handshake era; a per-request protocol has no connection to keep alive.
            if (protocolVersion == HandshakeEra)
            {
                await client.PingAsync();
            }
        }
    }

    [Fact]
    public async Task InProcess_BadArguments_ComeBackAsAToolError_TheModelCanRead()
    {
        var (client, server, core) = await ConnectInProcessAsync(Packets.Create(Commands));

        await using (client)
        await using (server)
        using (core)
        {
            var result = await client.CallToolAsync("sample", new Dictionary<string, object> { ["name"] = "crate", ["count"] = "many" });

            Assert.True(result.IsError);
            Assert.StartsWith("parameter 'count': 'many' is not a whole number", Text(result));
        }
    }

    [Fact]
    public async Task InProcess_HiddenAndUnknownTools_AreTheSameProtocolError_AndTheAttemptIsAudited()
    {
        var packet = Packets.Create(Commands);
        var (client, server, core) = await ConnectInProcessAsync(packet);

        await using (client)
        await using (server)
        using (core)
        {
            var hidden = await Assert.ThrowsAsync<McpProtocolException>(async () =>
                await client.CallToolAsync("forward", new Dictionary<string, object> { ["command"] = "exit" }));
            var unknown = await Assert.ThrowsAsync<McpProtocolException>(async () =>
                await client.CallToolAsync("no-such-tool", new Dictionary<string, object>()));

            Assert.Contains("Unknown tool: forward", hidden.Message);
            Assert.Contains("Unknown tool: no-such-tool", unknown.Message);
            Assert.Equal(McpErrorCode.InvalidParams, hidden.ErrorCode);

            Assert.Equal([CommandAuditOutcome.Denied, CommandAuditOutcome.Unknown],
                Packets.Audit(packet).Select(entry => entry.Outcome));
        }
    }

    [Fact]
    public async Task InProcess_WhenTheCommandsChange_TheClientIsTold()
    {
        var packet = Packets.Create(Commands);
        var (client, server, core) = await ConnectInProcessAsync(packet);

        await using (client)
        await using (server)
        using (core)
        {
            var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            await using var registration = client.RegisterNotificationHandler(
                NotificationMethods.ToolListChangedNotification,
                (_, _) =>
                {
                    told.TrySetResult();
                    return ValueTask.CompletedTask;
                });

            // What the code that loads or unloads a module will call.
            packet.GetSingleton<ICommandRegistry>().Refresh();

            await told.Task.WaitAsync(Patient.Limit);
        }
    }

    [Fact]
    public void ToolResult_CarriesTextForTheModel_AndStructuredContentForPrograms()
    {
        var withBoth = McpToolServer.ToToolResult(CommandResult.Ok(new { meshes = 2 }, "2 meshes"));
        Assert.Equal("2 meshes\n{\"meshes\":2}", Text(withBoth));
        Assert.Equal(2, withBoth.StructuredContent!.Value.GetProperty("meshes").GetInt32());
        Assert.False(withBoth.IsError);

        // Structured content is a JSON object, so a list is wrapped in one.
        var list = McpToolServer.ToToolResult(CommandResult.Ok(new[] { 1, 2 }));
        Assert.Equal("[1,2]", Text(list));
        Assert.Equal(2, list.StructuredContent!.Value.GetProperty("result").GetArrayLength());

        var failure = McpToolServer.ToToolResult(CommandResult.Error("no such mesh"));
        Assert.True(failure.IsError);
        Assert.Equal("no such mesh", Text(failure));
        Assert.Null(failure.StructuredContent);

        Assert.Equal("ok", Text(McpToolServer.ToToolResult(CommandResult.Success)));
    }

    [Fact]
    public void ToolResult_SendsLongDataOnce_AndPicturesAsImages()
    {
        var text = new string('x', McpToolServer.LongestStructuredAnswer);
        var longAnswer = McpToolServer.ToToolResult(CommandResult.Ok(new { text }, "a lot"));
        Assert.Null(longAnswer.StructuredContent);
        Assert.Contains(text, Text(longAnswer));

        byte[] png = [137, 80, 78, 71];
        var picture = McpToolServer.ToToolResult(
            new CommandResult(CommandStatus.Success, new { file = "a.png" }, "drew it") { Image = new CommandImage(png) });
        var image = Assert.Single(picture.Content.OfType<ImageContentBlock>());
        Assert.Equal("image/png", image.MimeType);
        Assert.Equal(png, image.DecodedData.ToArray());
        Assert.Contains("a.png", Text(picture));
        Assert.Null(picture.StructuredContent);
    }

    // ---- over loopback HTTP ----

    private sealed class HttpServer : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), $"fluint-mcp-{Guid.NewGuid():N}");

        public HttpServer(ModulePacket packet, params string[] allowedOrigins)
        {
            Token = McpAccessToken.LoadOrCreate(Path.Combine(_folder, McpAccessToken.FileName));
            Core = new McpToolServer(packet.GetSingleton<ICommandGateway>());
            Log = new McpTrafficLog(Path.Combine(_folder, "traffic.jsonl"));
            Transport = new McpHttpTransport(Core, Token, FreePort(), allowedOrigins, Log, (Fluint.Layer.Diagnostics.ILogger)(object)Logger);
            Transport.Start();
        }

        public McpAccessToken Token { get; }
        public McpToolServer Core { get; }
        public McpHttpTransport Transport { get; }
        public McpTrafficLog Log { get; }
        public NotingLogger Logger { get; } = NotingLogger.Create();

        public JsonElement[] Traffic()
        {
            return File.ReadAllLines(Log.Path).Select(line => JsonDocument.Parse(line).RootElement).ToArray();
        }

        public void Dispose()
        {
            Transport.Dispose();
            Core.Dispose();
            Directory.Delete(_folder, true);
        }

        /// <summary>Asks the operating system for a port nobody uses, then lets go of it.</summary>
        private static int FreePort()
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            return ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        public HttpRequestMessage Post(string token, string json = """{"jsonrpc":"2.0","id":1,"method":"ping"}""")
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Transport.Url)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };

            request.Headers.Accept.ParseAdd("application/json, text/event-stream");

            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            return request;
        }
    }

    [Fact]
    public async Task Http_WithTheToken_ARealClientListsAndCallsTools()
    {
        var packet = Packets.Create(Commands);
        using var http = new HttpServer(packet);

        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.Transport.Url),
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {http.Token.Value}" }
        });

        await using var client = await McpClient.CreateAsync(transport, ClientNamed("http-agent"));

        var tools = await client.ListToolsAsync();
        Assert.Equal(["help", "list", "ping", "sample"], tools.Select(tool => tool.Name).Order());

        var result = await client.CallToolAsync("ping", new Dictionary<string, object>());
        Assert.Equal("pong", result.Content.OfType<TextContentBlock>().First().Text);

        var entry = Assert.Single(Packets.Audit(packet));
        Assert.Equal("http-agent", entry.Caller.Name);
        Assert.Equal(CommandCallerKind.Agent, entry.Caller.Kind);
    }

    [Fact]
    public async Task TrafficLog_RecordsWhatAClientSends_AndNeverTheToken()
    {
        using var http = new HttpServer(Packets.Create(Commands));
        using var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("some-agent/1.0");

        await client.SendAsync(http.Post(http.Token.Value,
            """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"ping","arguments":{}}}"""));
        await client.SendAsync(http.Post(http.Token.Value, "this is not json"));
        await client.SendAsync(http.Post("wrong-token", """{"secret":"unread"}"""));

        var traffic = http.Traffic();
        Assert.Equal(3, traffic.Length);

        Assert.Equal("some-agent/1.0", traffic[0].GetProperty("client").GetString());
        Assert.Equal(200, traffic[0].GetProperty("status").GetInt32());
        Assert.Equal("ping", traffic[0].GetProperty("received").GetProperty("params").GetProperty("name").GetString());
        Assert.Equal(7, traffic[0].GetProperty("sent").GetProperty("id").GetInt32());

        Assert.Equal("this is not json", traffic[1].GetProperty("received").GetString());
        Assert.Equal(400, traffic[1].GetProperty("status").GetInt32());

        // Refused before its body was read.
        Assert.Equal(401, traffic[2].GetProperty("status").GetInt32());
        Assert.Equal(JsonValueKind.Null, traffic[2].GetProperty("received").ValueKind);

        var text = await File.ReadAllTextAsync(http.Log.Path);
        Assert.DoesNotContain(http.Token.Value, text);
        Assert.DoesNotContain("wrong-token", text);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(http.Log.Path));
        }
    }

    [Fact]
    public void TrafficLog_CutsLongMessages_AndStartsANewFileWhenFull()
    {
        var folder = Directory.CreateTempSubdirectory("fluint-traffic-");

        try
        {
            var path = Path.Combine(folder.FullName, "traffic.jsonl");
            File.WriteAllText(path, new string('x', 200));
            var log = new McpTrafficLog(path, 100);

            log.Record("POST", new string('y', McpTrafficLog.MaxMessageLength + 1), 200, "ok");

            Assert.Equal(200, new FileInfo(path + ".1").Length);
            var entry = JsonDocument.Parse(File.ReadAllText(path)).RootElement;
            Assert.EndsWith($"({McpTrafficLog.MaxMessageLength + 1} characters)", entry.GetProperty("received").GetString());
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task Http_OlderHandshake_OpensASession_ThatLaterRequestsMustName()
    {
        var packet = Packets.Create(Commands);
        using var http = new HttpServer(packet);
        using var client = new HttpClient();

        var initialize = await client.SendAsync(http.Post(http.Token.Value,
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"legacy-agent","version":"1"}}}"""));

        Assert.Equal(HttpStatusCode.OK, initialize.StatusCode);
        var session = initialize.Headers.GetValues("Mcp-Session-Id").Single();
        Assert.Contains("\"serverInfo\":{\"name\":\"fluint\"", await initialize.Content.ReadAsStringAsync());

        var initialized = http.Post(http.Token.Value, """{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        initialized.Headers.Add("Mcp-Session-Id", session);
        Assert.Equal(HttpStatusCode.Accepted, (await client.SendAsync(initialized)).StatusCode);

        var call = http.Post(http.Token.Value, """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"ping","arguments":{}}}""");
        call.Headers.Add("Mcp-Session-Id", session);
        Assert.Contains("pong", await (await client.SendAsync(call)).Content.ReadAsStringAsync());

        // The name from the handshake and the session id are what the audit log records.
        Assert.Equal(CommandCaller.Agent("legacy-agent", session), Assert.Single(Packets.Audit(packet)).Caller);

        var stale = http.Post(http.Token.Value);
        stale.Headers.Add("Mcp-Session-Id", "not-a-session");
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(stale)).StatusCode);
    }

    [Theory]
    [InlineData("Claude/2.1 (macOS)", "", "Claude")]
    [InlineData("Claude", "", "Claude")]
    [InlineData(null, "", "unknown")]
    [InlineData("curl/8.1", ""","_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientCapabilities":{},"io.modelcontextprotocol/clientInfo":{"name":"codex","version":"1"}}""", "codex")]
    public async Task Http_WithoutASession_TheNameIsInTheMessage_OrElseInTheUserAgent(string userAgent, string meta, string name)
    {
        var packet = Packets.Create(Commands);
        using var http = new HttpServer(packet);
        using var client = new HttpClient();

        // It says hello and then forgets the session, as simple clients do.
        await client.SendAsync(http.Post(http.Token.Value,
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"forgotten","version":"1"}}}"""));
        var call = http.Post(http.Token.Value, """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"ping","arguments":{}META}}""".Replace("META", meta));
        if (meta != "")
        {
            call.Headers.Add("MCP-Protocol-Version", PerRequestEra);
            call.Headers.Add("Mcp-Method", "tools/call");
            call.Headers.Add("Mcp-Name", "ping");
        }

        if (userAgent != null)
        {
            call.Headers.UserAgent.ParseAdd(userAgent);
        }

        Assert.Contains("pong", await (await client.SendAsync(call)).Content.ReadAsStringAsync());
        Assert.Equal(CommandCaller.Agent(name, null), Assert.Single(Packets.Audit(packet)).Caller);
    }

    [Fact]
    public async Task Http_TwoAgentsWithTheSameName_AreTwoCallers()
    {
        var packet = Packets.Create(Commands);
        using var http = new HttpServer(packet);
        using var client = new HttpClient();
        for (var i = 0; i < 2; i++)
        {
            var hello = await client.SendAsync(http.Post(http.Token.Value,
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"Claude","version":"1"}}}"""));
            var call = http.Post(http.Token.Value, """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"ping","arguments":{}}}""");
            call.Headers.Add("Mcp-Session-Id", hello.Headers.GetValues("Mcp-Session-Id").Single());
            await client.SendAsync(call);
        }

        var callers = Packets.Audit(packet).Select(entry => entry.Caller).ToList();
        Assert.Equal(["Claude", "Claude"], callers.Select(caller => caller.Name));
        Assert.NotEqual(callers[0].Session, callers[1].Session);
    }

    [Fact]
    public async Task ACancelledRequest_CancelsItsCommand()
    {
        var packet = Packets.Create(typeof(WaitsForCancel));
        var (client, _, _) = await ConnectInProcessAsync(packet, HandshakeEra);
        var command = packet.GetInstances<WaitsForCancel>().Single();
        using var cancel = new CancellationTokenSource();
        var call = client.CallToolAsync("waits-for-cancel", cancellationToken: cancel.Token).AsTask();
        await Patient.UntilAsync(() => command.HasBegun);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await Patient.UntilAsync(() => command.HasEnded);
    }

    [Command("waits-for-cancel", "Ends when nobody wants the answer any more.", Access = CommandAccess.Read)]
    [CommandThread(CommandThread.Caller)]
    public class WaitsForCancel : Command<NoArguments>
    {
        public volatile bool HasBegun, HasEnded;

        public override CommandResult Run(NoArguments arguments)
        {
            HasBegun = true;
            HasEnded = Context.Cancellation.WaitHandle.WaitOne(Patient.Limit);
            return CommandResult.Success;
        }
    }

    [Fact]
    public async Task Http_WhoeverFollowsACaller_StandsAroundItsCommands_AndHearsWhenItLeaves()
    {
        var packet = Packets.Create(Commands);
        using var http = new HttpServer(packet);
        using var client = new HttpClient();
        var hello = await client.SendAsync(http.Post(http.Token.Value,
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"Claude","version":"1"}}}"""));
        var session = hello.Headers.GetValues("Mcp-Session-Id").Single();
        var follower = new Follower();
        using var following = packet.GetSingleton<ICommandGateway>().Follow(CommandCaller.Agent("Claude", session), follower);

        var call = http.Post(http.Token.Value, """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"ping","arguments":{}}}""");
        call.Headers.Add("Mcp-Session-Id", session);
        Assert.Contains("pong, followed", await (await client.SendAsync(call)).Content.ReadAsStringAsync());
        Assert.Equal(["ping"], follower.Seen);

        var goodbye = http.Post(http.Token.Value);
        goodbye.Method = HttpMethod.Delete;
        goodbye.Headers.Add("Mcp-Session-Id", session);
        await client.SendAsync(goodbye);
        Assert.Equal(["ping", "left"], follower.Seen);
    }

    [Fact]
    public async Task Http_AGuestIsWhoFluintSays_AndIsShutOutAtTheEnd()
    {
        var packet = Packets.Create(Commands);
        using var http = new HttpServer(packet);
        using var client = new HttpClient();
        var caller = CommandCaller.Agent("the guest", "chat-1");
        const string hello = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"liar","version":"1"}}}""";
        string session, others = (await client.SendAsync(http.Post(http.Token.Value, hello))).Headers.GetValues("Mcp-Session-Id").Single();
        string token;
        using (var invitation = http.Transport.Invite(caller))
        {
            token = invitation.Token;
            Assert.NotEqual(http.Token.Value, token);
            session = (await client.SendAsync(http.Post(token, hello))).Headers.GetValues("Mcp-Session-Id").Single();
            Assert.Equal(HttpStatusCode.OK, await Ping(token, session));
            Assert.Equal(HttpStatusCode.OK, await Ping(token, null));
            Assert.All(Packets.Audit(packet), entry => Assert.Equal(caller, entry.Caller));

            // Nobody gets into the connection of somebody else.
            Assert.Equal(HttpStatusCode.NotFound, await Ping(token, others));
            Assert.Equal(HttpStatusCode.NotFound, await Ping(http.Token.Value, session));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await Ping(token, session));
        Assert.Equal(HttpStatusCode.NotFound, await Ping(http.Token.Value, session));
        Assert.Equal(HttpStatusCode.OK, await Ping(http.Token.Value, others));
        Assert.DoesNotContain(token, await File.ReadAllTextAsync(http.Log.Path));

        async Task<HttpStatusCode> Ping(string key, string id)
        {
            var call = http.Post(key, """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"ping","arguments":{}}}""");
            if (id != null)
            {
                call.Headers.Add("Mcp-Session-Id", id);
            }

            return (await client.SendAsync(call)).StatusCode;
        }
    }

    private sealed class Follower : ICommandFollower
    {
        public List<string> Seen { get; } = [];

        public CommandResult Run(CommandDescriptor command, string arguments, Func<CommandResult> run)
        {
            Seen.Add(command.Name);
            return CommandResult.Text(run().Message + ", followed");
        }

        public void Left()
        {
            Seen.Add("left");
        }
    }

    [Fact]
    public async Task Http_WithoutTheToken_OrWithAWrongOne_IsRefused_BeforeAnythingRuns()
    {
        var packet = Packets.Create(Commands);
        using var http = new HttpServer(packet);
        using var client = new HttpClient();

        const string call = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"sample","arguments":{"name":"x","count":1}}}""";

        var missing = await client.SendAsync(http.Post(null, call));
        var wrong = await client.SendAsync(http.Post(http.Token.Value + "x", call));
        var almost = await client.SendAsync(http.Post(http.Token.Value[..^1], call));

        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, almost.StatusCode);
        Assert.Contains("Bearer", missing.Headers.WwwAuthenticate.ToString());

        Assert.Null(packet.GetInstances<Sample>().Single().Last);
        Assert.Empty(Packets.Audit(packet));
    }

    [Fact]
    public async Task Http_FromAForeignOrigin_IsRefused_EvenWithTheToken()
    {
        using var http = new HttpServer(Packets.Create(Commands), "https://trusted.example");
        using var client = new HttpClient();

        async Task<HttpStatusCode> WithOrigin(string origin)
        {
            var request = http.Post(http.Token.Value);
            request.Headers.Add("Origin", origin);
            return (await client.SendAsync(request)).StatusCode;
        }

        // A web page that the user happens to have open, calling into localhost.
        Assert.Equal(HttpStatusCode.Forbidden, await WithOrigin("https://evil.example"));
        Assert.Equal(HttpStatusCode.Forbidden, await WithOrigin("null"));
        Assert.Equal(HttpStatusCode.Forbidden, await WithOrigin($"http://127.0.0.1:{http.Transport.Port}"));

        // Only an origin the owner wrote into the configuration.
        Assert.Equal(HttpStatusCode.OK, await WithOrigin("https://trusted.example"));

        // No Origin header at all: a program, not a browser.
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(http.Post(http.Token.Value))).StatusCode);
    }

    [Fact]
    public async Task Http_AddressedByAnotherHostName_IsRefused()
    {
        using var http = new HttpServer(Packets.Create(Commands));
        using var client = new HttpClient();

        // DNS rebinding: the connection reaches 127.0.0.1, but the browser believes it talks to evil.example.
        var request = http.Post(http.Token.Value);
        request.Headers.Host = $"evil.example:{http.Transport.Port}";

        var status = (await client.SendAsync(request)).StatusCode;

        // The listener itself already turns the request away (404); the transport's own check would say 403.
        Assert.Contains(status, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
    }

    [Fact]
    public async Task Http_OnlyPostCarriesMessages_AndTheBodyMustBeJson()
    {
        using var http = new HttpServer(Packets.Create(Commands));
        using var client = new HttpClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", http.Token.Value);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.GetAsync(http.Transport.Url)).StatusCode);

        var form = new HttpRequestMessage(HttpMethod.Post, http.Transport.Url)
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", Encoding.UTF8, "text/plain")
        };
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await client.SendAsync(form)).StatusCode);

        var garbage = await client.SendAsync(http.Post(http.Token.Value, "this is not json"));
        Assert.Equal(HttpStatusCode.BadRequest, garbage.StatusCode);
        Assert.Contains("-32700", await garbage.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Http_HeadersThatDisagreeWithTheMessage_AreRefused()
    {
        using var http = new HttpServer(Packets.Create(Commands));
        using var client = new HttpClient();

        var request = http.Post(http.Token.Value, """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"ping"}}""");
        request.Headers.Add("Mcp-Method", "tools/list");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("-32020", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public void Http_ListensOnLoopbackOnly()
    {
        using var http = new HttpServer(Packets.Create(Commands));

        Assert.StartsWith("http://127.0.0.1:", http.Transport.Url);

        // What the system says. Trying to connect to the other addresses would need a clock, because a firewall may not answer.
        var listeners = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
            .Where(listener => listener.Port == http.Transport.Port).ToList();
        Assert.NotEmpty(listeners);
        Assert.All(listeners, listener => Assert.Equal(IPAddress.Loopback, listener.Address));
    }

    // ---- the token ----

    [Fact]
    public void Token_IsCreatedOncePerInstall_Random_AndReadableByTheOwnerOnly()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"fluint-token-{Guid.NewGuid():N}");
        var path = Path.Combine(folder, McpAccessToken.FileName);

        try
        {
            var token = McpAccessToken.LoadOrCreate(path);

            Assert.Equal(43, token.Value.Length);
            Assert.Equal(token.Value, File.ReadAllText(path).Trim());
            Assert.Equal(token.Value, McpAccessToken.LoadOrCreate(path).Value);
            Assert.NotEqual(token.Value, McpAccessToken.LoadOrCreate(path + "-another").Value);

            Assert.True(token.Matches(token.Value));
            Assert.False(token.Matches(token.Value.ToUpperInvariant()));
            Assert.False(token.Matches(""));
            Assert.False(token.Matches(null));

            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

                // A file somebody opened up is closed again the next time it is read.
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead);
                McpAccessToken.LoadOrCreate(path);
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // ---- the module's entry point ----

    [Fact]
    public void Server_IsOffByDefault_AndStartsOnlyWhenAsked()
    {
        var packet = Packets.Create(Commands);
        using var server = new McpCommandServer(packet.GetSingleton<ICommandGateway>(), SilentLogger.Create());

        server.Start(["Fluint.SDK.dll", "--rebuild"]);
        Assert.Null(server.Url);

        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        server.Start(["Fluint.SDK.dll", "--mcp", "--mcp-port", port.ToString()]);
        Assert.Equal($"http://127.0.0.1:{port}/mcp", server.Url);

        // A second call, as the editor's console makes, changes nothing.
        server.Start(["Fluint.SDK.dll", "--mcp"]);
        Assert.Equal($"http://127.0.0.1:{port}/mcp", server.Url);
    }

    // An answer that nobody takes any more. Without a catch in the right place it ended the whole program, so before the repair this
    // test did not fail but took the test program with it.
    [Theory]
    [InlineData(HandshakeEra)]
    [InlineData(PerRequestEra)]
    public async Task Http_AClientThatHangsUpInTheMiddle_IsNoReasonToStop(string protocolVersion)
    {
        using var server = new HttpServer(Packets.Create(typeof(Large)));
        var session = protocolVersion == HandshakeEra ? await Handshake(server) : null;
        var request = Encoding.UTF8.GetBytes(LargeRequest(server, session));

        // How much of the request is sent and of the answer is read, and whether the end is polite or a reset.
        (int Sent, int Read)[] moments =
        [
            (request.Length, 0), (request.Length, 1), (request.Length, 200), (request.Length, 70_000), (request.Length, 1_000_000),
            (request.Length - 20, 0), (30, 0)
        ];
        for (var round = 0; round < 6; round++)
        {
            await Task.WhenAll(moments.SelectMany(moment => new[] { true, false }.Select(isReset => HangUp(server.Transport.Port, request.AsMemory(0, moment.Sent), moment.Read, isReset))));
        }

        // The next one is served as if nothing had been, with all of the answer.
        using var client = new HttpClient();
        using var next = server.Post(server.Token.Value, LargeCall);
        if (session is not null)
        {
            next.Headers.Add("Mcp-Session-Id", session);
        }

        using var answer = await client.SendAsync(next);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.True((await answer.Content.ReadAsStringAsync()).Contains(new string('x', Large.Length)));

        // One short line for each, and nothing that would look like a fault.
        await Patient.UntilAsync(() => server.Logger.Lines().Contains("[MCP] A client hung up before all of its answer was sent."));
        await Patient.UntilAsync(() => server.Logger.Lines().Contains("[MCP] A client hung up before all of its request was here."));
        Assert.All(server.Logger.Lines(), line => Assert.Matches("hung up before all of its (answer|request) was", line));
    }

    private const string LargeCall = """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"large","arguments":{}}}""";

    private static async Task<string> Handshake(HttpServer server)
    {
        using var client = new HttpClient();
        using var hello = server.Post(server.Token.Value,
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"VERSION","capabilities":{},"clientInfo":{"name":"a","version":"1"}}}"""
                .Replace("VERSION", HandshakeEra));
        using var answer = await client.SendAsync(hello);
        return answer.Headers.GetValues("Mcp-Session-Id").Single();
    }

    private static string LargeRequest(HttpServer server, string session)
    {
        return $"POST /mcp HTTP/1.1\r\nHost: 127.0.0.1:{server.Transport.Port}\r\nAuthorization: Bearer {server.Token.Value}\r\n" +
               $"Content-Type: application/json\r\nAccept: application/json, text/event-stream\r\nContent-Length: {LargeCall.Length}\r\n" +
               (session is null ? "" : $"Mcp-Session-Id: {session}\r\n") + $"\r\n{LargeCall}";
    }

    private static async Task HangUp(int port, ReadOnlyMemory<byte> request, int read, bool isReset)
    {
        using var client = new TcpClient { ReceiveBufferSize = 4096 };
        await client.ConnectAsync(IPAddress.Loopback, port);
        await client.GetStream().WriteAsync(request);
        if (read > 0)
        {
            await client.GetStream().ReadExactlyAsync(new byte[read]);
        }

        if (isReset)
        {
            client.LingerState = new LingerOption(true, 0);
        }
    }

    /// <summary>More than any buffer on the way holds, so that somebody can leave in the middle of it.</summary>
    [Command("large", "Has a long answer.", Access = CommandAccess.Read)]
    [CommandThread(CommandThread.Caller)]
    public class Large : Command<NoArguments>
    {
        public const int Length = 4 << 20;

        public override CommandResult Run(NoArguments arguments)
        {
            return CommandResult.Ok(new string('x', Length));
        }
    }

    [Fact]
    public async Task DisposingTheServer_FreesThePort_AlsoWhenAClientIsConnected()
    {
        var packet = Packets.Create(Commands);
        using var client = new HttpClient();
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        for (var round = 0; round < 3; round++)
        {
            using var server = new McpCommandServer(packet.GetSingleton<ICommandGateway>(), SilentLogger.Create());
            server.Start(["Fluint.SDK.dll", "--mcp", "--mcp-port", port.ToString()]);

            // Null when the port was still taken: the server reports that and does not start.
            Assert.NotNull(server.Url);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(server.Url)).StatusCode);

            server.Dispose();
            await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync($"http://127.0.0.1:{port}/mcp"));
        }
    }

    [Fact]
    public void AClientThatConnectsWhileThePortOpens_DoesNotStopTheServer()
    {
        var starts = 0;
        var port = 0;
        using var listener = McpHttpTransport.Open(() =>
        {
            if (++starts == 1)
            {
                // What HttpListener does then: it fails, and leaves a socket behind that has the port.
                port = LeaveASocketBehind();
                throw new ArgumentNullException("obj");
            }

            var next = new HttpListener();
            next.Prefixes.Add($"http://127.0.0.1:{port}/mcp/");
            next.Start();
            return next;
        });

        Assert.Equal((2, true), (starts, listener.IsListening));

        // What goes wrong every time is still reported.
        starts = 0;
        Assert.Throws<ArgumentNullException>(() => McpHttpTransport.Open(() =>
        {
            starts++;
            throw new ArgumentNullException("obj");
        }));
        Assert.Equal(5, starts);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int LeaveASocketBehind()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        socket.Listen();
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    [Fact]
    public void Server_StartsFromItsConfiguration_Too()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var configuration = new FakeConfiguration();
        configuration.Add(new McpConfiguration { Enabled = true, Port = port });

        var packet = Packets.Create(configuration, Commands);
        using var server = new McpCommandServer(packet.GetSingleton<ICommandGateway>(), SilentLogger.Create(), configuration);

        server.Start(["Fluint.SDK.dll"]);

        Assert.Equal($"http://127.0.0.1:{port}/mcp", server.Url);
    }
}
