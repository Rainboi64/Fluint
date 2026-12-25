//
// McpToolServer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Commands;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Fluint.Mcp.Base;

/// <summary>
///     The protocol core: it presents Fluint's commands as MCP tools. Given a message stream (an
///     <see cref="ITransport" />) it answers the MCP messages that arrive on it. It does not know where the
///     stream comes from: an HTTP request, a pipe inside this process, standard input.
/// </summary>
/// <remarks>
///     <para>
///         <b>What MCP is.</b> The Model Context Protocol is a standard way for an AI application (the
///         client) to discover and call tools offered by another program (the server). The messages are
///         JSON-RPC: "list your tools" is answered with names, descriptions and a JSON Schema for each
///         tool's arguments; "call this tool with these arguments" is answered with a result.
///     </para>
///     <para>
///         <b>Division of work.</b> The official SDK (<c>ModelContextProtocol.Core</c>) speaks the protocol:
///         message framing, versions, the handshake of older clients and the per-request form of newer ones.
///         This class supplies the two answers only Fluint can give: which tools there are, and what
///         happens when one is called. Both go to <see cref="ICommandGateway" />, so the access policy, the
///         main-thread rules and the audit log are the same as for every other caller.
///     </para>
/// </remarks>
public sealed class McpToolServer : IDisposable
{
    /// <summary>Data longer than this many characters is sent as text only. See <see cref="ToToolResult" />.</summary>
    public const int LongestStructuredAnswer = 2000;

    private readonly ICommandGateway _gateway;

    // Who spoke last on each lasting connection, to tell the gateway when it ends.
    private readonly ConcurrentDictionary<string, CommandCaller> _callers = new(StringComparer.Ordinal);

    // The connections that stay open, so they can be told when the tool list changes.
    private readonly ConcurrentDictionary<McpServer, bool> _open = new();

    public McpToolServer(ICommandGateway gateway)
    {
        _gateway = gateway;
        _gateway.CommandsChanged += OnCommandsChanged;
    }

    public static string Version =>
        typeof(McpToolServer).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public void Dispose()
    {
        _gateway.CommandsChanged -= OnCommandsChanged;
        _open.Clear();
    }

    /// <summary>
    ///     Attaches the protocol to a message stream. The returned server answers messages once its
    ///     <see cref="McpServer.RunAsync" /> is started; dispose it to end the connection.
    /// </summary>
    /// <param name="transport">Where messages are read from and written to.</param>
    /// <param name="session">
    ///     The name of this connection for the audit log, or null when there is no lasting connection (a
    ///     client of the newer protocol sends every request by itself).
    /// </param>
    /// <param name="keepInformed">
    ///     True for a connection that stays open: it is told when the tool list changes.
    /// </param>
    /// <param name="name">What to call the client when it does not say its name in the protocol, or null.</param>
    /// <param name="guest">Who the client is, whatever it says, when Fluint has invited it. Null for everybody else.</param>
    public McpServer Connect(ITransport transport, string session, bool keepInformed = true, string name = null, CommandCaller guest = null)
    {
        var server = McpServer.Create(transport, CreateOptions(session, name, guest));

        if (keepInformed)
        {
            _open[server] = true;
        }

        return server;
    }

    /// <summary>Forgets a connection made with <see cref="Connect" />. Call it before disposing the server.</summary>
    /// <param name="server">The connection.</param>
    /// <param name="session">Its name, if it was a lasting one.</param>
    public void Disconnect(McpServer server, string session = null)
    {
        _open.TryRemove(server, out _);
        if (session is not null && _callers.TryRemove(session, out var caller))
        {
            _gateway.Leave(caller);
        }
    }

