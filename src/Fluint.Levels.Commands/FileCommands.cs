//
// FileCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Commands;

// Files for callers that nobody watches. What they cannot reach at all (other folders, names with a dot such as .git, the
// folders Fluint loads code from) is decided by IVirtualFileSystem for everybody. Here it is about what they may do with the
// rest: no file that a program would run, no open level behind somebody's back, and nothing that cannot be brought back.

/// <summary>What the file commands share.</summary>
public abstract class FileCommand<TArguments>(LevelWorkspace? workspace, IVirtualFileSystem? project)
    : LevelCommand<TArguments>(workspace) where TArguments : class
{
    protected IVirtualFileSystem Project => Need(project);

    protected FileEntry Existing(string path)
    {
        return Project.Find(path) ?? throw new LevelEditException("file_not_found", $"There is no \"{path}\" in the project.",
            "The command files lists what there is.");
    }

    /// <summary>The open levels whose file this is, or that are in this folder.</summary>
    protected IReadOnlyList<LevelDocument> OpenAt(string path)
    {
        return [.. Workspace.Documents.Where(level => level.Path != null && IsAt(level.Path, path))];
    }

    protected static bool IsAt(string file, string path)
    {
        return file == path || file.StartsWith(path + "/", StringComparison.Ordinal);
    }
}

[Command("files", "Lists the files of the project: levels, prefabs, textures.", Access = CommandAccess.Read)]
public sealed class FilesList(LevelWorkspace? workspace = null, IVirtualFileSystem? project = null)
    : FileCommand<FilesList.Arguments>(workspace, project)
{
    private const int Most = 300;

    protected override CommandResult Execute(Arguments arguments)
    {
        if (arguments.Folder != "" && !Existing(arguments.Folder).IsFolder)
        {
            throw new LevelEditException("not_a_folder", $"\"{arguments.Folder}\" is a file.", "Use file-read to see what is in it.");
        }

        // One more than is shown, to know whether there are more. Counting all of a large project would take long.
        var found = Entries(arguments.Folder, arguments.All).Take(Most + 1).ToList();
        var shown = found.Take(Most).Select(entry => entry.IsFolder ? entry.Path + "/" : $"{entry.Path}  {SizeOf(entry.Size)}").ToList();
        var more = found.Count > Most ? $"Only the first {Most} are shown. Name a folder to see less." : null;
        return Answer(new { Files = shown, More = more },
            TextFor($"{shown.Count} files and folders.", () => shown.Count == 0 ? "Nothing here." : string.Join('\n', more == null ? shown : [.. shown, more])));
    }

    private IEnumerable<FileEntry> Entries(string folder, bool all)
    {
        return Project.List(folder).SelectMany(entry => all && entry.IsFolder ? Entries(entry.Path, true).Prepend(entry) : [entry]);
    }

    private static string SizeOf(long bytes)
    {
        return bytes < 1000 ? $"{bytes} B" : bytes < 1_000_000 ? FormattableString.Invariant($"{bytes / 1e3:0.#} kB") : FormattableString.Invariant($"{bytes / 1e6:0.#} MB");
    }

    public sealed class Arguments
    {
        [Parameter("A folder of the project, such as \"textures\". The project itself when left out.")]
        public string Folder
        {
            get;
            init;
        } = "";

        [Parameter("Also list what is in the folders.")]
        public bool All
        {
            get;
            init;
        }
    }
}

[Command("file-read", "Shows a text file of the project, or a part of it. To know what is in a level, level-describe says it shorter.",
    Access = CommandAccess.Read)]
public sealed class FileRead(LevelWorkspace? workspace = null, IVirtualFileSystem? project = null)
    : FileCommand<FileRead.Arguments>(workspace, project)
{
    private const int MostCharacters = 50_000;
    private const long LargestFile = 50_000_000;

    protected override CommandResult Execute(Arguments arguments)
    {
        if (Existing(arguments.Path).Size > LargestFile)
        {
            throw new LevelEditException("too_large", $"\"{arguments.Path}\" is larger than {LargestFile / 1_000_000} MB.");
        }

        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(Project.Read(arguments.Path));
        }
        catch (DecoderFallbackException)
        {
            text = "\0";
        }

        if (text.Contains('\0'))
        {
            throw new LevelEditException("not_text", $"\"{arguments.Path}\" is not a text file.");
        }

        var lines = text.Split('\n');
        var total = lines.Length - (lines[^1] == "" ? 1 : 0); // A line end at the end of the file starts no new line.
        var part = new StringBuilder();
        var next = arguments.From;
        for (; next <= total && next < arguments.From + arguments.Lines && part.Length < MostCharacters; next++)
        {
            part.Append(lines[next - 1]).Append('\n');
        }

        var isCut = part.Length > MostCharacters;
        if (isCut)
        {
            part.Length = MostCharacters;
        }

        var note = (isCut ? $"Line {next - 1} is longer than what is shown. " : "")
                   + (next <= total ? $"There are {total} lines. Go on with from {next}." : "");
        return Answer(new { Text = part.ToString(), Lines = total, Note = note == "" ? null : note },
            TextFor($"Lines {arguments.From} to {next - 1} of {total}.", () => part + note));
    }

    public sealed class Arguments
    {
        [Parameter("The file, such as \"levels/house.level\".")]
        public required string Path
        {
            get;
            init;
        }

        [Parameter("The first line to show.", Minimum = 1)]
        public int From
        {
            get;
            init;
        } = 1;

        [Parameter("How many lines to show at most. Very long ones are cut earlier.", Minimum = 1, Maximum = 5000)]
        public int Lines
        {
            get;
            init;
        } = 500;
    }
}

