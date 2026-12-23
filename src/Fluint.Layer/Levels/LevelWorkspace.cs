//
// LevelWorkspace.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Layer.Levels.Map;

namespace Fluint.Layer.Levels;

/// <summary>
///     What is open in this program: the list of documents, the current one, and the folder files may be written to.
/// </summary>
/// <remarks>
///     The host creates one, registers it with <c>ModuleCollection.AddInstance</c>, and keeps it for as long as the
///     program runs. That is what makes the modules replaceable: a new command or editor module asks the container
///     for the workspace and finds every open document where the old one left it. It is plain data and calls no
///     module.
/// </remarks>
public sealed class LevelWorkspace
{
    /// <param name="projectFolder">See <see cref="ProjectFolder" />. It does not have to exist yet.</param>
    public LevelWorkspace(string projectFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectFolder);
        ProjectFolder = Path.GetFullPath(projectFolder);
    }

    /// <summary>
    ///     The only folder that commands may read and write files in, as an absolute path.
    ///     <see cref="ILevelPaths" /> applies the rule.
    /// </summary>
    public string ProjectFolder
    {
        get;
        set;
    }

    public List<LevelDocument> Documents
    {
        get;
    } = [];

    /// <summary>The document commands work on when they do not say which.</summary>
    public LevelDocument? Current
    {
        get;
        set;
    }

    /// <summary>How the map editor is set up, whether or not one is on screen.</summary>
    public MapState Map
    {
        get;
    } = new();

    /// <summary>The session of a user in a document, opened when there is none yet.</summary>
    public static LevelSession SessionFor(LevelDocument document, string user, LevelUserKind kind)
    {
        return document.Sessions.FirstOrDefault(session => session.User == user && session.Kind == kind)
               ?? document.OpenSession(user, kind);
    }
}

/// <summary>Turns paths that a command or an agent gives into real ones, without letting them leave a folder.</summary>
/// <remarks>
///     A service and not part of <see cref="LevelWorkspace" />, so that a gap in the rules can be closed in a running
///     program.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelPaths : IModule
{
    /// <summary>The absolute path for a path given relative to <paramref name="folder" />.</summary>
    /// <param name="folder">Usually <see cref="LevelWorkspace.ProjectFolder" />.</param>
    /// <param name="relativePath">For example <c>exports/arena.glb</c>.</param>
    /// <param name="extensions">The allowed endings with their dot. None given means any.</param>
    /// <exception cref="LevelEditException">The path leaves the folder or has another ending.</exception>
    string Resolve(string folder, string relativePath, params string[] extensions);
}
