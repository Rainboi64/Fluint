//
// McpHttpTransport.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Commands;
using Fluint.Layer.Diagnostics;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Fluint.Mcp.Base;

/// <summary>
///     The HTTP side of the MCP server: MCP's "Streamable HTTP" transport on one address,
///     <c>http://127.0.0.1:port/mcp</c>. It decides who may talk at all, then hands each message to the
///     protocol core (<see cref="McpToolServer" />) and sends back what the core wrote.
/// </summary>
/// <remarks>
///     <para>
///         It is built on <see cref="HttpListener" />, which is part of the base .NET runtime. The SDK's own
///         HTTP hosting (<c>ModelContextProtocol.AspNetCore</c>) needs the ASP.NET Core shared framework,
///         which a Fluint module cannot load.
///     </para>
///     <para><b>Every request passes these checks, in this order, before any MCP code sees it:</b></para>
///     <list type="number">
///         <item>
///             <b>Host header.</b> It must name this server's own address. This stops "DNS rebinding": a web
///             page makes its own domain name point to 127.0.0.1, so the browser believes it is still
///             talking to that site while it is talking to us. The Host header then still carries the
///             attacker's domain, which is how the trick is recognised.
///         </item>
///         <item>
///             <b>Origin header.</b> Browsers add it to requests made by a page's script. Programs do not
///             send it. A request that has one is from a web page and is refused unless the origin was
///             allowed in the configuration.
///         </item>
///         <item><b>Bearer token.</b> See <see cref="McpAccessToken" />.</item>
///     </list>
///     <para>
///         The listener binds to 127.0.0.1 only: the address a computer uses to talk to itself. Other
///         machines on the network cannot connect, whatever the firewall says.
///     </para>
///     <para>
///         <b>A client may hang up at any moment.</b> Every answer goes out through <see cref="RespondAsync" />, which waits for it and notes
///         in the log when nobody took it. Never use <c>HttpListenerResponse.Close(bytes, false)</c>: it writes behind your back, and when the
///         client is gone it throws where nobody can catch it, which ends the program.
///     </para>
/// </remarks>
public sealed class McpHttpTransport : IDisposable
{
    public const string EndpointPath = "/mcp";

    /// <summary>Larger request bodies are refused. A tool call is a few hundred bytes.</summary>
    public const int MaxRequestBytes = 1024 * 1024;

    /// <summary>Lasting connections of older clients. When there are more, the one unused longest is closed.</summary>
    public const int MaxSessions = 32;

    // A client that asks again and again can meet the opening of the port more than once.
    private const int MaxStarts = 5;

    private static readonly TimeSpan SessionIdleTimeout = TimeSpan.FromHours(1);

    private readonly HashSet<string> _allowedOrigins;
    private readonly McpToolServer _core;
    private readonly McpTrafficLog _log;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentDictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    private readonly McpAccessToken _token;

    // Programs that may connect for a while, by their own token.
    private readonly ConcurrentDictionary<McpAccessToken, CommandCaller> _guests = new();

    private HttpListener _listener;

    public McpHttpTransport(McpToolServer core, McpAccessToken token, int port, IEnumerable<string> allowedOrigins = null,
        McpTrafficLog log = null, ILogger logger = null)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(token);

