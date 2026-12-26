//
// LevelOperations.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Levels;

/// <summary>A level that is kept as the operations that build it, as most samples are.</summary>
public static class LevelOperations
{
    /// <summary>What the file is called in a project that has such a level instead of a finished one.</summary>
    public const string FileName = "operations.json";

    /// <summary>Builds it. Nobody has done anything yet that could be lost, so it counts as saved.</summary>
    /// <param name="documents">Creates the level.</param>
    /// <param name="editor">Runs the operations.</param>
    /// <param name="operations">As <see cref="ILevelEditor.ExecuteJson" /> takes them.</param>
    /// <exception cref="LevelEditException">One of them does not work.</exception>
    public static LevelDocument Build(ILevelDocuments documents, ILevelEditor editor, string operations)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(editor);
        var level = documents.Create();
        var session = level.OpenSession("sample");
        session.Grid = session.Grid with { Snap = false }; // The numbers are meant as they are.
        var made = editor.ExecuteJson(session, operations);
        level.CloseSession(session); // Or the person would see somebody else in their level.
        level.SavedRevision = level.Revision;
        return made.Ok ? level : throw new LevelEditException("operations", made.Error?.Message ?? "The level cannot be built.", made.Error?.Hint);
    }
}
