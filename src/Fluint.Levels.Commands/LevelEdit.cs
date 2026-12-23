//
// LevelEdit.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

/// <summary>Runs operations and reports what they did. Shared by the two ways to hand them in.</summary>
public abstract class LevelEditCommand<TArguments>(LevelWorkspace? workspace, ILevelEditor? editor)
    : LevelCommand<TArguments>(workspace) where TArguments : class
{
    protected CommandResult Edit(string operations)
    {
        var result = Need(editor).ExecuteJson(Session, operations);
        return result.Ok
            ? Answer(result, result.Summary())
            : Failed(result.Error!, result, result.FailedStep is { } step ? $"Nothing was changed: step {step} of the list (counted from 0) failed. " : "Nothing was changed. ");
    }
}

[Command("level-edit", "Changes the current level. Takes operations as JSON: one object with \"op\" and its parameters, or a list, which " +
                       "is one undo step and happens completely or not at all. Example: " +
                       "{\"op\": \"create_box\", \"name\": \"crate\", \"min\": [0,0,0], \"max\": [1,1,1], \"material\": \"wood\"}. " +
                       "Objects are named by name or id; later steps can use names given by earlier ones. Metres; x east, y up, z south; degrees. " +
                       "See level-operations for what there is. Returns the created and changed objects with ids.",
    Access = CommandAccess.Write)]
public sealed class LevelEdit(LevelWorkspace? workspace = null, ILevelEditor? editor = null)
    : LevelEditCommand<LevelEdit.Arguments>(workspace, editor)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return Edit(arguments.Operations);
    }

    public sealed class Arguments
    {
        [Parameter("One operation as an object, or a list of them.", Rest = true, Json = true)]
        public required string Operations
        {
            get;
            init;
        }
    }
}

[Command("level-run", "Changes the current level with the operations in a .json file of the project folder: the same as level-edit, from a file.",
    Access = CommandAccess.Write)]
public sealed class LevelRun(LevelWorkspace? workspace = null, ILevelEditor? editor = null, ILevelPaths? paths = null)
    : LevelEditCommand<LevelRun.Arguments>(workspace, editor)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var path = Need(paths).Resolve(Workspace.ProjectFolder, arguments.File, ".json");
        string operations;
        try
        {
            operations = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new LevelEditException("file_error", $"{path} cannot be read: {exception.Message}");
        }

        return Edit(operations);
    }

    public sealed class Arguments
    {
        [Parameter("File name relative to the project folder.")]
        public required string File
        {
            get;
            init;
        }
    }
}
