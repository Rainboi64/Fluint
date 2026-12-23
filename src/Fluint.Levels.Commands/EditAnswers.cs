//
// EditAnswers.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

/// <summary>How the result of an edit is told to a person. A program gets the whole <see cref="EditResult" />.</summary>
internal static class EditAnswers
{
    public static string Summary(this EditResult result)
    {
        var parts = new List<string>();
        Add("created", result.Created.Select(info => info.Name).ToList());
        Add("changed", result.Changed.Select(info => info.Name).ToList());
        Add("deleted", result.Deleted.Select(info => info.Name).ToList());
        var text = parts.Count == 0 ? "Nothing changed." : $"{result.Operation}: {string.Join("; ", parts)}.";
        return string.Join('\n', [text, .. result.Warnings.Select(warning => $"Warning: {warning}")]);

        void Add(string what, List<string> names)
        {
            if (names.Count > 0)
            {
                parts.Add($"{what} {string.Join(", ", names.Take(12))}{(names.Count > 12 ? $" and {names.Count - 12} more" : "")}");
            }
        }
    }
}