        _core = core;
        _log = log;
        _logger = logger;
        _token = token;
        Port = port;
        _allowedOrigins = new HashSet<string>(
            (allowedOrigins ?? []).Select(origin => origin.Trim().TrimEnd('/')), StringComparer.OrdinalIgnoreCase);
    }

    public int Port
    {
        get;
    }

    /// <summary>The address a client connects to.</summary>
    public string Url => $"http://127.0.0.1:{Port}{EndpointPath}";

    public void Dispose()
    {
        if (_stopping.IsCancellationRequested)
        {
            return;
        }

        _stopping.Cancel();

        try
        {
            _listener?.Close();
        }
        catch (ObjectDisposedException)
        {
        }

        foreach (var id in _sessions.Keys)
        {
            _ = CloseSessionAsync(id);
        }
    }

    /// <summary>Starts listening. Returns at once; requests are served on background threads.</summary>
    /// <exception cref="HttpListenerException">The port is in use.</exception>
    public void Start()
    {
        _listener = Open(StartListener);
        _ = Task.Run(AcceptLoopAsync);
    }

    /// <summary>Calls <paramref name="start" />, and again when a client connected at the very moment the port opened.</summary>
    /// <remarks>
    ///     The <see cref="HttpListener" /> of .NET cannot take a client that is already waiting when it opens its port: it fails with an
    ///     <see cref="ArgumentNullException" /> before it is complete. The port then belongs to a socket that nobody can close any more, so
    ///     every further start would find it in use. Only the garbage collector still reaches that socket, and collecting closes it.
    /// </remarks>
    internal static HttpListener Open(Func<HttpListener> start)
    {
        for (var attempt = 1;; attempt++)
        {
            try
            {
                return start();
            }
            catch (ArgumentNullException) when (attempt < MaxStarts)
            {
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    private HttpListener StartListener()
    {
        // The literal address, never '+', '*' or 0.0.0.0: those would listen on every network interface.
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{Port}{EndpointPath}/");
        listener.Start();
        return listener;
    }

    /// <summary>Lets a program in with a token of its own. All it does is done by <paramref name="caller" />, whatever it calls itself.</summary>
    public CommandInvitation Invite(CommandCaller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var token = McpAccessToken.Create();
        _guests[token] = caller;
        return new CommandInvitation(Url, token.Value, () =>
        {
            _guests.TryRemove(token, out _);
            foreach (var (id, session) in _sessions)
            {
                if (ReferenceEquals(session.Guest, token))
                {
                    _ = CloseSessionAsync(id);
                }
            }
        });
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stopping.IsCancellationRequested)
        {
            HttpListenerContext http;

            try
            {
                http = await _listener.GetContextAsync();
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                if (!_stopping.IsCancellationRequested)
                {
                    _logger?.Error(e, "[{0}] The MCP server takes no more requests.", "MCP");
                }

                return;
            }

            // Each request on its own task: one that waits for the editor's main thread does not hold up
            // the next.
            _ = Task.Run(() => ServeAsync(http));
        }
    }

    private async Task ServeAsync(HttpListenerContext http)
    {
        var exchange = new McpExchange(http, _log);

        try
        {
            await HandleAsync(http.Request, exchange);
        }
        catch (Exception e) when (!_stopping.IsCancellationRequested)
        {
            // Nothing a client sends may take the editor down. Details are not sent back: an error text can
            // tell an attacker more than it should.
            _logger?.Error(e, "[{0}] A request could not be answered.", "MCP");
            if (!exchange.IsAnswered)
            {
                await RespondAsync(exchange, HttpStatusCode.InternalServerError, "Internal error.");
            }
        }
        catch (Exception)
        {
            // The server stops, and with it all that was still being done.
        }
    }

    private async Task HandleAsync(HttpListenerRequest request, McpExchange exchange)
    {
        var response = exchange.Response;

        // 1. Host: only our own address.
        var host = request.Headers["Host"];
        if (host != $"127.0.0.1:{Port}" && host != $"localhost:{Port}")
        {
            await RespondAsync(exchange, HttpStatusCode.Forbidden, "This server only answers to 127.0.0.1.");
            return;
        }

        // 2. Origin: present means "sent by a web page".
        var origin = request.Headers["Origin"];
        if (origin is not null && !_allowedOrigins.Contains(origin.Trim().TrimEnd('/')))
        {
            await RespondAsync(exchange, HttpStatusCode.Forbidden, "Requests from this origin are not allowed.");
            return;
        }

        // 3. Token.
        var authorization = request.Headers["Authorization"];
        const string scheme = "Bearer ";
        var presented = authorization is not null && authorization.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)
            ? authorization[scheme.Length..].Trim()
            : null;

        var guest = _token.Matches(presented) ? null : _guests.Keys.FirstOrDefault(token => token.Matches(presented));
        if (guest is null && !_token.Matches(presented))
        {
            response.Headers["WWW-Authenticate"] = "Bearer realm=\"fluint-mcp\"";
            await RespondAsync(exchange, HttpStatusCode.Unauthorized, "A valid bearer token is required.");
            return;
        }

        switch (request.HttpMethod)
        {
            case "POST":
                await HandlePostAsync(request, exchange, guest);
                break;

            case "DELETE" when request.Headers["Mcp-Session-Id"] is { } sessionId:
                // An older client saying goodbye. Nobody can do that for somebody else.
                if (_sessions.TryGetValue(sessionId, out var own) && ReferenceEquals(own.Guest, guest))
                {
                    await CloseSessionAsync(sessionId);
                }

                await RespondAsync(exchange, HttpStatusCode.OK, null);
                break;

            default:
                // GET would open a stream for messages the server starts by itself. This server offers none
                // over HTTP, and the protocol's answer for that is 405.
                response.Headers["Allow"] = "POST, DELETE";
                await RespondAsync(exchange, HttpStatusCode.MethodNotAllowed, "Use POST.");
                break;
        }
    }

    private async Task HandlePostAsync(HttpListenerRequest request, McpExchange exchange, McpAccessToken guest)
    {
        var response = exchange.Response;

        if (request.ContentType is null || !request.ContentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
        {
            await RespondAsync(exchange, HttpStatusCode.UnsupportedMediaType, "The body must be application/json.");
            return;
        }

        byte[] body;

        try
        {
            body = await ReadBodyAsync(request);
        }
        catch (Exception e) when (IsHangUp(e))
        {
            HungUp(exchange, "before all of its request was here");
            return;
        }

        if (body is null)
        {
            await RespondAsync(exchange, HttpStatusCode.RequestEntityTooLarge, "The request is too large.");
            return;
        }

        exchange.Received = Encoding.UTF8.GetString(body);

        JsonRpcMessage message;

        try
        {
            message = JsonSerializer.Deserialize<JsonRpcMessage>(body, McpJsonUtilities.DefaultOptions);
        }
        catch (JsonException)
        {
            message = null;
        }

        if (message is null)
        {
            await RespondJsonRpcErrorAsync(exchange, HttpStatusCode.BadRequest, McpErrorCode.ParseError, "The body is not a JSON-RPC message.");
            return;
        }

        if (HeaderMismatch(request, message) is { } mismatch)
        {
            await RespondJsonRpcErrorAsync(exchange, HttpStatusCode.BadRequest, McpErrorCode.HeaderMismatch, mismatch);
            return;
        }

        var sessionId = request.Headers["Mcp-Session-Id"];
        Session session;
        var lasting = true;

        if (sessionId is not null)
        {
            // A message inside a connection an older client opened earlier.
            if (!_sessions.TryGetValue(sessionId, out session) || !ReferenceEquals(session.Guest, guest))
            {
                await RespondAsync(exchange, HttpStatusCode.NotFound, "Unknown session. Start again with 'initialize'.");
                return;
            }
        }
        else if (message is JsonRpcRequest { Method: RequestMethods.Initialize })
        {
            // The handshake of the older protocol versions: it opens a connection that lasts, named by an id
            // the client repeats on every later request.
            session = OpenSession(ProgramOf(request.UserAgent), guest);
            sessionId = session.Id;
            exchange.Session = sessionId;
            response.Headers["Mcp-Session-Id"] = sessionId;
        }
        else
        {
            // The newer protocol (2026-07-28) has no handshake and no connection: every request stands by
            // itself and carries what the server needs to know. Served by a core that lives for this request.
            session = CreateSession(null, false, ProgramOf(request.UserAgent), guest);
            lasting = false;
        }

        try
        {
            session.LastUsed = DateTime.UtcNow;

            // The core writes its answer into the buffer; only then is it known whether there is one.
            using var buffer = new MemoryStream();
            var answered = await session.Transport.HandlePostRequestAsync(message, buffer, _stopping.Token);

            if (!answered)
            {
                // A notification: accepted, nothing to say.
                await RespondAsync(exchange, HttpStatusCode.Accepted, null);
                return;
            }

            response.Headers["Cache-Control"] = "no-store";
            await RespondAsync(exchange, HttpStatusCode.OK, "text/event-stream", buffer.ToArray());
        }
        finally
        {
            if (!lasting)
            {
                await session.DisposeAsync(_core);
            }
        }
    }

    /// <summary>
    ///     The newer protocol repeats the version and the method in HTTP headers, so that proxies can route
    ///     without reading the body, and requires a server to refuse a request whose headers and body disagree.
    /// </summary>
    private static string HeaderMismatch(HttpListenerRequest request, JsonRpcMessage message)
    {
        if (message is not JsonRpcRequest rpc)
        {
            return null;
        }

        if (request.Headers["Mcp-Method"] is { } method && method != rpc.Method)
        {
            return $"Header mismatch: Mcp-Method is '{method}' but the message's method is '{rpc.Method}'.";
        }

        var inBody = rpc.Params?["_meta"]?["io.modelcontextprotocol/protocolVersion"]?.GetValue<string>();

        if (inBody is not null && request.Headers["MCP-Protocol-Version"] is { } inHeader && inHeader != inBody)
        {
            return $"Header mismatch: MCP-Protocol-Version is '{inHeader}' but the message says '{inBody}'.";
        }

        return null;
    }

    /// <summary>The name of the program in its User-Agent header: "Claude" of "Claude/2.1 (macOS)".</summary>
    private static string ProgramOf(string userAgent)
    {
        return userAgent?.Trim().Split('/', ' ')[0];
    }

    private Session OpenSession(string name, McpAccessToken guest)
    {
        // Tidy up first: connections nobody used for a long time, then the oldest if there are too many.
        foreach (var (id, candidate) in _sessions)
        {
            if (DateTime.UtcNow - candidate.LastUsed > SessionIdleTimeout)
            {
                _ = CloseSessionAsync(id);
            }
        }

        while (_sessions.Count >= MaxSessions)
        {
            _ = CloseSessionAsync(_sessions.MinBy(pair => pair.Value.LastUsed).Key);
        }

        // The id names the connection, so it is random and unguessable like the token.
        var session = CreateSession(Guid.NewGuid().ToString("N"), true, name, guest);
        _sessions[session.Id] = session;
        return session;
    }

    private Session CreateSession(string id, bool lasting, string name, McpAccessToken guest)
    {
        var transport = lasting
            ? new StreamableHttpServerTransport { SessionId = id }
            : new StreamableHttpServerTransport { Stateless = true };

        var server = _core.Connect(transport, id, lasting, name, guest is null ? null : _guests.GetValueOrDefault(guest));
        var stop = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);

        // The server's own loop: it reads what the transport receives and answers through it.
        _ = server.RunAsync(stop.Token);

        return new Session(id, transport, server, stop, guest) { LastUsed = DateTime.UtcNow };
    }

    private async Task CloseSessionAsync(string id)
    {
        if (_sessions.TryRemove(id, out var session))
        {
            await session.DisposeAsync(_core);
        }
    }

    private static async Task<byte[]> ReadBodyAsync(HttpListenerRequest request)
    {
        if (request.ContentLength64 > MaxRequestBytes)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;

        // Counted while reading: a client can also send more than it announced.
        while ((read = await request.InputStream.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > MaxRequestBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private Task RespondJsonRpcErrorAsync(McpExchange exchange, HttpStatusCode status, McpErrorCode code, string message)
    {
        return RespondAsync(exchange, status, "application/json",
            JsonSerializer.SerializeToUtf8Bytes(new { jsonrpc = "2.0", error = new { code = (int)code, message } }));
    }

    private Task RespondAsync(McpExchange exchange, HttpStatusCode status, string text)
    {
        return RespondAsync(exchange, status, "text/plain; charset=utf-8", text is null ? null : Encoding.UTF8.GetBytes(text));
    }

    /// <summary>The only place that writes to a client. It is done when the answer is out, or when the client has gone.</summary>
    /// <param name="exchange">What is answered.</param>
    /// <param name="status">The HTTP status.</param>
    /// <param name="contentType">What the body is.</param>
    /// <param name="body">Null when there is nothing to say.</param>
    private async Task RespondAsync(McpExchange exchange, HttpStatusCode status, string contentType, byte[] body)
    {
        var response = exchange.Response;
        exchange.Answer((int)status, body);

        try
        {
            response.StatusCode = (int)status;

            if (body is not null)
            {
                response.ContentType = contentType;
                response.ContentLength64 = body.Length;
                await response.OutputStream.WriteAsync(body);
            }

            response.Close();
        }
        catch (Exception e) when (IsHangUp(e))
        {
            HungUp(exchange, "before all of its answer was sent");
        }
    }

    // The last one: the connection was closed under the answer, by the other side or because the server stops.
    private static bool IsHangUp(Exception exception)
    {
        return exception is HttpListenerException or IOException or ObjectDisposedException;
    }

    private void HungUp(McpExchange exchange, string when)
    {
        if (!_stopping.IsCancellationRequested)
        {
            _logger?.Information("[{0}] {1} hung up {2}.", "MCP", ProgramOf(exchange.Client) ?? "A client", when);
        }

        // What is left of the connection is of no use to anybody.
        exchange.Response.Abort();
    }

    /// <summary>One protocol core attached to one stream of messages, and what is needed to end it.</summary>
    private sealed record Session(string Id, StreamableHttpServerTransport Transport, McpServer Server,
        CancellationTokenSource Stop, McpAccessToken Guest)
    {
        public DateTime LastUsed
        {
            get;
            set;
        }

        public async Task DisposeAsync(McpToolServer core)
        {
            core.Disconnect(Server, Id);

            try
            {
                await Stop.CancelAsync();
                await Server.DisposeAsync();
                await Transport.DisposeAsync();
            }
            catch (Exception)
            {
                // Ending a connection that is already broken.
            }
            finally
            {
                Stop.Dispose();
            }
        }
    }
}