[Command("file-write", "Writes a text file into the project: .level, .flow, .script, .prefab, .material, .json, .txt, .md or .csv. To change a level, level-edit is safer, and for a material material-set. " +
                       "What was there before goes to the trash.", Access = CommandAccess.Write)]
public sealed class FileWrite(LevelWorkspace? workspace = null, IVirtualFileSystem? project = null, ILevelDocuments? documents = null, IMaterials? materials = null,
    IFlowRunner? flows = null, IScriptRunner? scripts = null, IMaterialScripts? surfaces = null)
    : FileCommand<FileWrite.Arguments>(workspace, project)
{
    private const int MostCharacters = 5_000_000;

    // Data only: a .script is a drawing that only Fluint can run. A program or a library with a harmless name could be started by a person or by another program later.
    private static readonly string[] Endings =
        [LevelFiles.Extension, LevelFiles.PrefabExtension, FlowFiles.Extension, ScriptFiles.Extension, MaterialFiles.Extension, ".json", ".txt", ".md", ".csv"];

    protected override CommandResult Execute(Arguments arguments)
    {
        var path = arguments.Path;
        if (!Endings.Contains(Path.GetExtension(path), StringComparer.Ordinal))
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" is not a kind of file that can be written here.", $"It has to end in {string.Join(", ", Endings)}.");
        }

        if (arguments.Content.Length > MostCharacters)
        {
            throw new LevelEditException("too_large", $"The text has more than {MostCharacters} characters.");
        }

        var open = OpenAt(path);
        if (open.Any(level => level.IsModified))
        {
            throw new LevelEditException("unsaved_changes", $"\"{path}\" is open and has unsaved changes, which would be lost.",
                "Change it with level-edit, or save and close it first.");
        }

        CheckFree(Project, path, arguments.Overwrite);
        var kept = Project.Find(path) == null ? null : Project.Delete(path);
        try
        {
            Project.Write(path, Encoding.UTF8.GetBytes(arguments.Content));
        }
        catch (LevelEditException) when (kept != null)
        {
            Project.Move(kept, path);
            throw;
        }

        var notes = new List<string>();
        if (kept != null)
        {
            notes.Add($"The old one is {kept}; file-move brings it back.");
        }

        if (open.Count > 0)
        {
            notes.Add("The level is open. level-open with reload shows the new version.");
        }

        if (ProblemOf(path) is { } problem)
        {
            notes.Add($"But it cannot be {(FlowFiles.CanGrow(path) ? "run" : "opened")}: {problem}");
        }

        if (MaterialFiles.NameOf(path) is { } material)
        {
            notes.AddRange(materials?.Find(material)?.Problems ?? []);
            notes.AddRange(ProblemOf(path) == null ? (surfaces?.ProblemsOf(material) ?? []).Select(found => found.Message).Take(1) : []);
        }
        else if (MaterialFiles.IsMaterial(path))
        {
            notes.Add($"But it is not used: materials are in the folder {MaterialFiles.Folder}.");
        }

        return Answer(new { File = path, Notes = notes }, string.Join(' ', [$"Wrote {path}.", .. notes]));
    }

    // Said at once, while whoever wrote it still knows what they meant.
    private string? ProblemOf(string path)
    {
        try
        {
            if (LevelFiles.IsLevel(path) || LevelFiles.IsPrefab(path))
            {
                documents?.Open(path);
            }

            var problems = FlowFiles.IsFlow(path) ? flows?.Check(path) : ScriptFiles.IsScript(path) ? scripts?.Check(path) : null;
            return problems?.FirstOrDefault(problem => problem.IsError) is { } problem
                ? $"{(problem.Box.Length > 0 ? $"{problem.Box}: " : "")}{problem.Message}"
                : null;
        }
        catch (LevelEditException exception)
        {
            return exception.Message;
        }
    }

    public sealed class Arguments
    {
        [Parameter("The file, such as \"notes/ideas.md\". Missing folders are made.")]
        public required string Path
        {
            get;
            init;
        }

        [Parameter("The whole new content.", Rest = true)]
        public required string Content
        {
            get;
            init;
        }

        [Parameter("Replace a file that already exists.")]
        public bool Overwrite
        {
            get;
            init;
        }
    }
}

[Command("file-move", "Moves or renames a file or folder of the project, or brings one back from the trash. Never replaces anything. A prefab " +
                      "with copies in some level, or a material that is used, is only moved with break_links, because their links are not changed.", Access = CommandAccess.Write)]
