//
// McpConfiguration.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Configuration;

namespace Fluint.Mcp.Base;

/// <summary>
///     Settings of the MCP server, stored as <c>configs/McpConfiguration.json</c>.
/// </summary>
public class McpConfiguration : IConfiguration
{
    public const int DefaultPort = 47130;

    /// <summary>
    ///     Start the server with the program. Off by default: nothing listens unless the owner asks for it,
    ///     here or with the <c>--mcp</c> start-up argument.
    /// </summary>
    public bool Enabled
    {
        get;
        set;
    }

    /// <summary>
    ///     The TCP port on 127.0.0.1. Fixed rather than random, so the address a client was given once keeps
    ///     working. <c>--mcp-port</c> overrides it for one run.
    /// </summary>
    public int Port
    {
        get;
        set;
    } = DefaultPort;

    /// <summary>
    ///     Web origins (<c>https://example.org</c>) whose pages may call the server from a browser. Empty by
    ///     default, which refuses every browser page. Programs such as Claude Code are not browsers, send no
    ///     Origin header, and are not affected.
    /// </summary>
    public List<string> AllowedOrigins
    {
        get;
        set;
    } = [];

    /// <summary>
    ///     Write everything clients send, and what they get back, to <c>logs/mcp-traffic.jsonl</c>. See
    ///     <see cref="McpTrafficLog" />.
    /// </summary>
    public bool LogTraffic
    {
        get;
        set;
    } = true;
}
