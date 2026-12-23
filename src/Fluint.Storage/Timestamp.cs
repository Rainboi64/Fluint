//
// Timestamp.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;

namespace Fluint.Storage;

/// <summary>
///     Times are stored as ISO 8601 text in UTC, e.g. <c>2026-12-23T10:15:00.0000000+00:00</c>. SQLite has no
///     date type; this form is readable in any SQLite browser and sorts correctly as plain text.
/// </summary>
internal static class Timestamp
{
    public static string Format(DateTimeOffset time)
    {
        return time.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    }

    public static DateTimeOffset Parse(string text)
    {
        return DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    }
}
