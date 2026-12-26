//
// PageStorage.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fluint.Layer.Storage;

namespace Fluint.Browser;

/// <summary>What Fluint remembers between two visits, such as where the panels are. A page has no database, so the browser keeps it.</summary>
internal sealed class PageStorage(IStateStore states) : IApplicationStorage
{
    private const string Missing = "A page has no database for this.";

    public IStateStore State => states;

    public IModuleOverrides ModuleOverrides
    {
        get;
    } = new NoOverrides();

    public IConsoleHistory ConsoleHistory => throw new NotSupportedException(Missing);

    public IModuleHistory ModuleHistory => throw new NotSupportedException(Missing);

    public IWorkStore Work => throw new NotSupportedException(Missing);

    public IWorkStore TemporaryWork => throw new NotSupportedException(Missing);

    // Every module of a page is part of the program.
    private sealed class NoOverrides : IModuleOverrides
    {
        public bool IsAssemblyDisabled(string assemblyName) => false;

        public void SetAssemblyDisabled(string assemblyName, bool disabled) => throw new NotSupportedException(Missing);

        public void SetImplementationDisabled(string implementation, bool disabled) => throw new NotSupportedException(Missing);

        public string? GetPreferredImplementation(string abstraction) => null;

        public void SetPreferredImplementation(string abstraction, string implementation) => throw new NotSupportedException(Missing);

        public bool ClearPreferredImplementation(string abstraction) => false;

        public ModuleOverrideSet Snapshot() => ModuleOverrideSet.Empty;
    }
}

/// <summary>One value for each scope and key, as JSON.</summary>
/// <param name="stored">What was kept the last time, or nothing. What cannot be read is as if it was not there.</param>
/// <param name="keep">Keeps everything for the next time.</param>
internal sealed class PageStates(string? stored, Action<string> keep) : IStateStore
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, Converters = { new JsonStringEnumConverter() } };

    private readonly SortedDictionary<string, Kept> _all = Read(stored);

    public bool TryGet<T>(string scope, string key, out T value)
    {
        value = default!;
        try
        {
            if (!_all.TryGetValue(NameOf(scope, key), out var kept))
            {
                return false;
            }

            value = kept.Value.Deserialize<T>(Json)!;
            return true;
        }
        catch (JsonException)
        {
            return false; // Of a version that kept something else there.
        }
    }

    public T Get<T>(string scope, string key, T fallback)
    {
        return TryGet<T>(scope, key, out var value) ? value : fallback;
    }

    public void Set<T>(string scope, string key, T value)
    {
        _all[NameOf(scope, key)] = new Kept(JsonSerializer.SerializeToElement(value, Json), DateTimeOffset.UtcNow);
        Keep();
    }

    public bool Remove(string scope, string key)
    {
        var wasThere = _all.Remove(NameOf(scope, key));
        if (wasThere)
        {
            Keep();
        }

        return wasThere;
    }

    public IReadOnlyList<string> Keys(string scope)
    {
        var start = NameOf(scope, "");
        return [.. _all.Keys.Where(name => name.StartsWith(start, StringComparison.Ordinal)).Select(name => name[start.Length..])];
    }

    public DateTimeOffset? UpdatedAt(string scope, string key)
    {
        return _all.TryGetValue(NameOf(scope, key), out var kept) ? kept.At : null;
    }

    private void Keep()
    {
        keep(JsonSerializer.Serialize(_all, Json));
    }

    private static string NameOf(string scope, string key)
    {
        return $"{scope}\n{key}";
    }

    private static SortedDictionary<string, Kept> Read(string? stored)
    {
        try
        {
            return new SortedDictionary<string, Kept>(string.IsNullOrEmpty(stored) ? [] : JsonSerializer.Deserialize<Dictionary<string, Kept>>(stored, Json) ?? [], StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new SortedDictionary<string, Kept>(StringComparer.Ordinal);
        }
    }

    internal sealed record Kept(JsonElement Value, DateTimeOffset At);
}
