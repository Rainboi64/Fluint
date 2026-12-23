//
// LevelNames.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Levels;

/// <summary>The habit of starting the names of a group's members with the group's name: <c>hall.north</c> in <c>hall</c>.</summary>
public static class LevelNames
{
    /// <summary>
    ///     What a member should be called after its group got another name. Null when the member's name does not start
    ///     with the group's, so that it has nothing to follow.
    /// </summary>
    /// <example><c>InStep("hall.north", "hall", "lobby")</c> is <c>lobby.north</c>.</example>
    public static string? InStep(string member, string oldGroup, string newGroup)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(oldGroup);

        // "hallway" has nothing to do with "hall".
        return member.Length > oldGroup.Length && member.StartsWith(oldGroup, StringComparison.Ordinal)
                                               && !char.IsLetterOrDigit(member[oldGroup.Length])
            ? newGroup + member[oldGroup.Length..]
            : null;
    }
}
