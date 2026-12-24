//
// PanelId.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace Fluint.Layer.UI.Panels;

/// <summary>What the id of an open panel is made of: <c>map.view</c>, <c>map.view#2</c>, or <c>map.view#2:front</c>.</summary>
/// <remarks>
///     The first copy of a panel has the id of the panel itself, so for panels that can only be open once nothing is different. The variant
///     says what a copy shows when it is opened. It is for arrangements written by hand and for commands: an open panel keeps what it
///     shows as <see cref="PanelArrangement.States" />, and never in its id.
/// </remarks>
/// <param name="Panel">The <see cref="IEditorPanel.Id" />.</param>
/// <param name="Number">Which copy, from 1. It is 0 when only a variant is named, which means any copy that shows it.</param>
/// <param name="Variant">The <see cref="PanelVariant.Id" />, or null.</param>
public readonly record struct PanelId(string Panel, int Number = 1, string? Variant = null)
{
    /// <summary>The id without the variant.</summary>
    public string Copy => Number > 1 ? $"{Panel}#{Number.ToString(CultureInfo.InvariantCulture)}" : Panel;

    public static PanelId Parse(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        string? variant = null;
        if (id.IndexOf(':') is > 0 and var colon)
        {
            (id, variant) = (id[..colon], id[(colon + 1)..]);
        }

        return id.LastIndexOf('#') is > 0 and var sign && int.TryParse(id[(sign + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            ? new PanelId(id[..sign], number, variant)
            : new PanelId(id, variant == null ? 1 : 0, variant);
    }

    /// <summary>The panel that an open copy is one of.</summary>
    public static string PanelOf(string id)
    {
        return Parse(id).Panel;
    }

    public override string ToString()
    {
        return Variant == null ? Copy : Number == 0 ? $"{Panel}:{Variant}" : $"{Panel}#{Number.ToString(CultureInfo.InvariantCulture)}:{Variant}";
    }
}

/// <summary>One of the things that a panel can show, for the menu in which the person chooses what a place shows.</summary>
/// <param name="Id">Unique in the panel and never translated: <c>front</c>.</param>
/// <param name="Title">What the person sees.</param>
/// <param name="State">What of <see cref="PanelArrangement.States" /> makes a copy show this. Whatever else is in the state of a copy stays.</param>
public sealed record PanelVariant(string Id, string Title, JsonElement State)
{
    /// <summary>Whether a copy with this state shows it.</summary>
    public bool IsIn(JsonElement? state)
    {
        if (state is not { ValueKind: JsonValueKind.Object } all || State.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var part in State.EnumerateObject())
        {
            if (!all.TryGetProperty(part.Name, out var value) || !JsonElement.DeepEquals(value, part.Value))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A state that shows this, with whatever else was in the one before.</summary>
    public JsonElement In(JsonElement? state)
    {
        var all = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var from in new[] { state, State })
        {
            if (from is { ValueKind: JsonValueKind.Object } parts)
            {
                foreach (var part in parts.EnumerateObject())
                {
                    all[part.Name] = part.Value;
                }
            }
        }

        return JsonSerializer.SerializeToElement(all);
    }
}
