//
// LevelEdit.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.IO;
using System.Text;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Commands;

/// <summary>Runs operations and reports what they did. Shared by the two ways to hand them in.</summary>
public abstract class LevelEditCommand<TArguments>(LevelWorkspace? workspace, ILevelEditor? editor)
    : LevelCommand<TArguments>(workspace) where TArguments : class
{
    protected CommandResult Edit(string operations, string? label, bool details)
    {
        var result = Need(editor).ExecuteJson(Session, operations, label);
        return result.Ok
            ? Answer(details ? result : result.Brief(Level), result.Summary(Level))
            : Failed(result.Error!, result, result.FailedStep is { } step ? $"Nothing was changed: step {step} of the list (counted from 0) failed. " : "Nothing was changed. ");
    }
}

[Command(LevelEdit.Name, "Changes the current level. Takes operations as JSON: one object with \"op\" and its parameters, or a list, which " +
                       "is one undo step and happens completely or not at all. Example: " +
                       "{\"op\": \"create_box\", \"name\": \"crate\", \"min\": [0,0,0], \"max\": [1,1,1], \"material\": \"wood\"}. " +
                       "Objects are named by name or id; later steps can use names given by earlier ones. Metres; x east, y up, z south; degrees. " +
                       "See level-operations for what there is. Returns names, ids and counts; a group stands for what is in it.",
    Access = CommandAccess.Write)]
public sealed class LevelEdit(LevelWorkspace? workspace = null, ILevelEditor? editor = null)
    : LevelEditCommand<LevelEdit.Arguments>(workspace, editor)
{
    internal const string Name = "level-edit";

    /// <summary>What the parameter with the operations is called by callers.</summary>
    internal static readonly string OperationsName = CommandNaming.ToSnakeCase(nameof(Arguments.Operations));

    protected override CommandResult Execute(Arguments arguments)
    {
        return Edit(arguments.Operations, arguments.Label, arguments.Details);
    }

    public sealed class Arguments
    {
        [Parameter("One operation as an object, or a list of them.", Rest = true, Json = true)]
        public required string Operations
        {
            get;
            init;
        }

        [Parameter("What to call the undo step, for example \"roof\". Shown in the history. By name and before the operations on the console.")]
        public string? Label
        {
            get;
            init;
        }

        [Parameter("Return the full description of every object that was created or changed. Long.")]
        public bool Details
        {
            get;
            init;
        }
    }
}

[Command("level-run", "Changes the current level with the operations in a .json file of the project folder: the same as level-edit, from a file.",
    Access = CommandAccess.Write)]
public sealed class LevelRun(LevelWorkspace? workspace = null, ILevelEditor? editor = null, IVirtualFileSystem? project = null)
    : LevelEditCommand<LevelRun.Arguments>(workspace, editor)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var path = WithEnding(arguments.File, ".json", "house.json");
        using var text = new StreamReader(new MemoryStream(Need(project).Read(path)), Encoding.UTF8);
        return Edit(text.ReadToEnd(), arguments.Label ?? Path.GetFileNameWithoutExtension(path), arguments.Details);
    }

    public sealed class Arguments
    {
        [Parameter("File name relative to the project folder.")]
        public required string File
        {
            get;
            init;
        }

        [Parameter("What to call the undo step. The name of the file when left out.")]
        public string? Label
        {
            get;
            init;
        }

        [Parameter("Return the full description of every object that was created or changed. Long.")]
        public bool Details
        {
            get;
            init;
        }
    }
}
