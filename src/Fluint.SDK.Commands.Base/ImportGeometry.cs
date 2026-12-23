using System;
using System.IO;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.IO;
using Fluint.Layer.Threading;

namespace Fluint.SDK.Commands.Base;

// Dangerous: it opens whatever file the caller names.
[Command("import-geometry", "Imports a mesh file into the scene as editable half-edge meshes.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class ImportGeometry : Command<ImportGeometry.Arguments>
{
    private readonly ModulePacket _packet;
    private readonly ILogger _logger;

    public ImportGeometry(ModulePacket packet)
    {
        _packet = packet;
        _logger = packet.GetSingleton<ILogger>();
    }

    public override CommandResult Run(Arguments arguments)
    {
        var path = arguments.Path;

        if (!File.Exists(path))
            return CommandResult.Error($"File not found: {path}");

        var importer = _packet.GetInstances()
            .OfType<IGeometryImporter>()
            .FirstOrDefault(i => i.FileExtenstions.Any(
                ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)));

        if (importer is null)
            return CommandResult.Error($"No geometry importer registered for \"{Path.GetExtension(path)}\"");

        var system = _packet.GetSingleton<IGeometrySystem>();

        // Slow part, on this thread: parsing the file builds meshes nobody else can see yet.
        var meshes = importer.ImportGeometry(path);

        // Fast part, on the main thread: the renderer enumerates the system's meshes every frame.
        _packet.GetSingleton<IMainThreadDispatcher>().Invoke(() =>
        {
            foreach (var mesh in meshes)
                system.Register(mesh);
        });

        _logger.Information("Imported {0} mesh(es) from \"{1}\".", meshes.Length, path);
        return CommandResult.Ok(new { meshes = meshes.Length, path }, $"Loaded {meshes.Length} mesh(es)");
    }

    public sealed class Arguments
    {
        [Parameter("The mesh file to import.", FilePath = true)]
        public required string Path
        {
            get;
            init;
        }
    }
}
