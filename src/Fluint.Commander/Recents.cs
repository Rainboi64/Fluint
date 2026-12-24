//
// Recents.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Storage;

namespace Fluint.Commander;

/// <summary>What was chosen last in each project. On this computer, where the layout of the panels is too, and never in a level.</summary>
internal sealed class Recents(IApplicationStorage? storage, ILogger? logger)
{
    public const string Scope = "editor.commander";

    /// <summary>How many are remembered. More than are shown, because what is further back still comes first in a search.</summary>
    private const int Most = 60;

    private IReadOnlyList<Entry> _entries = [];
    private string? _project;

    /// <summary>The last one first.</summary>
    public IReadOnlyList<Entry> Of(string project)
    {
        if (_project != project)
        {
            (_project, _entries) = (project, Read(project));
        }

        return _entries;
    }

    public void Add(string project, string source, string id)
    {
        var entry = new Entry(source, id);
        _entries = [entry, .. Of(project).Where(other => other != entry).Take(Most - 1)];
        try
        {
            storage?.State.Set(Scope, project, _entries.Select(one => new[] { one.Source, one.Id }).ToArray());
        }
        catch (Exception exception)
        {
            logger?.Warning("[{0}] {1}", "Commander", $"What was used last could not be saved. {exception.Message}");
        }
    }

    private IReadOnlyList<Entry> Read(string project)
    {
        try
        {
            return storage?.State.TryGet<JsonElement>(Scope, project, out var stored) == true && stored.ValueKind == JsonValueKind.Array
                ? [.. stored.EnumerateArray().Where(pair => pair.ValueKind == JsonValueKind.Array && pair.GetArrayLength() == 2).Select(pair => new Entry(pair[0].GetString() ?? "", pair[1].GetString() ?? "")).Take(Most)]
                : [];
        }
        catch (Exception exception)
        {
            // Nothing that is stored may keep the box from opening.
            logger?.Warning("[{0}] {1}", "Commander", $"What was used last cannot be read. {exception.Message}");
            return [];
        }
    }

    internal sealed record Entry(string Source, string Id);
}
