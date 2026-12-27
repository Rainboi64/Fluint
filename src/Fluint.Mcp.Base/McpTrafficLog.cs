//
// McpTrafficLog.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Fluint.Layer.Miscellaneous;

namespace Fluint.Mcp.Base;

/// <summary>
///     Writes down everything clients send to the MCP server and what they got back, one JSON object per line.
///     Follow it while an agent works with <c>tail -f logs/mcp-traffic.jsonl</c>.
/// </summary>
/// <remarks>
///     The command audit log records which <i>commands</i> ran. This one records the <i>conversation</i>: also
///     the messages that never became a command, such as listing the tools, malformed messages and refused
///     requests. The access token is never written, and the body of a request without a valid token is not
///     even read.
/// </remarks>
public sealed class McpTrafficLog
{
    public const string DefaultRelativePath = "logs/mcp-traffic.jsonl";

    /// <summary>Longer messages are cut in the log. Clients still send and receive all of it.</summary>
    public const int MaxMessageLength = 16 * 1024;

    /// <summary>When the file reaches this size it becomes <c>….1</c>, replacing the one before it.</summary>
    public const long MaxFileBytes = 10 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly Lock _gate = new();
    private readonly long _maxFileBytes;
    private bool _warned;

    public McpTrafficLog(string path = null, long maxFileBytes = MaxFileBytes)
    {
        Path = System.IO.Path.GetFullPath(path ?? DefaultRelativePath, AppContext.BaseDirectory);
        _maxFileBytes = maxFileBytes;
    }

    /// <summary>The absolute path of the log file.</summary>
    public string Path
    {
        get;
    }

    /// <param name="httpMethod">GET, POST and so on.</param>
    /// <param name="received">The body the client sent, or null when it was not read.</param>
    /// <param name="status">The HTTP status of the answer.</param>
    /// <param name="answer">The body of the answer, if it had one.</param>
    /// <param name="client">The program's own name for itself (its User-Agent). Not proof of who it is.</param>
    /// <param name="session">The connection the message belongs to, for clients that use one.</param>
    /// <param name="milliseconds">How long the request took.</param>
    public void Record(string httpMethod, string received, int status, string answer, string client = null,
        string session = null, double milliseconds = 0)
    {
        var line = new JsonObject { ["time"] = DateTime.UtcNow.ToString("O") };

        Add("client", client);
        Add("session", session);
        line["http"] = httpMethod;
        line["status"] = status;
        line["ms"] = Math.Round(milliseconds, 1);
        line["received"] = Message(received);
        line["sent"] = Message(WithoutEventStream(answer));

        Append(line.ToJsonString(JsonOptions) + "\n");
        return;

        void Add(string name, string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                line[name] = value;
            }
        }
    }

    // JSON stays JSON, so the log can be searched by field. Anything else, and anything cut, is a string.
    private static JsonNode Message(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (text.Length > MaxMessageLength)
        {
            return $"{text[..MaxMessageLength]}… ({text.Length} characters)";
        }

        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return text;
        }
    }

    // Answers are sent in the "event stream" format: "data: " in front of the JSON.
    private static string WithoutEventStream(string answer)
    {
        const string data = "data:";

        if (answer is null || !answer.Split('\n').Any(line => line.StartsWith(data, StringComparison.Ordinal)))
        {
            return answer;
        }

        return string.Join('\n', answer.Split('\n')
            .Where(line => line.StartsWith(data, StringComparison.Ordinal))
            .Select(line => line[data.Length..].Trim()));
    }

    private void Append(string line)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                var file = new FileInfo(Path);

                if (file.Exists && file.Length >= _maxFileBytes)
                {
                    File.Move(Path, Path + ".1", true);
                }

                var created = !File.Exists(Path);
                File.AppendAllText(Path, line);

                // It shows what was done in the editor and with which data: for the owner only.
                if (created && !OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A full disk must not stop the agent or the editor. Said once.
            if (!_warned)
            {
                _warned = true;
                ConsoleHelper.WriteWarning($"The MCP traffic log \"{Path}\" could not be written: {e.Message}");
            }
        }
    }
}

/// <summary>One request and its answer, collected while the request is handled.</summary>
internal sealed class McpExchange(System.Net.HttpListenerContext http, McpTrafficLog log)
{
    private readonly long _started = Stopwatch.GetTimestamp();

    public System.Net.HttpListenerResponse Response => http.Response;
    public string HttpMethod => http.Request.HttpMethod;
    public string Client => http.Request.UserAgent;
    public TimeSpan Elapsed => Stopwatch.GetElapsedTime(_started);

    public string Session
    {
        get;
        set;
    } = http.Request.Headers["Mcp-Session-Id"];

    /// <summary>The body the client sent. Stays null for a request that was refused before it was read.</summary>
    public string Received
    {
        get;
        set;
    }

    /// <summary>Whether an answer has gone out, or was at least begun. There is only one.</summary>
    public bool IsAnswered
    {
        get;
        private set;
    }

    /// <summary>Called just before the answer goes out, so the entry exists once the client has its answer.</summary>
    public void Answer(int status, byte[] body)
    {
        IsAnswered = true;
        log?.Record(HttpMethod, Received, status, body is null ? null : Encoding.UTF8.GetString(body), Client, Session, Elapsed.TotalMilliseconds);
    }
}
