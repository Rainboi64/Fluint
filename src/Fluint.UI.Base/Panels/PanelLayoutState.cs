//
// PanelLayoutState.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Storage;
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <summary>Everything the person has decided about the layout. A change makes a new one, so undo only has to keep the old ones.</summary>
/// <param name="Current">The id of the workspace on the screen, or null as long as nobody chose one.</param>
/// <param name="Working">Workspaces that were changed since they were built in or saved.</param>
/// <param name="Saved">Workspaces of the person, as they were saved.</param>
internal sealed record PanelLayoutState(string? Current, ImmutableDictionary<string, PanelArrangement> Working,
    ImmutableDictionary<string, PanelArrangement> Saved)
{
    /// <summary>What copies of panels have noted since then, by workspace and by the id of the copy. Undo leaves it alone.</summary>
    public ImmutableDictionary<string, ImmutableDictionary<string, JsonElement>> Notes
    {
        get;
        init;
    } = ImmutableDictionary.Create<string, ImmutableDictionary<string, JsonElement>>(StringComparer.OrdinalIgnoreCase);

    public static PanelLayoutState Empty
    {
        get;
    } = new(null, ImmutableDictionary.Create<string, PanelArrangement>(StringComparer.OrdinalIgnoreCase),
        ImmutableDictionary.Create<string, PanelArrangement>(StringComparer.OrdinalIgnoreCase));
}

/// <summary>Keeps the layout in the database of the application.</summary>
internal sealed class PanelLayoutStore(IApplicationStorage? storage, ILogger? logger)
{
    public const string Scope = "editor.panels";
    public const string Key = "layout";

    // Higher when old layouts can no longer be read. They are then left out, and the built-in ones are shown.
    private const int Format = 1;

    private readonly JsonSerializerOptions _json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() } };

    public PanelLayoutState Read()
    {
        var state = PanelLayoutState.Empty;
        try
        {
            if (storage?.State.TryGet<JsonElement>(Scope, Key, out var stored) != true || stored.ValueKind != JsonValueKind.Object)
            {
                return state;
            }

            if (!stored.TryGetProperty("format", out var format) || !format.TryGetInt32(out var number) || number != Format)
            {
                logger?.Warning("[{0}] {1}", "Panels", "The stored layout is of another version of Fluint. The built-in one is used.");
                return state;
            }

            var current = stored.TryGetProperty("current", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() : null;
            return new PanelLayoutState(current, All(stored, "working"), All(stored, "saved")) { Notes = NotesIn(stored) };
        }
        catch (Exception exception)
        {
            // Nothing that is stored may keep the editor from opening.
            logger?.Warning("[{0}] {1}", "Panels", $"The stored layout cannot be read, so the built-in one is used. {exception.Message}");
            return state;
        }
    }

    public void Write(PanelLayoutState state)
    {
        try
        {
            storage?.State.Set(Scope, Key, JsonSerializer.SerializeToElement(new
            {
                format = Format, current = state.Current, working = state.Working, saved = state.Saved, notes = state.Notes
            }, _json));
        }
        catch (Exception exception)
        {
            logger?.Warning("[{0}] {1}", "Panels", $"The layout could not be saved. It stays as it is until Fluint is closed. {exception.Message}");
        }
    }

    private static ImmutableDictionary<string, ImmutableDictionary<string, JsonElement>> NotesIn(JsonElement stored)
    {
        var all = PanelLayoutState.Empty.Notes;
        if (!stored.TryGetProperty("notes", out var workspaces) || workspaces.ValueKind != JsonValueKind.Object)
        {
            return all; // Of a version that had none.
        }

        foreach (var workspace in workspaces.EnumerateObject().Where(one => one.Value.ValueKind == JsonValueKind.Object))
        {
            all = all.SetItem(workspace.Name, workspace.Value.EnumerateObject().ToImmutableDictionary(note => note.Name, note => note.Value.Clone()));
        }

        return all;
    }

    // One that is broken does not take the others with it.
    private ImmutableDictionary<string, PanelArrangement> All(JsonElement stored, string name)
    {
        var all = PanelLayoutState.Empty.Saved.ToBuilder();
        if (stored.TryGetProperty(name, out var entries) && entries.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in entries.EnumerateObject())
            {
                try
                {
                    if (PanelTree.Repaired(entry.Value.Deserialize<PanelArrangement>(_json)) is { } arrangement)
                    {
                        all[entry.Name] = arrangement;
                        continue;
                    }
                }
                catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
                {
                }

                logger?.Warning("[{0}] {1}", "Panels", $"The stored layout of \"{entry.Name}\" is broken and is left out.");
            }
        }

        return all.ToImmutable();
    }
}
