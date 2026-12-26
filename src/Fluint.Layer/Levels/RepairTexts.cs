//
// RepairTexts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;

namespace Fluint.Layer.Levels;

/// <summary>What commands say about the repairs of a problem.</summary>
public static class RepairTexts
{
    /// <summary>The sentence after the message of a problem, with a space in front. Empty without repairs.</summary>
    public static string For(LevelFinding finding, IReadOnlyList<LevelRepair> repairs)
    {
        return repairs.Count == 0 ? "" : $" level-repair {finding.Code} can repair it: {string.Join(", ", repairs.Select(repair => $"{repair.Id} (\"{repair.Title}\")"))}.";
    }
}
