using System;
using System.IO;
using System.Linq;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.IO;
using Fluint.Layer.Commands;
using Fluint.Layer.Threading;

namespace Fluint.SDK.Commands.Base;

[Module("Import Geometry", "Imports a mesh file into the geometry system as an editable half-edge mesh",
    "import-geometry <path>")]
[CommandThread(CommandThread.Caller)]
public class ImportGeometry : ICommand
{
    private readonly ModulePacket _packet;
    private readonly ILogger _logger;

    public ImportGeometry(ModulePacket packet)
    {
        _packet = packet;
        _logger = packet.GetSingleton<ILogger>();
    }

    public string Command => "import-geometry";

    public CommandResult Run(string[] args)
    {
        if (args.Length < 1)
            return CommandResult.Error("usage: import-geometry <path>");

        var path = args[0];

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
        return new CommandResult($"Loaded {meshes.Length} mesh(es)", CommandStatus.Success);
    }
}
