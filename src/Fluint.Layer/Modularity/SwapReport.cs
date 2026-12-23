//
// SwapReport.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Text;

namespace Fluint.Layer.Modularity;

/// <summary>One module DLL as the loader sees it.</summary>
/// <param name="Name">The assembly name, such as <c>Fluint.Input.Base</c>.</param>
/// <param name="Level">What has to stop before it can be replaced.</param>
/// <param name="Reason">Why it has that level.</param>
/// <param name="Version">0 for the DLL that came with Fluint, otherwise the number of the build in the module store.</param>
public sealed record ModuleInfo(string Name, SwapLevel Level, string Reason, int Version);

/// <summary>Whether the DLL of a replaced module really left memory.</summary>
/// <param name="Module">The module that was replaced.</param>
/// <param name="Version">The version that should be gone.</param>
/// <param name="Collected">True once the garbage collector removed the old load context.</param>
/// <param name="LikelyHolders">
///     When it was not collected: what probably still refers to it. An educated guess, not a proof.
/// </param>
public sealed record UnloadStatus(string Module, int Version, bool Collected, IReadOnlyList<string> LikelyHolders);

/// <summary>What one swap did.</summary>
public sealed record SwapReport
{
    public required string Module
    {
        get;
        init;
    }

    /// <summary>The version before the swap. Null when the module was not loaded.</summary>
    public int? FromVersion
    {
        get;
        init;
    }

    /// <summary>The version that was asked for. Null when the module was removed.</summary>
    public int? ToVersion
    {
        get;
        init;
    }

    /// <summary>False means nothing changed: the old version is still running and <see cref="Error" /> says why.</summary>
    public bool Succeeded
    {
        get;
        init;
    }

    public string? Error
    {
        get;
        init;
    }

    /// <summary>Things that went less than perfectly but did not stop the swap.</summary>
    public IReadOnlyList<string> Warnings
    {
        get;
        init;
    } = [];

    /// <summary>How long calls into the module had to wait.</summary>
    public TimeSpan Pause
    {
        get;
        init;
    }

    /// <summary>How many component values were moved to the new version of their struct.</summary>
    public int MigratedComponents
    {
        get;
        init;
    }

    /// <summary>The old version's fate. Null when there was no old version or the swap failed.</summary>
    public UnloadStatus? Unload
    {
        get;
        init;
    }

    public override string ToString()
    {
        var text = new StringBuilder();

        if (!Succeeded)
        {
            text.Append($"{Module}: not swapped, still running {Name(FromVersion)}. {Error}");
        }
        else
        {
            text.Append($"{Module}: {Name(FromVersion)} -> {Name(ToVersion)}, paused {Pause.TotalMilliseconds:0.0} ms");

            if (MigratedComponents > 0)
            {
                text.Append($", {MigratedComponents} component value(s) moved");
            }

            if (Unload is not null)
            {
                text.Append(Unload.Collected ? ", old version unloaded" : ", OLD VERSION STILL IN MEMORY");
                foreach (var holder in Unload.LikelyHolders)
                {
                    text.Append($"\n  held by: {holder}");
                }
            }
        }

        foreach (var warning in Warnings)
        {
            text.Append($"\n  warning: {warning}");
        }

        return text.ToString();
    }

    private static string Name(int? version)
    {
        return version switch
        {
            null => "nothing",
            0 => "the version that came with Fluint",
            _ => $"version {version}"
        };
    }
}
