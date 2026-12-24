//
// Invitations.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Fluint.Layer.Levels;

namespace Fluint.Multiplayer;

internal enum CodeAnswer
{
    Right,
    Wrong,

    /// <summary>Too many wrong ones came lately, so this one was not even looked at.</summary>
    NotNow
}

/// <summary>The secret that lets somebody in. Used from several threads.</summary>
internal sealed class JoinCode(Func<long> now)
{
    // Without 0, 1, I and O, which look like others.
    private const string Letters = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const int Length = 10; // 50 bits.

    private readonly Lock _gate = new();
    private readonly Queue<long> _wrong = [];

    public string Value
    {
        get;
        private set;
    } = Draw();

    public void Renew()
    {
        lock (_gate)
        {
            Value = Draw();
        }
    }

    public CodeAnswer Try(string code)
    {
        lock (_gate)
        {
            while (_wrong.TryPeek(out var time) && now() - time >= Limits.WrongCodesSeconds * 1000)
            {
                _wrong.Dequeue();
            }

            if (_wrong.Count >= Limits.WrongCodes)
            {
                return CodeAnswer.NotNow;
            }

            // The time this takes does not tell how much of the code was right.
            if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Plain(code)), Encoding.UTF8.GetBytes(Plain(Value))))
            {
                return CodeAnswer.Right;
            }

            _wrong.Enqueue(now());
            return CodeAnswer.Wrong;
        }
    }

    private static string Plain(string code)
    {
        return code.Replace("-", "", StringComparison.Ordinal).ToUpperInvariant();
    }

    private static string Draw()
    {
        return RandomNumberGenerator.GetString(Letters, Length).Insert(Length / 2, "-");
    }
}

internal static class Invitation
{
    public static string Write(string address, string code)
    {
        return $"{address}/{code}";
    }

    public static bool TryRead(string? text, [NotNullWhen(true)] out string? address, [NotNullWhen(true)] out string? code)
    {
        var parts = text?.Trim().Split('/');
        (address, code) = parts is [{ Length: > 0 and < 100 } where, { Length: > 0 and < 40 } secret] ? (where, secret) : (null, null);
        return address != null && code != null;
    }
}

internal static class PersonNames
{
    /// <summary>A name that is safe to show, or null when nothing is left of it.</summary>
    public static string? Clean(string? name)
    {
        // Letters of all languages, but nothing that turns text around or pretends to be Fluint.
        var kept = string.Concat((name ?? "").Take(200).Where(letter => char.IsLetterOrDigit(letter) || letter is ' ' or '-' or '_' or '.')).Trim();
        kept = kept.Length > Limits.PersonLength ? kept[..Limits.PersonLength].Trim() : kept;
        return kept.Length == 0 ? null : kept;
    }

    public static string Require(string name)
    {
        return Clean(name) ?? throw new LevelEditException("invalid_name", "This cannot be the name of a person.", "Use letters and digits.");
    }

    public static string Unique(string name, IEnumerable<string> taken)
    {
        var others = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return !others.Contains(name) ? name : Enumerable.Range(2, others.Count + 1).Select(number => $"{name} {number}").First(free => !others.Contains(free));
    }
}
