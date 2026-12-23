//
// StartWorkQueueJob.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Jobs;
using Fluint.Layer.Work;

namespace Fluint.Work.Base;

/// <summary>
///     Starts the job queue in the editor. This is a lifecycle hook (<see cref="IJob" />), not a queued job.
/// </summary>
/// <remarks>
///     It waits for the window, because only then does <c>IMainThreadDispatcher</c> have a main thread to hand
///     work to. Before that it runs everything on the calling thread, so a job left over from last time would
///     change the scene from a worker thread while the editor is still starting. The console-only program has no
///     window; there <c>SdkInstance</c> starts the queue.
/// </remarks>
public class StartWorkQueueJob(ModulePacket packet) : IJob
{
    public JobSchedule Schedule => JobSchedule.WindowReady;

    // After the hooks that set up drawing.
    public int Priority => 1000;

    public void Start(JobArgs args)
    {
        packet.GetSingleton<IWorkQueue>().Start();
    }
}
