//
// MaterialScriptLibrary.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Fluint.Layer.Playing;

namespace Fluint.Layer.Levels.Materials;

/// <summary>
///     What the scripts of materials were last compiled to. Kept by the host and not in a module, as <see cref="MaterialLibrary" />
///     is, so that nothing disappears from the screen while a compiler is replaced; used by <see cref="IMaterialScripts" /> only, and
///     only with <see cref="Gate" /> taken.
/// </summary>
public sealed class MaterialScriptLibrary
{
    public Lock Gate
    {
        get;
    } = new();

    /// <summary>By the name of the material.</summary>
    public Dictionary<string, KnownScript> Entries
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>See <see cref="IMaterialScripts.Version" />.</summary>
    public long Version
    {
        get;
        set;
    }
}

/// <param name="Key">What it was made of: a fingerprint of the script, of all it uses, and of the settings.</param>
/// <param name="Script">The newest version that worked, or null.</param>
/// <param name="Problems">What is wrong with the version that <paramref name="Key" /> stands for.</param>
public sealed record KnownScript(string Key, MaterialScript? Script, IReadOnlyList<ScriptProblem> Problems);
