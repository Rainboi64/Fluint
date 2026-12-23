//
// PlainData.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Base;

/// <summary>
///     Turns the data a command of a swappable module returned into dictionaries, lists and simple values.
/// </summary>
/// <remarks>
///     Such data is usually an anonymous object, whose class lives in the module's DLL. JSON libraries remember
///     every class they have seen, so writing it out directly would keep the module in memory for good.
/// </remarks>
internal static class PlainData
{
    // Deeper than any sensible answer. Stops objects that refer to each other in a circle.
    private const int MaximumDepth = 32;

    public static CommandResult Detach(ICommand command, CommandResult result)
    {
        return result?.Data is null or string || !command.GetType().IsCollectible
            ? result
            : new CommandResult(result.Status, Convert(result.Data, 0), result.Message) { Image = result.Image };
    }

    private static object Convert(object value, int depth)
    {
        if (depth > MaximumDepth)
        {
            throw new InvalidOperationException("The command's data is nested too deeply, or refers to itself.");
        }

        switch (value)
        {
            case null:
                return null;
            case Enum:
                return value.ToString();
            case IDictionary dictionary:
                // Not Cast<DictionaryEntry>(): a Dictionary<,> hands out pairs of another type that way.
                var copy = new Dictionary<string, object>();
                foreach (DictionaryEntry entry in dictionary)
                {
                    copy.Add(entry.Key.ToString()!, Convert(entry.Value, depth + 1));
                }

                return copy;
            case IEnumerable list and not string:
                return list.Cast<object>().Select(item => Convert(item, depth + 1)).ToList();
        }

        var type = value.GetType();

        return type.IsCollectible
            ? type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.CanRead && property.GetIndexParameters().Length == 0)
                .ToDictionary(property => property.Name, property => Convert(property.GetValue(value), depth + 1))
            : value;
    }
}
