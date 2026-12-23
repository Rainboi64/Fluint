using System.Collections.Concurrent;
using Fluint.Layer;
using Fluint.Layer.Work;
using Fluint.Storage;
using Fluint.Work.Base;

namespace Fluint.Work.Tests;

/// <summary>
///     A clock that only moves when the test moves it, together with the timers that depend on it. Nothing in
///     these tests waits for real time to pass.
/// </summary>
public sealed class ManualClock : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _now;
        }
    }

    public void Advance(TimeSpan time)
    {
        ManualTimer[] due;

        lock (_gate)
        {
            _now += time;
            due = _timers.Where(timer => timer.Due <= _now).ToArray();

            foreach (var timer in due)
            {
                timer.Due = null;
            }
        }

        foreach (var timer in due)
        {
            timer.Fire();
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);

        lock (_gate)
        {
            _timers.Add(timer);
        }

        timer.Change(dueTime, period);
        return timer;
    }

    private sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset? Due
        {
            get;
            set;
        }

        public void Fire()
        {
            callback(state);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            bool now;

            lock (clock._gate)
            {
                now = dueTime == TimeSpan.Zero;
                Due = dueTime == Timeout.InfiniteTimeSpan || now ? null : clock._now + dueTime;
            }

            if (now)
            {
                ThreadPool.QueueUserWorkItem(_ => Fire());
            }

            return true;
        }

        public void Dispose()
        {
            lock (clock._gate)
            {
                clock._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

public sealed class Handler(string name, Func<IWorkContext, CancellationToken, Task<object?>> run) : IWorkHandler
{
    public string Name => name;

    public Task<object> RunAsync(IWorkContext work, CancellationToken cancellation)
    {
        return run(work, cancellation)!;
    }
}

public sealed class Definition(string name, WorkQueueOptions options) : IWorkQueueDefinition
{
    public string Name => name;

    public WorkQueueOptions Options => options;
}

public sealed class Recorder : IWorkObserver
{
    public ConcurrentQueue<WorkEvent> Events
    {
        get;
    } = new();

    public IEnumerable<string> For(string id)
    {
        return Events.Where(e => e.Item.Id == id).Select(e => e.Kind.ToString());
    }

    public void OnWorkEvent(WorkEvent workEvent)
    {
        Events.Enqueue(workEvent);
    }
}

/// <summary>
///     A queue on a real database file, with modules that can be swapped and a clock that is moved by hand.
///     Unless <see cref="WorkQueue.Start" /> is called there is no loop: jobs start when the test calls
///     <see cref="Step" />, so a test decides exactly when the queue looks for work.
/// </summary>
public sealed class Bench : IDisposable
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    public static readonly WorkOrigin Tester = new(WorkOriginKind.Person, "tester", "session-1");

    private readonly string _folder;
    private readonly bool _ownsFolder;

    public Bench(string? folder = null, ManualClock? clock = null, Func<string, bool>? isAlive = null)
    {
        _ownsFolder = folder is null;
        _folder = folder ?? Path.Combine(Path.GetTempPath(), "fluint-tests", Guid.NewGuid().ToString("N"));
        Clock = clock ?? new ManualClock();
        Storage = ApplicationDatabase.Open(Path.Combine(_folder, "app.db"));
        Queue = NewQueue(isAlive);
    }

    public string Folder => _folder;

    public ManualClock Clock
    {
        get;
    }

    public ApplicationDatabase Storage
    {
        get;
    }

    // Replaced as a whole and never changed in place, because the queue reads it from other threads.
    public IReadOnlyList<IModule> Modules
    {
        get;
        set;
    } = [];

    public WorkQueue Queue
    {
        get;
        set;
    }

    public WorkQueue NewQueue(Func<string, bool>? isAlive = null)
    {
        return new WorkQueue(Storage, () => Modules, null, Clock, isAlive);
    }

    public Bench Handle(string name, Func<IWorkContext, CancellationToken, Task<object?>> run)
    {
        Modules = [.. Modules, new Handler(name, run)];
        return this;
    }

    public Bench Handle(string name, Func<IWorkContext, object?> run)
    {
        return Handle(name, (work, _) => Task.FromResult(run(work)));
    }

    public Bench Define(string name, WorkQueueOptions options)
    {
        Modules = [.. Modules, new Definition(name, options)];
        return this;
    }

    public Recorder Record()
    {
        var recorder = new Recorder();
        Modules = [.. Modules, recorder];
        return recorder;
    }

    public WorkItem Add(string name, object? data = null, Func<WorkRequest, WorkRequest>? with = null)
    {
        return Queue.Add(Request(name, data, with)).Item;
    }

    public static WorkRequest Request(string name, object? data = null, Func<WorkRequest, WorkRequest>? with = null)
    {
        var request = new WorkRequest { Name = name, Data = WorkJson.From(data!), Origin = Tester };
        return with is null ? request : with(request);
    }

    public DateTimeOffset? Step()
    {
        return Queue.Pass();
    }

    /// <summary>Lets the queue look for work and waits until the given job has finished.</summary>
    public async Task<WorkItem> Finish(string id)
    {
        Step();
        return await Queue.WaitAsync(id).WaitAsync(Patience);
    }

    /// <summary>Lets the queue look for work once and waits until everything it started has stopped again.</summary>
    public async Task Round()
    {
        Step();
        await Idle();
    }

    public async Task Idle()
    {
        await Until(() => Storage.Work.Active().Count + Storage.TemporaryWork.Active().Count == 0);
    }

    /// <summary>
    ///     Waits for something other threads are about to do. For what has no task to await.
    /// </summary>
    public static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Patience;

        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "It did not happen.");
            await Task.Yield();
        }
    }

    public void Dispose()
    {
        // With the clock standing still a handler that will not stop would be waited for forever.
        var stopping = Queue.StopAsync(TimeSpan.FromSeconds(1));
        while (!stopping.Wait(1))
        {
            Clock.Advance(TimeSpan.FromSeconds(1));
        }

        Storage.Dispose();

        if (_ownsFolder)
        {
            Directory.Delete(_folder, true);
        }
    }
}
