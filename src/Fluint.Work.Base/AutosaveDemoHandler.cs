//
// AutosaveDemoHandler.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Storage;
using Fluint.Layer.Threading;
using Fluint.Layer.Work;

namespace Fluint.Work.Base;

/// <summary>
///     Shows the shape a real autosave will have: copy what is needed from the scene on the main thread, quickly,
///     then do the slow part on this one. There is no project file to save yet, so it stores a few numbers about
///     the scene under <c>autosave-demo/last</c> in the application's state. Nothing schedules it by default; type
///     <c>work-schedule autosave autosave-demo --every 60</c>.
/// </summary>
/// <remarks>
///     It can be repeated safely: each run overwrites what the last one wrote.
/// </remarks>
public class AutosaveDemoHandler(ModulePacket packet) : IWorkHandler
{
    public const string JobName = "autosave-demo";

    public string Name => JobName;

    public async Task<object> RunAsync(IWorkContext work, CancellationToken cancellation)
    {
        var geometry = packet.GetSingleton<IGeometrySystem>();

        var snapshot = await packet.GetSingleton<IMainThreadDispatcher>()
            .InvokeAsync(() => new Snapshot(DateTimeOffset.UtcNow, geometry.Meshes.Count,
                geometry.Meshes.Sum(mesh => mesh.Vertices.Count)))
            .WaitAsync(cancellation).ConfigureAwait(false);

        packet.Resolve<IApplicationStorage>().State.Set(JobName, "last", snapshot);
        work.Log($"Saved {snapshot.Meshes} mesh(es) with {snapshot.Vertices} vertices.");
        return snapshot;
    }

    public sealed record Snapshot(DateTimeOffset Time, int Meshes, int Vertices);
}
