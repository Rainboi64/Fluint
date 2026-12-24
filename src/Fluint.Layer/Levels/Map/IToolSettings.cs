//
// IToolSettings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Values;

namespace Fluint.Layer.Levels.Map;

/// <summary>A tool that can be set up. While it is active, the panel "Details" shows its settings.</summary>
/// <remarks>
///     Implement it next to <see cref="IMapTool" />. Describe the settings with <see cref="ValueAttribute" /> on a record, keep that
///     in <see cref="MapState" />, and let <see cref="DescribedValues" /> do the reading and checking.
/// </remarks>
public interface IToolSettings
{
    /// <summary>What can be set at the moment, in the order of the panel. Leave out what has no meaning now.</summary>
    IReadOnlyList<ToolSetting> SettingsOf(IMapContext context);

    /// <returns>Null, or why it cannot be set to this, as a sentence.</returns>
    string? Set(IMapContext context, string name, string json);

    /// <summary>What to say below the settings, or null.</summary>
    string? ProblemOf(IMapContext context);
}

/// <param name="Info">What it is.</param>
/// <param name="Value">As JSON, or null for none.</param>
public readonly record struct ToolSetting(ValueInfo Info, string? Value);