public sealed class FileMove(LevelWorkspace? workspace = null, IVirtualFileSystem? project = null, ILevelLinks? links = null)
    : FileCommand<FileMove.Arguments>(workspace, project)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var (from, to) = (arguments.From, arguments.To);

        // Or a text file could be written first and then become a script.
        if (Path.GetExtension(from) != Path.GetExtension(to))
        {
            throw new LevelEditException("invalid_path", $"\"{to}\" has another ending than \"{from}\".", "The ending has to stay the same.");
        }

        if (!arguments.BreakLinks)
        {
            LinkCheck.Refuse(Need(links), from, false);
        }

        var open = OpenAt(from);
        Project.Move(from, to);
        foreach (var level in open)
        {
            level.Path = to + level.Path![from.Length..];
        }

        return Answer(new { File = to }, $"Moved {from} to {to}.");
    }

    public sealed class Arguments
    {
        [Parameter("The file or folder, or the place in the trash that file-delete answered with.")]
        public required string From
        {
            get;
            init;
        }

        [Parameter("Its new path, including the name.")]
        public required string To
        {
            get;
            init;
        }

        [Parameter("Move it although levels use it. Copies of a prefab then show a placeholder, and faces look as the name of their material suggests.")]
        public bool BreakLinks
        {
            get;
            init;
        }
    }
}

[Command("file-delete", "Moves a file or folder of the project to the trash, where it stays until a person empties it. A prefab with copies in some level, or a material that is used, is only deleted with break_links.", Access = CommandAccess.Write)]
public sealed class FileDelete(LevelWorkspace? workspace = null, IVirtualFileSystem? project = null, ILevelLinks? links = null)
    : FileCommand<FileDelete.Arguments>(workspace, project)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        if (OpenAt(arguments.Path) is [var open, ..])
        {
            throw new LevelEditException("file_in_use", $"The level {open.Path} is open.", "Close it first.");
        }

        if (!arguments.BreakLinks)
        {
            LinkCheck.Refuse(Need(links), arguments.Path, true);
        }

        var trash = Project.Delete(arguments.Path);
        return Answer(new { Trash = trash }, $"Deleted {arguments.Path}. It is now {trash}; file-move brings it back.");
    }

    public sealed class Arguments
    {
        [Parameter("The file or folder.")]
        public required string Path
        {
            get;
            init;
        }

        [Parameter("Delete it although levels use it. Copies of a prefab then show a placeholder, and faces look as the name of their material suggests.")]
        public bool BreakLinks
        {
            get;
            init;
        }
    }
}

[Command("folder-create", "Makes a folder in the project, and those around it. Nothing happens when it is there. Git does not keep empty ones.",
    Access = CommandAccess.Write)]
public sealed class FolderCreate(LevelWorkspace? workspace = null, IVirtualFileSystem? project = null)
    : FileCommand<FolderCreate.Arguments>(workspace, project)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Project.CreateFolder(arguments.Path);
        return Answer(new { Folder = arguments.Path }, $"Made the folder {arguments.Path}.");
    }

    public sealed class Arguments
    {
        [Parameter("The folder, such as \"textures/walls\".")]
        public required string Path
        {
            get;
            init;
        }
    }
}

// Dangerous, because it is the only file command after which nothing can be brought back.
[Command("trash-empty", "Removes everything in the trash of the project for good.", Access = CommandAccess.Dangerous)]
public sealed class TrashEmpty(LevelWorkspace? workspace = null, IVirtualFileSystem? project = null)
    : FileCommand<NoArguments>(workspace, project)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        var count = Project.EmptyTrash();
        return Answer(new { Removed = count }, count == 0 ? "The trash was empty." : $"Emptied the trash. {count} deletions can no longer be undone.");
    }
}

[Command("file-place", "Places a file of the project in the current level, as when it is dragged into a view: a prefab becomes a linked copy. " +
                       "It is one undo step.", Access = CommandAccess.Write)]
public sealed class FilePlace(ModulePacket packet, LevelWorkspace? workspace = null, IVirtualFileSystem? project = null, ILevelEditor? editor = null)
    : FileCommand<FilePlace.Arguments>(workspace, project)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        Existing(arguments.File);
        var operation = packet.GetInstances().OfType<IFilePlacer>().ToList().Place(arguments.File, RequiredVector("position", arguments.Position));
        var result = Need(editor).ExecuteJson(Session, operation.ToJsonString());
        return result.Ok ? Answer(result.Brief(Level), result.Summary(Level)) : Failed(result.Error!, result, "Nothing was changed. ");
    }

    public sealed class Arguments
    {
        [Parameter("The file, such as \"prefabs/door.prefab\".")]
        public required string File
        {
            get;
            init;
        }

        [Parameter("Where it goes: x (east), y (up), z (south), in metres. It snaps to your grid.")]
        public required float[] Position
        {
            get;
            init;
        }
    }
}
