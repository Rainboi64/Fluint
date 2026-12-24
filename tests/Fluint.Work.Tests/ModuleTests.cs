using System.Reflection;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Storage;
using Fluint.Layer.Threading;
using Fluint.Layer.Work;
using Fluint.Storage;
using Fluint.Tasks.Base;
using Fluint.Work.Base;
using Assert = Xunit.Assert;

namespace Fluint.Work.Tests;

/// <summary>The queue, a queue definition and a handler, put together by the real module container.</summary>
public sealed class ModuleTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fluint-tests", Guid.NewGuid().ToString("N"));
    private readonly ModulePacket _packet;
    private readonly ApplicationDatabase _storage;

    public ModuleTests()
    {
        _storage = ApplicationDatabase.Open(Path.Combine(_folder, "app.db"));

        var modules = new ModuleCollection();
        _storage.RegisterWith(modules);
        modules.AddInstance<ILogger>(DispatchProxy.Create<ILogger, Silent>());
        modules.MapSingleton(typeof(IWorkQueue), typeof(WorkQueue));
        modules.MapSingleton(typeof(IMainThreadDispatcher), typeof(MainThreadDispatcher));
        modules.AddInstanced(typeof(ThreadsHandler));
        modules.AddInstanced(typeof(MemoryQueue));
        modules.AddInstanced(typeof(WorkEventLogger));
        _packet = modules.GenerateModulePacket(null);
    }

    [Fact]
    public async Task AHandler_RunsOnAWorker_AndReachesTheMainThreadThroughTheDispatcher()
    {
        var queue = _packet.GetSingleton<IWorkQueue>();
        queue.Start();

        // This thread plays the main thread: it owns the pump and drains it once per "frame".
        using var pump = _packet.GetSingleton<IMainThreadDispatcher>().BindToCurrentThread();
        var added = queue.Add(new WorkRequest { Name = "threads", Queue = "memory", Origin = Bench.Tester });
        var waiting = queue.WaitAsync(added.Item.Id);
        var deadline = DateTime.UtcNow + Bench.Patience;
        while (!waiting.IsCompleted && DateTime.UtcNow < deadline)
        {
            pump.RunPending();
            Thread.Yield();
        }

        Assert.True(waiting.IsCompleted);
        var mainThread = Environment.CurrentManagedThreadId;
        var job = await waiting;
        Assert.Equal((WorkState.Completed, null), (job.State, job.Error));
        Assert.StartsWith("m", job.Id); // the definition was found: this queue is kept in memory
        Assert.NotEqual(mainThread, job.Result!.Value.GetProperty("worker").GetInt32());
        Assert.Equal(mainThread, job.Result!.Value.GetProperty("main").GetInt32());
    }

    [Fact]
    public void DisposingTheContainer_StopsTheQueue()
    {
        var queue = _packet.GetSingleton<IWorkQueue>();
        queue.Start();
        _packet.Dispose();
        Assert.Throws<ObjectDisposedException>(() => queue.Start());
    }

    public void Dispose()
    {
        _packet.Dispose();
        _storage.Dispose();
        Directory.Delete(_folder, true);
    }

    public class Silent : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return null;
        }
    }

    public sealed class MemoryQueue : IWorkQueueDefinition
    {
        public string Name => "memory";

        public WorkQueueOptions Options => new() { Persistence = WorkPersistence.Memory };
    }

    public sealed class ThreadsHandler(IMainThreadDispatcher dispatcher) : IWorkHandler
    {
        public string Name => "threads";

        public async Task<object> RunAsync(IWorkContext work, CancellationToken cancellation)
        {
            var worker = Environment.CurrentManagedThreadId;
            var main = await dispatcher.InvokeAsync(() => Environment.CurrentManagedThreadId);
            return new { worker, main };
        }
    }
}
