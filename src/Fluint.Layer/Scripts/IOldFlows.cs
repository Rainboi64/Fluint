//
// IOldFlows.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Layer.Scripts;

/// <summary>Turns the <c>.flow</c> files that Fluint had before there were scripts into scripts.</summary>
/// <remarks>Nothing else in Fluint knows them any more. The old file always stays where it is.</remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IOldFlows : IModule
{
    /// <summary>Writes the script, and lets every living thing that grew from the flow grow from the script: in open levels as one undo step, in the others in their files.</summary>
    /// <param name="path">The flow, for example <c>flows/tree.flow</c>.</param>
    /// <param name="by">Who does it. In open levels it is a step of theirs.</param>
    /// <remarks>A script that was already made of this flow is left as it is, with all that was changed in it since.</remarks>
    /// <exception cref="LevelEditException">There is no such file, it is damaged, or it is only a part of other flows.</exception>
    OldFlowResult Convert(string path, CommandCaller by);
}

/// <param name="Flow">The old file. It is still there.</param>
/// <param name="Script">The new one.</param>
/// <param name="Problems">What could not be turned over, box by box. Empty when it does all that the flow did.</param>
/// <param name="Levels">The levels and prefabs whose living things grow from the script now.</param>
/// <param name="NotSaved">Those of them that are open. They have to be saved to stay so.</param>
public sealed record OldFlowResult(string Flow, string Script, IReadOnlyList<OldFlowProblem> Problems, IReadOnlyList<string> Levels, IReadOnlyList<string> NotSaved)
{
    /// <summary>Whether the script was made just now. Otherwise it was there from before.</summary>
    public bool IsNew
    {
        get;
        init;
    }
}

/// <param name="Box">The box of the old flow.</param>
/// <param name="Message">What is with it.</param>
public sealed record OldFlowProblem(string Box, string Message);

public static class OldFlowFiles
{
    public const string Folder = "flows";

    public const string Extension = ".flow";

    /// <summary>What to do with one, for messages.</summary>
    public const string Hint = "It is a flow from before there were scripts. script-from-flow turns it into a script and keeps the old file.";

    public static bool IsFlow(string path)
    {
        return path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The path for a name that somebody typed: <c>life</c> is <c>flows/life.flow</c>.</summary>
    public static string PathFor(string name)
    {
        name = name.Trim();
        return (name.Contains('/') ? "" : $"{Folder}/") + name + (IsFlow(name) ? "" : Extension);
    }

    public static string NameOf(string path)
    {
        return Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>All of them in the project.</summary>
    public static IEnumerable<FileEntry> In(IVirtualFileSystem project, string folder = "")
    {
        return project.List(folder).SelectMany(entry => entry.IsFolder ? In(project, entry.Path) : IsFlow(entry.Name) ? [entry] : []);
    }
}
