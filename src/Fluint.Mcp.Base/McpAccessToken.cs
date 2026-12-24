//
// McpAccessToken.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Fluint.Mcp.Base;

/// <summary>
///     The secret a client must present to use the MCP server (a "bearer token": whoever bears it is let in).
///     It is made once per install from random bytes and kept in a file only the current user can read.
/// </summary>
/// <remarks>
///     Listening on 127.0.0.1 keeps other computers out, but not other programs on this computer: every
///     local process, and every web page open in a browser here, can reach a loopback port. The token is what
///     separates "a program the user gave the token to" from all of those.
/// </remarks>
public sealed class McpAccessToken
{
    public const string FileName = "mcp-token";

    private readonly byte[] _bytes;

    private McpAccessToken(string value, string path)
    {
        Value = value;
        Path = path;
        _bytes = Encoding.UTF8.GetBytes(value);
    }

    public string Value
    {
        get;
    }

    /// <summary>The absolute path of the file the token is stored in.</summary>
    public string Path
    {
        get;
    }

    public static string DefaultPath => System.IO.Path.Combine(AppContext.BaseDirectory, FileName);

    /// <summary>
    ///     Reads the token from <paramref name="path" />, or creates the file with a new token when it does
    ///     not exist (or is empty).
    /// </summary>
    public static McpAccessToken LoadOrCreate(string path = null)
    {
        path = System.IO.Path.GetFullPath(path ?? DefaultPath);

        if (File.Exists(path))
        {
            var existing = File.ReadAllText(path).Trim();

            if (existing.Length >= 32)
            {
                Protect(path);
                return new McpAccessToken(existing, path);
            }
        }

        var value = NewValue();

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);

        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };

        if (!OperatingSystem.IsWindows())
        {
            // Created with these permissions, so there is no moment at which others could read it.
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var stream = new FileStream(path, options))
        {
            stream.Write(Encoding.UTF8.GetBytes(value + "\n"));
        }

        Protect(path);
        return new McpAccessToken(value, path);
    }

    /// <summary>A new one that is in no file.</summary>
    public static McpAccessToken Create()
    {
        return new McpAccessToken(NewValue(), null);
    }

    // 32 bytes from the operating system's cryptographic generator: 256 bits nobody can guess.
    // (System.Random is predictable and must never be used for secrets.)
    private static string NewValue()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>
    ///     Whether <paramref name="presented" /> is the token. The comparison takes the same time whether the
    ///     first or the last character is wrong: with an ordinary comparison, which stops at the first
    ///     difference, an attacker could measure response times and guess the token one character at a time.
    /// </summary>
    public bool Matches(string presented)
    {
        return presented is not null
               && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presented), _bytes);
    }

    // On Unix: owner may read and write, nobody else anything (mode 600). On Windows the file inherits the
    // permissions of its folder, which for a per-user install is the user's own.
    private static void Protect(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}