    private McpServerOptions CreateOptions(string session, string name, CommandCaller guest)
    {
        return new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "fluint", Title = "Fluint level editor", Version = Version },
            ServerInstructions =
                "Tools are the commands of the Fluint level editor. To build or change a level, call 'level' first: " +
                "it says which level is open, who else is editing it and what they have selected. Then use the " +
                "other level-… tools: level-operations lists what can be done, level-edit does it, level-describe " +
                "and level-picture show the result. You and the person work on the same level at the same time: they see your cursor " +
                "where you work, 'level' says where they point and look, and level-point shows them a place. " +
                "They cannot see what you are still writing, only what a level-edit has done. So build in small steps, first the rough " +
                "shape of the whole and then the details, with one part in each level-edit, for example the walls, then the roof, then " +
                "the windows, and give each a label. " +
                "'map' and the map-… tools control and photograph the map editor they are looking at. " +
                "Tools marked read-only change nothing. " +
                "When you are asked to answer the chat in Fluint, call chat-wait: it brings you what the person writes there. " +
                "To add something to the editor itself, such as a new tool, write a module: module-create, module-write, " +
                "module-build, then module-ask, which asks the person whether it may run. This needs Fluint started with --hotswap <folder>.",
            Capabilities = new ServerCapabilities { Tools = new ToolsCapability { ListChanged = true } },
            Handlers = new McpServerHandlers
            {
                ListToolsHandler = (context, _) => ValueTask.FromResult(ListTools(guest ?? Caller(context, session, name))),
                CallToolHandler = (context, cancellation) => CallToolAsync(context, session, name, guest, cancellation)
            }
        };
    }

    private ListToolsResult ListTools(CommandCaller caller)
    {
        // Asked on every request, so the answer is what this caller may use at this moment.
        var tools = _gateway.List(caller).Select(command => new Tool
        {
            Name = command.Descriptor.Name,
            Description = command.Descriptor.Description,
            InputSchema = command.InputSchema,
            Annotations = new ToolAnnotations
            {
                // Hints for the client, taken from the access level: a client may run read-only tools
                // without asking the user, and should ask before the others.
                ReadOnlyHint = command.Descriptor.Access == CommandAccess.Read,
                // "Open world" means the tool reaches beyond this program (files, network).
                OpenWorldHint = command.Descriptor.Access == CommandAccess.Dangerous
            }
        });

        return new ListToolsResult { Tools = tools.ToList() };
    }

    private async ValueTask<CallToolResult> CallToolAsync(RequestContext<CallToolRequestParams> context,
        string session, string client, CommandCaller guest, CancellationToken cancellation)
    {
        var caller = guest ?? Caller(context, session, client);
        var name = context.Params?.Name ?? "";
        if (session is not null && guest is null)
        {
            _callers[session] = caller;
        }

        var arguments = context.Params?.Arguments is { Count: > 0 } given
            ? JsonSerializer.SerializeToElement(given)
            : default;

        var offered = _gateway.List(caller).Any(command => command.Descriptor.Name == name);

        // On another thread: Invoke blocks until the editor's main thread has run the command, and the
        // thread that reads this connection's messages should not be held up meanwhile.
        // The gateway is called even for a tool that is not offered, so that the attempt is in the audit log.
        var result = await Task.Run(() => _gateway.Invoke(caller, name, arguments, cancellation), cancellation);

        if (!offered)
        {
            // An unknown tool is a mistake in the request itself, which MCP reports as a protocol error;
            // a tool that ran and failed is reported below as a result with isError.
            throw new McpProtocolException($"Unknown tool: {name}", McpErrorCode.InvalidParams);
        }

        return ToToolResult(result);
    }

    /// <summary>
    ///     A command result as an MCP tool result: the message and the data as text (what a model reads), a
    ///     picture as an image, and the failure flag. A short answer also carries its data as structured content
    ///     (what a program reads).
    /// </summary>
    /// <remarks>
    ///     A long answer is sent once, as text, because every client reads text: a described level can be
    ///     hundreds of kilobytes. An answer with a picture has no structured content either: some clients show
    ///     the model only that when it is present, and the picture would be lost.
    /// </remarks>
    public static CallToolResult ToToolResult(CommandResult result)
    {
        var toolResult = new CallToolResult { IsError = result.Status == CommandStatus.Failure };
        JsonElement? data = null;

        if (result.Data is not null)
        {
            try
            {
                data = JsonSerializer.SerializeToElement(result.Data, result.Data.GetType());
            }
            catch (Exception e) when (e is NotSupportedException or JsonException or InvalidOperationException)
            {
                // A command returned something that is not plain data. Its text is still an answer.
                data = JsonSerializer.SerializeToElement(result.Data.ToString());
            }
        }

        if (result.Message is not null)
        {
            toolResult.Content.Add(new TextContentBlock { Text = result.Message });
        }

        if (data is { } value)
        {
            var text = value.GetRawText();
            if (result.Message is null || value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                toolResult.Content.Add(new TextContentBlock { Text = text });
            }

            // Structured content is a JSON object, so a bare list or number is wrapped in one.
            if (text.Length <= LongestStructuredAnswer && result.Image is null)
            {
                toolResult.StructuredContent = value.ValueKind == JsonValueKind.Object
                    ? value
                    : JsonSerializer.SerializeToElement(new { result = value });
            }
        }

        if (result.Image is { } image)
        {
            toolResult.Content.Add(ImageContentBlock.FromBytes(image.Content, image.MediaType));
        }

        if (toolResult.Content.Count == 0)
        {
            toolResult.Content.Add(new TextContentBlock { Text = result.Status == CommandStatus.Failure ? "failed" : "ok" });
        }

        return toolResult;
    }

    /// <summary>
    ///     Who is calling: an agent, under the name its client reported. A newer client sends its name with
    ///     every request; an older one said it once, in its handshake. One that does neither, or does not name the
    ///     connection of its handshake again, only has what the transport knows about it.
    /// </summary>
    private static CommandCaller Caller<TParams>(RequestContext<TParams> context, string session, string name)
    {
        var client = context.JsonRpcMessage.Context?.ClientInfo ?? context.Server.ClientInfo;
        return CommandCaller.Agent(string.IsNullOrWhiteSpace(client?.Name) ? name : client.Name, session);
    }

    private void OnCommandsChanged()
    {
        foreach (var server in _open.Keys)
        {
            // Not awaited: one connection that is slow or gone must not delay the others.
            _ = NotifyAsync(server);
        }
    }

    private async Task NotifyAsync(McpServer server)
    {
        try
        {
            await server.SendNotificationAsync(NotificationMethods.ToolListChangedNotification);
        }
        catch (Exception)
        {
            // The connection has ended; whoever owns it will disconnect it.
            _open.TryRemove(server, out _);
        }
    }
}
