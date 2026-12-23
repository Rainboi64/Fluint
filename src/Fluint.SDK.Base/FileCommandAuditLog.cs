//
// FileCommandAuditLog.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using Fluint.Layer.Commands;
using Fluint.Layer.Configuration;
using Fluint.Layer.Miscellaneous;

namespace Fluint.SDK.Base;

/// <summary>
///     Writes the audit log as a text file with one JSON object per line (the "JSON Lines" format). A line is
///     only ever added at the end, so the file can be read while Fluint runs (<c>tail -f</c>), searched with
///     ordinary tools, and survives a crash up to the last complete line.
/// </summary>
/// <remarks>
///     A file and not the application database, for three reasons: the database is replaced by an empty one
///     when it is found damaged, and a record of what agents did should not vanish with it; a log must work
///     in a host that opened no database; and appending a line cannot fail on a schema. If the entries ever
///     need to be queried (per session, per user), a second implementation of <see cref="ICommandAuditLog" />
///     can write them to a table; nothing else changes.
/// </remarks>
public class FileCommandAuditLog : ICommandAuditLog
{
    public const string DefaultRelativePath = "logs/command-audit.jsonl";

    /// <summary>Arguments longer than this are cut: the log records what was asked, not a copy of the data.</summary>
    public const int MaxArgumentsLength = 4096;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,

        // The default encoder writes '+', '<' and quotes inside strings as \u codes, which is right for JSON
        // that ends up inside a web page and only makes a log file hard to read.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly Lock _gate = new();
    private bool _warned;

    /// <param name="configuration">Where a different path can be set. Optional, like the path itself.</param>
    public FileCommandAuditLog(IConfigurationManager configuration = null)
        : this(configuration?.Get<CommandGatewayConfiguration>()?.AuditLogPath)
    {
    }

    public FileCommandAuditLog(string path)
    {
        Path = System.IO.Path.GetFullPath(
            string.IsNullOrWhiteSpace(path) ? DefaultRelativePath : path, AppContext.BaseDirectory);
    }

    /// <summary>The absolute path of the log file.</summary>
    public string Path
    {
        get;
    }

    public void Record(CommandAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var arguments = entry.Arguments;
        if (arguments is { Length: > MaxArgumentsLength })
        {
            arguments = arguments[..MaxArgumentsLength] + "…";
        }

        var line = JsonSerializer.Serialize(new
        {
            time = entry.Time.UtcDateTime.ToString("O"),
            caller = entry.Caller.Name,
            kind = entry.Caller.Kind.ToString().ToLowerInvariant(),
            session = entry.Caller.Session,
            command = entry.Command,
            access = entry.Access?.ToString().ToLowerInvariant(),
            arguments,
            outcome = entry.Outcome.ToString().ToLowerInvariant(),
            status = entry.Status?.ToString().ToLowerInvariant(),
            error = entry.Error,
            ms = Math.Round(entry.DurationMilliseconds, 1)
        }, JsonOptions);

        try
        {
            // One writer at a time, so two entries never end up interleaved on one line.
            lock (_gate)
            {
                var created = !File.Exists(Path);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                File.AppendAllText(Path, line + "\n");

                // The log says what was done on this computer and with which arguments: for the owner only.
                if (created && !OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The command already ran; failing here would turn a full disk into a broken editor. Said once.
            if (!_warned)
            {
                _warned = true;
                ConsoleHelper.WriteWarning($"The command audit log \"{Path}\" could not be written: {e.Message}");
            }
        }
    }
}
