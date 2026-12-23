//
// ImportGeometryHandler.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.IO;
using Fluint.Layer.Threading;
using Fluint.Layer.Work;

namespace Fluint.IO.Base;

/// <summary>
///     Reads a mesh file on a worker thread and adds the meshes to the scene on the main thread. The job's data is
///     <c>{"path": "castle.obj"}</c>, its result <c>{"path": ..., "meshes": 2}</c>.
/// </summary>
/// <remarks>
///     It touches the scene once, as its very last step. If it is stopped before that, nothing was added and it
///     can simply run again.
/// </remarks>
public class ImportGeometryHandler(ModulePacket packet) : IWorkHandler
{
    public string Name => "import-geometry";

    public async Task<object> RunAsync(IWorkContext work, CancellationToken cancellation)
    {
        var path = work.Data<ImportData>()?.Path;

        if (string.IsNullOrWhiteSpace(path))
        {
            throw new UnrecoverableWorkException("The job's data must have a \"path\".");
        }

        if (!File.Exists(path))
        {
            throw new UnrecoverableWorkException($"File not found: {path}");
        }

        var importer = packet.GetInstances<IGeometryImporter>().FirstOrDefault(importer =>
                           importer.FileExtenstions.Any(extension =>
                               path.EndsWith("." + extension, StringComparison.OrdinalIgnoreCase)))
                       ?? throw new UnrecoverableWorkException(
                           $"No geometry importer reads \"{Path.GetExtension(path)}\" files.");

        // The importer cannot say how far it is or be stopped half way, so progress has only these steps, and
        // a cancellation takes effect after the file was read.
        work.ReportProgress(0);
        work.Log($"Reading {path}");
        var meshes = importer.ImportGeometry(path);
        cancellation.ThrowIfCancellationRequested();
        work.ReportProgress(90);

        var system = packet.GetSingleton<IGeometrySystem>();

        await packet.GetSingleton<IMainThreadDispatcher>().InvokeAsync(() =>
        {
            // This may have waited in line. If the job was given up on in the meantime it will run again, and
            // adding the meshes now as well would give the scene two of each.
            cancellation.ThrowIfCancellationRequested();

            foreach (var mesh in meshes)
            {
                system.Register(mesh);
            }
        }).WaitAsync(cancellation).ConfigureAwait(false);

        work.ReportProgress(100);
        work.Log($"Added {meshes.Length} mesh(es) to the scene");
        return new { path, meshes = meshes.Length };
    }

    public sealed record ImportData(string Path);
}

/// <summary>
///     Imports are not kept after the program ends: the scene they were meant for is gone as well, and a new
///     session should not start by importing yesterday's files.
/// </summary>
public class ImportQueue : IWorkQueueDefinition
{
    public string Name => "import";

    public WorkQueueOptions Options { get; } = new() { Concurrency = 2, Persistence = WorkPersistence.Memory };
}
