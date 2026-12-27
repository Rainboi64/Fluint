//
// McpCommandServer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using System.Net;
using Fluint.Layer.Commands;
using Fluint.Layer.Configuration;
using Fluint.Layer.Diagnostics;

namespace Fluint.Mcp.Base;

/// <summary>
///     The module's entry point: the host calls <see cref="Start" /> once, and this decides whether an MCP
///     server should run and puts the pieces together: the protocol core, the access token and the HTTP
///     transport.
/// </summary>
/// <remarks>
///     Off unless asked for, with the start-up argument <c>--mcp</c> (optionally <c>--mcp-port 5000</c>) or
///     with <see cref="McpConfiguration.Enabled" />. To remove the feature completely, disable the module
///     like any other: <c>--disable-module Fluint.Mcp.Base</c>.
/// </remarks>
public sealed class McpCommandServer : ICommandServer, IDisposable
{
    public const string EnableArgument = "--mcp";
    public const string PortArgument = "--mcp-port";

    private readonly IConfigurationManager _configuration;
    private readonly System.Threading.Lock _gate = new();
    private readonly ICommandGateway _gateway;
    private readonly ILogger _logger;

    private McpToolServer _core;
    private McpHttpTransport _transport;

    /// <param name="gateway">The only way this module reaches commands.</param>
    /// <param name="logger">Where the address and the token's location are announced.</param>
    /// <param name="configuration">Optional: without it the defaults apply and only <c>--mcp</c> enables the server.</param>
    public McpCommandServer(ICommandGateway gateway, ILogger logger, IConfigurationManager configuration = null)
    {
        _gateway = gateway;
        _logger = logger;
        _configuration = configuration;
    }

    /// <summary>The address clients connect to, or null while the server is not running.</summary>
    public string Url => _transport?.Url;

    public bool CanInvite => _transport is not null;

    public CommandInvitation Invite(CommandCaller caller)
    {
        return _transport?.Invite(caller);
    }

    public void Dispose()
    {
        _transport?.Dispose();
        _core?.Dispose();
        _transport = null;
        _core = null;
    }

    public void Start()
    {
        Start(Environment.GetCommandLineArgs());
    }

    /// <summary>The same, with the start-up arguments given explicitly.</summary>
    public void Start(string[] arguments)
    {
        // Hosts may call Start more than once, and from two threads at the same moment (the editor's console
        // is a host inside a host, on a thread of its own). Only the first call does anything.
        lock (_gate)
        {
            if (_transport is not null)
            {
                return;
            }

            StartLocked(arguments ?? []);
        }
    }

    private void StartLocked(string[] arguments)
    {
        var settings = _configuration?.Get<McpConfiguration>() ?? new McpConfiguration();

        var requested = arguments.Any(argument => string.Equals(argument, EnableArgument, StringComparison.OrdinalIgnoreCase));

        if (!requested && !settings.Enabled)
        {
            return;
        }

        try
        {
            var token = McpAccessToken.LoadOrCreate();

            var log = settings.LogTraffic ? new McpTrafficLog() : null;

            _core = new McpToolServer(_gateway);
            _transport = new McpHttpTransport(_core, token, ReadPort(arguments) ?? settings.Port, settings.AllowedOrigins, log, _logger);
            _transport.Start();

            _logger.Information("[{0}] Listening on {1} (this computer only).", "MCP", _transport.Url);
            _logger.Information("[{0}] The access token is in \"{1}\". Anyone who has it can drive the editor.", "MCP", token.Path);
            if (log is not null)
            {
                _logger.Information("[{0}] Everything clients send is logged in \"{1}\".", "MCP", log.Path);
            }

            _logger.Information(
                "[{0}] Connect Claude Code with: claude mcp add --transport http fluint {1} --header \"Authorization: Bearer $(cat '{2}')\"",
                "MCP", _transport.Url, token.Path);
        }
        catch (Exception e) when (e is HttpListenerException or System.IO.IOException or UnauthorizedAccessException
                                      or ArgumentException or System.Net.Sockets.SocketException)
        {
            // A port that is taken or a token file that cannot be written must not stop the editor.
            _logger.Error("[{0}] The MCP server could not start: {1}", "MCP", e.Message);
            Dispose();
        }
    }

    private static int? ReadPort(string[] arguments)
    {
        for (var index = 0; index < arguments.Length; index++)
        {
            string value = null;

            if (string.Equals(arguments[index], PortArgument, StringComparison.OrdinalIgnoreCase) && index + 1 < arguments.Length)
            {
                value = arguments[index + 1];
            }
            else if (arguments[index].StartsWith(PortArgument + "=", StringComparison.OrdinalIgnoreCase))
            {
                value = arguments[index][(PortArgument.Length + 1)..];
            }

            if (value is not null && int.TryParse(value, out var port) && port is > 0 and < 65536)
            {
                return port;
            }
        }

        return null;
    }
}
