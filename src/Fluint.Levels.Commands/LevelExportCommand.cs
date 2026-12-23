//
// LevelExportCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.IO;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

[Command("level-export", "Exports the current level for another engine, into the folder \"exports\" of the project. " +
                         "glb is the usual choice; it has everything in one file, and entities keep their properties as glTF extras.",
    Access = CommandAccess.Write)]
public sealed class LevelExportCommand(LevelWorkspace? workspace = null, ILevelExport? export = null, ILevelPaths? paths = null)
    : LevelCommand<LevelExportCommand.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var folder = Path.Combine(Workspace.ProjectFolder, "exports");
        var result = Need(export).Export(Level, arguments.Format, new LevelExportOptions(arguments.Name, arguments.IncludeHidden, arguments.Triangulate));

        // An exporter can come from any module, so the names it chose are checked like a caller's.
        var files = result.Files.Select(file => (Path: Need(paths).Resolve(folder, file.Name), file.Content)).ToList();
        foreach (var (path, _) in files)
        {
            ProjectFiles.CheckFree(path, arguments.Overwrite);
        }

        foreach (var (path, content) in files)
        {
            ProjectFiles.Write(path, content);
        }

        var names = files.Select(file => Path.GetRelativePath(Workspace.ProjectFolder, file.Path)).ToList();
        return Answer(new { Files = names, folder, result.Warnings },
            string.Join('\n', [$"Wrote {string.Join(", ", names)} in {Workspace.ProjectFolder}.", .. result.Warnings]));
    }

    public sealed class Arguments
    {
        [Parameter("glb, gltf or obj, or a format that another module adds. A wrong one is answered with the list.")]
        public string Format
        {
            get;
            init;
        } = "glb";

        [Parameter("Name of the files, without an ending.")]
        public string Name
        {
            get;
            init;
        } = "level";

        [Parameter("Export hidden objects too.")]
        public bool IncludeHidden
        {
            get;
            init;
        }

        [Parameter("Cut every face into triangles. Otherwise obj keeps every face whole, except those with a hole in them. glb and gltf always hold triangles.")]
        public bool Triangulate
        {
            get;
            init;
        }

        [Parameter("Replace files that already exist.")]
        public bool Overwrite
        {
            get;
            init;
        }
    }
}
