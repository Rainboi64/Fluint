//
// ScriptShaders.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Shaders;

/// <summary>Writes the surfaces of scripts as shaders.</summary>
public sealed class ScriptShaders : IScriptShaders
{
    public ScriptShader? Compile(CheckedScript script, out IReadOnlyList<ScriptProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(script);
        return script.Surface < 0 ? throw new ArgumentException($"\"{script.Path}\" has no surface.", nameof(script)) : new SurfaceWriter(script).Write(out problems);
    }
}
