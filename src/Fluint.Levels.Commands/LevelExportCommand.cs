//
// LevelExportCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Commands;

[Command("level-export", "Exports the current level for another engine, into the folder \"exports\" of the project. " +
                         "glb is the usual choice; it has everything in one file, and entities keep their properties as glTF extras.",
    Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public sealed class LevelExportCommand(LevelWorkspace? workspace = null, ILevelExport? export = null, IVirtualFileSystem? project = null, IPrefabs? prefabs = null,
    IMaterialImages? images = null, IMainThreadDispatcher? dispatcher = null, IMaterialScripts? scripts = null)
    : LevelCommand<LevelExportCommand.Arguments>(workspace, prefabs, dispatcher)
{
    protected override bool IsSlow => true;

    protected override CommandResult Execute(Arguments arguments)
    {
        LoadImages(images, scripts);
        // Large levels take seconds. The window does not wait for them.
        var level = OnMain(() => Level.CopyToRead());
        var result = Need(export).Export(level, arguments.Format, new LevelExportOptions(arguments.Name, arguments.IncludeHidden, arguments.Triangulate));

        // All of them first, so that nothing is written when one is in the way.
        var files = result.Files.Select(file => (Path: $"exports/{file.Name}", file.Content)).ToList();
        foreach (var (path, _) in files)
        {
            CheckFree(Need(project), path, arguments.Overwrite);
        }

        foreach (var (path, content) in files)
        {
            project!.Write(path, content);
        }

        var names = files.Select(file => file.Path).ToList();
        return Answer(new { Files = names, Folder = FullPath("exports"), result.Warnings },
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
