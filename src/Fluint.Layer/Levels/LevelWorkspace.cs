//
// LevelWorkspace.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels.Keeping;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Panels;

namespace Fluint.Layer.Levels;

/// <summary>
///     What is open in this program: the list of documents, the current one, and the folder of the project.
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
    ///     The folder of the project, as an absolute path. Read and write its files through
    ///     <see cref="VirtualFileSystem.IVirtualFileSystem" />, which applies the rules; this is for showing where they are.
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

    /// <summary>The materials of the project. Read them through <see cref="IMaterials" />, which follows the files.</summary>
    public MaterialLibrary Materials
    {
        get;
    } = new();

    /// <summary>The images of those materials. Read them through <see cref="IMaterialImages" />.</summary>
    public MaterialImageLibrary MaterialImages
    {
        get;
    } = new();

    /// <summary>What the scripts among those materials were compiled to. Read it through <see cref="IMaterialScripts" />.</summary>
    public MaterialScriptLibrary MaterialScripts
    {
        get;
    } = new();

    /// <summary>The chats with AI agents. Change them through <see cref="IChats" />.</summary>
    public ChatWorld Chats
    {
        get;
    } = new();

    /// <summary>The scripts that are open for drawing. Change them through <see cref="IScriptEditor" />.</summary>
    public ScriptDesk Scripts
    {
        get;
    } = new();

    /// <summary>Where the person has selected something last, which is what the Details panel shows.</summary>
    public SelectionDesk Selection
    {
        get;
    } = new();

    /// <summary>Whether the person still has to choose what to work on.</summary>
    public StartDesk Start
    {
        get;
    } = new();

    /// <summary>The copies of what is not saved. Ask <see cref="IKeptWork" />.</summary>
    public KeptDesk Kept
    {
        get;
    } = new();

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

    /// <summary>The session in which a command works for its caller. For the person at the screen it is the one of the editor.</summary>
    public LevelSession SessionFor(LevelDocument document, CommandCaller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.IsAtScreen ? Map.SessionIn(document)
            : SessionFor(document, caller.ToString(), caller.Kind == CommandCallerKind.Agent ? LevelUserKind.Agent : LevelUserKind.Console);
    }

    /// <summary>The session of a user in a document, opened when there is none yet.</summary>
    public static LevelSession SessionFor(LevelDocument document, string user, LevelUserKind kind)
    {
        // The editor asks for the person's session dozens of times in every frame, so this leaves nothing behind.
        var sessions = document.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        {
            if (sessions[i].Kind == kind && sessions[i].User == user)
            {
                return sessions[i];
            }
        }

        return document.OpenSession(user, kind);
    }
}
