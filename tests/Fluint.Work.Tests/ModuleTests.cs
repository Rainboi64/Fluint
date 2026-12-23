using System.Reflection;
using Fluint.IO.Base;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.IO;
using Fluint.Layer.Storage;
using Fluint.Layer.Threading;
using Fluint.Layer.Work;
using Fluint.Storage;
using Fluint.Tasks.Base;
using Fluint.Work.Base;
using Assert = Xunit.Assert;

namespace Fluint.Work.Tests;

/// <summary>The queue and the shipped handlers, put together by the real module container.</summary>
public sealed class ModuleTests : IDisposable
{
    private static readonly List<IGeometryMesh> Scene = [];
    private static int _sceneThread;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fluint-tests", Guid.NewGuid().ToString("N"));
    private readonly ModulePacket _packet;
    private readonly ApplicationDatabase _storage;

    public ModuleTests()
    {
        Scene.Clear();
        _storage = ApplicationDatabase.Open(Path.Combine(_folder, "app.db"));

        var modules = new ModuleCollection();
        _storage.RegisterWith(modules);
        modules.AddInstance<ILogger>(DispatchProxy.Create<ILogger, Silent>());
        modules.AddInstance<IGeometrySystem>(DispatchProxy.Create<IGeometrySystem, FakeScene>());
        modules.MapSingleton(typeof(IWorkQueue), typeof(WorkQueue));
        modules.MapSingleton(typeof(IMainThreadDispatcher), typeof(MainThreadDispatcher));
        modules.AddInstanced(typeof(ImportGeometryHandler));
        modules.AddInstanced(typeof(ImportQueue));
        modules.AddInstanced(typeof(AutosaveDemoHandler));
        modules.AddInstanced(typeof(WorkEventLogger));
        modules.AddInstanced(typeof(FakeImporter));
        _packet = modules.GenerateModulePacket(null);
    }

    [Fact]
    public async Task ImportGeometry_ReadsOnAWorker_AndAddsToTheSceneOnTheMainThread()
    {
        var path = Path.Combine(_folder, "castle.FAKE");
        File.WriteAllText(path, "");
        var queue = _packet.GetSingleton<IWorkQueue>();
        queue.Start();

        // This thread plays the main thread: it owns the pump and drains it once per "frame".
        using var pump = _packet.GetSingleton<IMainThreadDispatcher>().BindToCurrentThread();
        var waiting = queue.WaitAsync(Import(queue, path).Id);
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
        Assert.Equal(1, job.Result!.Value.GetProperty("meshes").GetInt32());
        Assert.StartsWith("m", job.Id);
        Assert.Single(Scene);
        Assert.Equal(mainThread, _sceneThread);
        Assert.NotEqual(mainThread, FakeImporter.Thread);
    }

    [Fact]
    public async Task ImportGeometry_FailsForGoodWhenTryingAgainCannotHelp()
    {
        var queue = _packet.GetSingleton<IWorkQueue>();
        queue.Start();
        var unreadable = Path.Combine(_folder, "notes.txt");
        File.WriteAllText(unreadable, "");

        foreach (var path in new[] { "/no/such/file.fake", unreadable, null })
        {
            var job = await queue.WaitAsync(Import(queue, path).Id).WaitAsync(Bench.Patience);
            Assert.Equal((WorkState.Failed, 1), (job.State, job.FailedAttempts));
        }
    }

    [Fact]
    public async Task AutosaveDemo_WritesToTheApplicationState()
    {
        var queue = _packet.GetSingleton<IWorkQueue>();
        queue.Start();
        var added = queue.Add(new WorkRequest { Name = AutosaveDemoHandler.JobName, Origin = Bench.Tester });

        Assert.Equal(WorkState.Completed, (await queue.WaitAsync(added.Item.Id).WaitAsync(Bench.Patience)).State);
        Assert.True(_storage.State.TryGet<AutosaveDemoHandler.Snapshot>(AutosaveDemoHandler.JobName, "last", out _));
    }

    [Fact]
    public void DisposingTheContainer_StopsTheQueue()
    {
        var queue = _packet.GetSingleton<IWorkQueue>();
        queue.Start();
        _packet.Dispose();
        Assert.Throws<ObjectDisposedException>(() => queue.Start());
    }

    private static WorkItem Import(IWorkQueue queue, string? path)
    {
        return queue.Add(new WorkRequest
        {
            Name = "import-geometry", Queue = "import", Attempts = 3, Data = WorkJson.From(new { path }),
            Origin = Bench.Tester
        }).Item;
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

    // A scene that only knows how to take a mesh in and list what it has.
    public class FakeScene : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == "Register")
            {
                _sceneThread = Environment.CurrentManagedThreadId;
                Scene.Add((IGeometryMesh)args![0]!);
            }

            return method.Name == "get_Meshes" ? Scene : null;
        }
    }

    public class FakeImporter : IGeometryImporter
    {
        public static int Thread;

        public string[] FileExtenstions => ["fake"];

        public IGeometryMesh[] ImportGeometry(string fileName)
        {
            Thread = Environment.CurrentManagedThreadId;
            return [DispatchProxy.Create<IGeometryMesh, Silent>()];
        }
    }
}
