//
// IProjectScripts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Scripts;

/// <summary>Reads and checks the scripts of the project, with the functions that they use of each other.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IProjectScripts : IModule
{
    /// <summary>The boxes that every script can have, and the functions of all scripts, which are called by their file: <c>materials/patterns.script:Bricks</c>.</summary>
    IReadOnlyList<ScriptBoxInfo> GetBoxes();

    /// <exception cref="LevelEditException">There is no such script, or it is damaged.</exception>
    ScriptDocument Load(string path);

    /// <summary>Everything that is wrong with a script, also what a graphics card cannot do.</summary>
    /// <param name="path">Where it is, or will be.</param>
    /// <param name="script">What it consists of, or null for what is in the file.</param>
    /// <exception cref="LevelEditException">There is no such script, or it is damaged.</exception>
    IReadOnlyList<ScriptProblem> Check(string path, ScriptDocument? script = null);

    /// <summary>What is known about a script that is being drawn, also when there are mistakes in it.</summary>
    ScriptReading Read(string path, ScriptDocument script);
}
