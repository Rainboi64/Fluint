//
// WorkQueue.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Modularity;
using Fluint.Layer.Storage;
using Fluint.Layer.Work;

namespace Fluint.Work.Base;

/// <summary>
///     <see cref="IWorkQueue" /> on top of two <see cref="IWorkStore" />s: one for durable queues, one for
///     memory-only ones.
/// </summary>
/// <remarks>
///     <para>
///         <b>The loop.</b> One asynchronous loop (<see cref="LoopAsync" />) does all the starting. It makes a
///         <see cref="Pass" />: add what schedules are due, move delayed jobs whose time has come, and start
///         waiting jobs while their queues have free slots. Then it sleeps without occupying a thread, until
///         something that could make another pass useful wakes it: a job was added or finished, a queue was
///         resumed, or a timer set for the next delayed job goes off.
///     </para>
///     <para>
///         <b>The lock.</b> Every change to a job goes through <see cref="_gate" />, which is held while the store
///         is written and the event about it is put in line. That is what makes the order of the events the order
///         in which things happened. No handler, observer, cancellation callback or module lookup ever runs
///         inside the lock, since any of those could wait for something that needs it.
///     </para>
///     <para>
///         <b>State.</b> The stores hold the truth. The fields here only describe what is running at the moment,
///         so when this module is replaced the next one continues from the same stores.
///     </para>
///     <para>
///         <b>Module swaps.</b> When a module with handlers is replaced, <see cref="StopUsing" /> interrupts the
///         jobs those handlers are running; the new version runs them again. When this module is replaced, the
///         old queue is disposed first and then the new one starts, if the old one was started.
///     </para>
/// </remarks>
public sealed class WorkQueue : IWorkQueue, IModuleUser, IHandoverState
{
    private const int WatchBuffer = 1000;

    private static readonly TimeSpan DisposeDeadline = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan PauseAfterError = TimeSpan.FromSeconds(5);

    // Timers do not run while the computer sleeps, but the due times are times of day. When something is due
    // later, looking at the clock at least this often keeps a job from being hours late after the lid was closed.
    private static readonly TimeSpan LongestSleep = TimeSpan.FromMinutes(1);

    private readonly IWorkStore _durable;
    private readonly Channel<WorkEvent> _events = Channel.CreateUnbounded<WorkEvent>();
    private readonly Lock _gate = new();
    private readonly List<WorkItem> _interrupted = [];
    private readonly Func<string, bool> _isAlive;
    private readonly HashSet<IModule> _leaving = new(ReferenceEqualityComparer.Instance);
    private readonly ILogger _logger;
    private readonly IWorkStore _memory;
    private readonly Func<IEnumerable<IModule>> _modules;
    private readonly List<WorkRun> _running = [];
    private readonly CancellationTokenSource _stopping = new();
    private readonly IWorkStore[] _stores;
    private readonly TimeProvider _time;
    private readonly ITimer _timer;
    private readonly Dictionary<string, List<TaskCompletionSource<WorkItem>>> _waiters = [];

    // Holds one signal at most: waking a loop that is about to wake anyway adds nothing.
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    private readonly HashSet<string> _warnedAbout = [];
    private readonly List<Channel<WorkEvent>> _watchers = [];
    private readonly string _worker = WorkerIdentity.Create();

    private Task _eventPump = Task.CompletedTask;
    private Task _loop = Task.CompletedTask;
    // Goes up when the list of modules may be about to change, so a pass that looked it up before that stops.
    private int _moduleChanges;
    private bool _started;
    private bool _startAfterSwap;
    private Task<IReadOnlyList<WorkItem>> _stopTask;
    private bool _stopped;

    public WorkQueue(ModulePacket packet, IApplicationStorage storage)
        : this(storage, packet.GetInstances, packet.GetSingleton<ILogger>())
    {
        // Raised when the swap is over and the old queue, if there was one, is disposed.
        packet.ModulesChanged += (_, _) =>
        {
            if (_startAfterSwap)
            {
                _startAfterSwap = false;
                Start();
            }
        };
    }

    /// <summary>For tests: any list of modules that may change, and a clock that is moved by hand.</summary>
    internal WorkQueue(IApplicationStorage storage, Func<IEnumerable<IModule>> modules, ILogger logger = null,
        TimeProvider time = null, Func<string, bool> isAlive = null)
    {
        _durable = storage.Work;
        _memory = storage.TemporaryWork;
        _stores = [_durable, _memory];
        _modules = modules;
        _logger = logger;
        _time = time ?? TimeProvider.System;
        _isAlive = isAlive ?? WorkerIdentity.IsAlive;
        _timer = _time.CreateTimer(_ => Refresh(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private DateTimeOffset Now => _time.GetUtcNow();

    // ---- running ----

    public void Start()
    {
        // Makes the container build the handlers now, on the caller's thread, if nobody asked for them yet.
        // Otherwise it would happen on whichever thread-pool thread runs the first pass.
        _ = _modules();

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stopped, this);

            if (_started)
            {
                return;
            }

            _started = true;
            StartEvents();
            _loop = Task.Run(LoopAsync);
        }

        // The console's "exit" ends the process without disposing anything. The runtime still raises this event.
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
    }

    /// <summary>The part of <see cref="Start" /> a test needs that calls <see cref="Pass" /> itself.</summary>
    internal void StartEvents()
    {
        _eventPump = Task.Run(PumpEventsAsync);
    }

    public Task<IReadOnlyList<WorkItem>> StopAsync(TimeSpan deadline)
    {
        lock (_gate)
        {
            if (_stopTask is not null)
            {
                return _stopTask;
            }

            _stopped = true;
            return _stopTask = Task.Run(() => StopCoreAsync(deadline));
        }
    }

    public void Dispose()
    {
        // Blocking is safe here: nothing in StopCoreAsync needs the calling thread, and the handlers that do
        // (they wait for the main thread, say) are given up on at the deadline.
        StopAsync(DisposeDeadline).GetAwaiter().GetResult();
    }

    public void Refresh()
    {
        _wake.Writer.TryWrite(true);
    }

    // ---- module swaps ----

    int IHandoverState.StateVersion => 1;

    string IHandoverState.CaptureState()
    {
        return _started ? "started" : "";
    }

    void IHandoverState.RestoreState(int version, string state)
    {
        _startAfterSwap = state == "started";
    }

    /// <inheritdoc />
    public IDisposable StopUsing(IReadOnlyCollection<IModule> leaving, TimeSpan patience)
    {
        WorkRun[] runs;

        lock (_gate)
        {
            _moduleChanges++;
            _leaving.UnionWith(leaving);
            runs = _running.Where(run => _leaving.Contains(run.Handler)).ToArray();

            foreach (var run in runs)
            {
                run.HandlerLeaves = true;
            }
        }

        foreach (var run in runs)
        {
            CancelHandler(run);
        }

        var pause = new SwapPause(this);

        // The handlers may need the calling thread to finish, but they were asked to stop, and one that ignores
        // that is given up on here.
        if (!Task.WhenAll(runs.Select(run => run.Task)).Wait(patience))
        {
            pause.Dispose();
            throw new ModuleException(
                $"A job is still running in it ({string.Join(", ", runs.Where(run => !run.Task.IsCompleted)
                    .Select(run => $"{run.Item.Name}, {run.Item.Id}"))}) and did not stop when it was asked to. Try " +
                "again when it is done.");
        }

        return pause;
    }

    private void ResumeAfterSwap()
    {
        lock (_gate)
        {
            _leaving.Clear();
            _moduleChanges++;
        }

        Refresh();
    }

    private sealed class SwapPause(WorkQueue queue) : IDisposable
    {
        public void Dispose()
        {
            queue.ResumeAfterSwap();
        }
    }

    private void OnProcessExit(object sender, EventArgs e)
    {
        Dispose();
    }

    private async Task<IReadOnlyList<WorkItem>> StopCoreAsync(TimeSpan deadline)
    {
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;

        // _stopped is set, so no run is added to the list any more.
        await _stopping.CancelAsync().ConfigureAwait(false);
        await _timer.DisposeAsync().ConfigureAwait(false);

        WorkRun[] runs;

        lock (_gate)
        {
            runs = _running.ToArray();
        }

        foreach (var run in runs)
        {
            CancelHandler(run);
        }

        try
        {
            await Task.WhenAll(runs.Select(run => run.Task).Append(_loop)).WaitAsync(deadline, _time)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The jobs still in the list did not stop in time.
        }

        IReadOnlyList<WorkItem> interrupted;

        lock (_gate)
        {
            foreach (var run in _running.ToArray())
            {
                // .NET has no way to end somebody else's code. The handler may go on until the process ends,
                // but the job no longer belongs to it, and what it reports from now on is ignored.
                _logger?.Warning("[Work] The handler of job {0} ({1}) did not stop in time", run.Item.Id,
                    run.Item.Name);
                End(run, new WorkOutcome(WorkState.Waiting) { Error = "Did not stop before the deadline." });
            }

            interrupted = _interrupted.ToArray();
            _events.Writer.Complete();

            foreach (var waiter in _waiters.Values.SelectMany(waiters => waiters))
            {
                waiter.TrySetCanceled();
            }

            _waiters.Clear();
        }

        if (!_started)
        {
            CloseWatchers();
        }

        try
        {
            // The last events still have to reach the observers, but a stuck observer must not stop the exit.
            await _eventPump.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _logger?.Warning("[Work] An observer of job events is still busy");
        }

        return interrupted;
    }

    private async Task LoopAsync()
    {
        while (true)
        {
            TimeSpan? sleep;

            try
            {
                sleep = Pass() is { } next ? Sleep(next) : null;
            }
            catch (ObjectDisposedException exception)
            {
                // The container or the database is gone, so there is nothing left to run.
                if (!_stopping.IsCancellationRequested)
                {
                    _logger?.Warning(exception, "[Work] The queue stopped, because what it depends on was disposed");
                }

                return;
            }
            catch (Exception exception)
            {
                // A full disk, or another process holding the database for too long. It may pass.
                _logger?.Error(exception, "[Work] Could not look for jobs to run");
                sleep = PauseAfterError;
            }

            try
            {
                if (sleep is { } time)
                {
                    _timer.Change(time, Timeout.InfiniteTimeSpan);
                }

                await _wake.Reader.ReadAsync(_stopping.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private TimeSpan Sleep(DateTimeOffset until)
    {
        var time = until - Now;

        return time <= TimeSpan.Zero ? TimeSpan.Zero
            : time > LongestSleep ? LongestSleep
            // Timers count whole milliseconds; rounded down, this one would go off just before the time.
            : TimeSpan.FromMilliseconds(Math.Ceiling(time.TotalMilliseconds));
    }

    /// <summary>
    ///     Starts everything that can start now.
    /// </summary>
    /// <returns>The next time at which there will be more to do without anything else happening, or null.</returns>
    internal DateTimeOffset? Pass()
    {
        int moduleChanges;

        lock (_gate)
        {
            moduleChanges = _moduleChanges;
        }

        // Looked up on every pass, and before taking the lock (see the remarks of the class).
        var modules = Modules.From(_modules(), WarnAboutDuplicate);
        DateTimeOffset? next = null;

        foreach (var store in _stores)
        {
            RecoverStalled(store, modules);
            next = Earliest(next, FireSchedules(store));

            lock (_gate)
            {
                // A stopped queue leaves the store alone, also when it was stopped in the middle of a pass.
                if (_stopped)
                {
                    return null;
                }

                next = Earliest(next, store.PromoteDue(Now));
            }
        }

        foreach (var store in _stores)
        {
            foreach (var queue in store.WaitingNames().GroupBy(waiting => waiting.Queue, waiting => waiting.Name))
            {
                // A job nobody can run is not even looked at, so it stays as it is and holds up nobody.
                var names = queue.Where(modules.Handlers.ContainsKey).ToArray();

                while (names.Length > 0 && TryStartOne(store, queue.Key, names, modules, moduleChanges))
                {
                }
            }
        }

        return next;
    }

    private bool TryStartOne(IWorkStore store, string queue, string[] names, Modules modules, int moduleChanges)
    {
        var options = modules.OptionsOf(queue);

        lock (_gate)
        {
            // The modules are not what they were when this pass began. The end of the swap starts another pass.
            if (moduleChanges != _moduleChanges)
            {
                return false;
            }

            if (_leaving.Count > 0)
            {
                names = names.Where(name => !_leaving.Contains(modules.Handlers[name])).ToArray();
            }

            if (names.Length == 0 || _stopped || _running.Count(run => run.Item.Queue == queue) >= Math.Max(1, options.Concurrency)
                         || _durable.PausedQueues().Contains(queue)
                         || store.Claim(queue, names, _worker, Now) is not { } item)
            {
                return false;
            }

            var handler = modules.Handlers[item.Name];
            var run = new WorkRun(this, store, item, options, handler);

            _running.Add(run);
            Publish(WorkEventKind.Active, item);

            // Task.Run even though RunAsync is asynchronous: a handler runs on the calling thread until its
            // first await, and one that only computes never awaits.
            run.Task = Task.Run(() => ExecuteAsync(run, handler));
            return true;
        }
    }

    private async Task ExecuteAsync(WorkRun run, IWorkHandler handler)
    {
        WorkOutcome outcome;

        try
        {
            var result = await handler.RunAsync(run, run.Cancellation.Token).ConfigureAwait(false);
            outcome = new WorkOutcome(WorkState.Completed) { Result = result is null ? null : WorkJson.From(result) };
        }
        catch (Exception exception)
        {
            outcome = Judge(run, exception);
        }

        lock (_gate)
        {
            End(run, outcome);
        }

        Refresh();
    }

    // What an exception from a handler means for the job.
    private WorkOutcome Judge(WorkRun run, Exception exception)
    {
        bool cancelled, stopping;

        lock (_gate)
        {
            cancelled = run.CancelRequested;
            stopping = _stopped || run.HandlerLeaves;
        }

        // An exception after being asked to stop is nearly always the way of stopping, and not only when it is
        // an OperationCanceledException: a socket closed by the cancellation throws its own.
        var askedToStop = exception is OperationCanceledException && run.Cancellation.IsCancellationRequested;

        if (cancelled)
        {
            return askedToStop
                ? new WorkOutcome(WorkState.Cancelled)
                : new WorkOutcome(WorkState.Cancelled)
                {
                    Error = exception.Message,
                    ErrorDetails = exception.ToString()
                };
        }

        if (stopping)
        {
            return new WorkOutcome(WorkState.Waiting);
        }

        var failures = run.Item.FailedAttempts + 1;
        var again = failures < run.Item.MaxAttempts && exception is not UnrecoverableWorkException;
        var delay = run.Item.Backoff?.DelayAfter(failures) ?? TimeSpan.Zero;

        return new WorkOutcome(!again ? WorkState.Failed : delay > TimeSpan.Zero ? WorkState.Delayed : WorkState.Waiting)
        {
            RunAt = Now + delay,
            Error = exception.Message,
            ErrorDetails = exception.ToString(),
            CountsAsAttempt = true
        };
    }

    // Stores how a run ended. The lock must be held.
    private void End(WorkRun run, WorkOutcome outcome)
    {
        if (run.Over)
        {
            return;
        }

        run.Over = true;
        run.ProgressTimer?.Dispose();
        _running.Remove(run);

        try
        {
            var changed = run.Store.Finish(run.Item, outcome with { Progress = run.PendingProgress }, Now);

            if (changed.Count == 0)
            {
                _logger?.Warning("[Work] Job {0} ({1}) was taken over while it ran; its outcome is ignored",
                    run.Item.Id, run.Item.Name);
                return;
            }

            var item = changed[0];

            // A run that goes back to waiting without having used up an attempt was stopped, it did not fail.
            var kind = item.State.IsFinished() ? KindOf(item)
                : outcome.CountsAsAttempt ? WorkEventKind.Retrying
                : WorkEventKind.Interrupted;

            if (kind == WorkEventKind.Interrupted)
            {
                if (_stopped)
                {
                    _interrupted.Add(item);
                }

                AppendLog(run.Store, item.Id, run.HandlerLeaves
                    ? "Interrupted because the module that runs it is being replaced. It will run again."
                    : "Interrupted because the queue stopped. It will run again.");
            }

            Publish(kind, item);
            PublishParents(changed);

            foreach (var finished in changed.Where(other => other.State.IsFinished()))
            {
                // The options are those of this job's queue. A parent in another queue is trimmed by the next
                // job that finishes there.
                if (finished.Queue == item.Queue)
                {
                    Trim(run, finished.State);
                }
            }
        }
        catch (Exception exception)
        {
            // The job is still marked as active by this worker, but no longer in the list of running ones. The
            // next pass finds that contradiction and treats the job as stalled.
            _logger?.Error(exception, "[Work] Could not store the outcome of job {0} ({1})", run.Item.Id,
                run.Item.Name);
        }
    }

    private void Trim(WorkRun run, WorkState state)
    {
        var retention = state == WorkState.Failed ? run.Options.KeepFailed : run.Options.KeepCompleted;
        run.Store.Trim(run.Item.Queue, state, retention, Now);
    }

    private void RecoverStalled(IWorkStore store, Modules modules)
    {
        foreach (var item in store.Active())
        {
            if (item.Worker != _worker && _isAlive(item.Worker))
            {
                continue;
            }

            lock (_gate)
            {
                if (_stopped)
                {
                    return;
                }

                if (_running.Any(run => run.Item.Id == item.Id))
                {
                    continue;
                }

                var failed = item.Stalls >= modules.OptionsOf(item.Queue).MaxStalls;
                var changed = store.Finish(item, new WorkOutcome(failed ? WorkState.Failed : WorkState.Waiting)
                {
                    CountsAsStall = true,
                    Error = failed
                        ? $"The program ended {item.Stalls + 1} time(s) while running this job, so it is not tried again."
                        : null
                }, Now);

                if (changed.Count == 0)
                {
                    // It finished between reading the list and getting here, or another process was first.
                    continue;
                }

                AppendLog(store, item.Id, "Stalled: the process that ran it ended before it was done.");
                Publish(WorkEventKind.Stalled, changed[0]);

                if (changed[0].State.IsFinished())
                {
                    Publish(KindOf(changed[0]), changed[0]);
                }

                PublishParents(changed);
            }
        }
    }

    private DateTimeOffset? FireSchedules(IWorkStore store)
    {
        DateTimeOffset? next = null;

        foreach (var schedule in store.Schedules())
        {
            if (schedule.NextAt > Now)
            {
                next = Earliest(next, schedule.NextAt);
                continue;
            }

            lock (_gate)
            {
                if (_stopped)
                {
                    return null;
                }

                if (ScheduleTimes.Next(schedule, Now, _time.LocalTimeZone) is not { } following)
                {
                    store.RemoveSchedule(schedule.Id);
                    continue;
                }

                if (store.FireSchedule(schedule, following, Now) is { } item)
                {
                    Publish(WorkEventKind.Added, item);
                }

                next = Earliest(next, following);
            }
        }

        return next;
    }

    private static DateTimeOffset? Earliest(DateTimeOffset? first, DateTimeOffset? second)
    {
        return first is null || second < first ? second ?? first : first;
    }

    // ---- what handlers report ----

    internal void ReportProgress(WorkRun run, JsonElement progress)
    {
        var cancel = false;

        lock (_gate)
        {
            if (run.Over)
            {
                return;
            }

            var wait = run.ProgressStoredAt + ProgressInterval - Now;

            if (wait <= TimeSpan.Zero)
            {
                cancel = StoreProgress(run, progress);
            }
            else if (run.PendingProgress is null)
            {
                run.PendingProgress = progress;
                run.ProgressTimer?.Dispose();
                run.ProgressTimer = _time.CreateTimer(_ => StorePendingProgress(run), null, wait,
                    Timeout.InfiniteTimeSpan);
            }
            else
            {
                run.PendingProgress = progress;
            }
        }

        if (cancel)
        {
            CancelHandler(run);
        }
    }

    private void StorePendingProgress(WorkRun run)
    {
        var cancel = false;

        try
        {
            lock (_gate)
            {
                if (!run.Over && run.PendingProgress is { } progress)
                {
                    cancel = StoreProgress(run, progress);
                }
            }
        }
        catch (Exception exception)
        {
            // An exception that leaves a timer callback ends the process, and progress is not worth that.
            _logger?.Warning(exception, "[Work] Could not store the progress of job {0}", run.Item.Id);
        }

        if (cancel)
        {
            CancelHandler(run);
        }
    }

    // The lock must be held. Returns whether the handler has to be told to stop.
    private bool StoreProgress(WorkRun run, JsonElement progress)
    {
        run.PendingProgress = null;
        run.ProgressStoredAt = Now;

        if (run.Store.ReportProgress(run.Item, progress) is not { } item)
        {
            return true;
        }

        Publish(WorkEventKind.Progress, item);

        // Normally Cancel tells the handler directly. This is how a cancellation arrives from another process.
        var news = item.CancelRequested && !run.CancelRequested;
        run.CancelRequested |= item.CancelRequested;
        return news;
    }

    internal void Log(WorkRun run, string message)
    {
        lock (_gate)
        {
            if (!run.Over)
            {
                AppendLog(run.Store, run.Item.Id, message);
            }
        }
    }

    private void AppendLog(IWorkStore store, string id, string message)
    {
        store.AppendLog(id, message, Now);
    }

    // Must not be called with the lock held. CancelAsync, because Cancel would run the handler's cancellation
    // callbacks right here, on a thread that has other things to do.
    private void CancelHandler(WorkRun run)
    {
        run.Cancellation.CancelAsync().ContinueWith(
            task => _logger?.Warning(task.Exception!.GetBaseException(),
                "[Work] A cancellation callback of job {0} threw", run.Item.Id),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    // ---- changing ----

    public WorkAdded Add(WorkRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var modules = Modules.From(_modules(), WarnAboutDuplicate);
        var persistence = modules.OptionsOf(request.Queue ?? "").Persistence;
        Validate(request, modules, persistence);

        var store = StoreFor(persistence);
        WorkAdded added;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stopped, this);

            if (request.Id is not null && OtherThan(store).Get(request.Id) is { } other)
            {
                throw new InvalidOperationException(
                    $"The id '{request.Id}' belongs to a job in the queue '{other.Queue}', which keeps its jobs " +
                    $"elsewhere, so it cannot be used in '{request.Queue}'.");
            }

            added = store.Add(request, Now);

            if (added.Added)
            {
                PublishAdded(store, added.Item);
            }
        }

        Refresh();
        return added;
    }

    private static void Validate(WorkRequest request, Modules modules, WorkPersistence persistence)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name, nameof(request.Name));
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Queue, nameof(request.Queue));
        ArgumentNullException.ThrowIfNull(request.Origin, nameof(request.Origin));
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Attempts, 1, nameof(request.Attempts));
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Delay, TimeSpan.Zero, nameof(request.Delay));
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Backoff?.Delay ?? TimeSpan.Zero, TimeSpan.Zero,
            nameof(request.Backoff));

        if (request.Id is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(request.Id, nameof(request.Id));
        }

        foreach (var child in request.Children)
        {
            Validate(child, modules, persistence);

            if (modules.OptionsOf(child.Queue).Persistence != persistence)
            {
                throw new ArgumentException(
                    $"The child '{child.Name}' goes to the queue '{child.Queue}', which does not keep its jobs in " +
                    "the same place as its parent's queue. A job and its children must all be durable or all be " +
                    "memory-only.");
            }
        }
    }

    private void PublishAdded(IWorkStore store, WorkItem item)
    {
        Publish(WorkEventKind.Added, item);

        if (item.State != WorkState.Blocked)
        {
            return;
        }

        var children = new WorkQuery { ParentId = item.Id, OldestFirst = true, Limit = int.MaxValue };

        foreach (var child in store.List(children).Items)
        {
            PublishAdded(store, child);
        }
    }

    public WorkItem Retry(string id)
    {
        return Change(store => store.Retry(id, Now), _ => WorkEventKind.Waiting);
    }

    public WorkItem Cancel(string id)
    {
        var handlers = new List<WorkRun>();
        var item = Change(store =>
        {
            var changed = store.Cancel(id, Now);

            foreach (var run in _running.Where(run =>
                         run.Store == store && changed.Any(other => other.Id == run.Item.Id && other.CancelRequested)))
            {
                run.CancelRequested = true;
                handlers.Add(run);
            }

            return changed;
        }, KindOf);

        handlers.ForEach(CancelHandler);
        return item;
    }

    public WorkItem Promote(string id)
    {
        return Change(store => store.Promote(id) is { } item ? [item] : [], _ => WorkEventKind.Waiting);
    }

    // Makes a change in whichever store has the job, and announces it. A job that is still running afterwards
    // is not announced: nothing has happened to it yet, it was only asked to stop.
    private WorkItem Change(Func<IWorkStore, IReadOnlyList<WorkItem>> change, Func<WorkItem, WorkEventKind> kind)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stopped, this);

            foreach (var store in _stores)
            {
                var changed = change(store);

                if (changed.Count == 0)
                {
                    continue;
                }

                foreach (var item in changed.Where(item => item.State != WorkState.Active))
                {
                    Publish(kind(item), item);
                }

                Refresh();
                return changed[0];
            }

            return null;
        }
    }

    public bool Remove(string id)
    {
        lock (_gate)
        {
            var removed = _stores.Any(store => store.Remove(id));
            ReleaseWaitersOfDeletedJobs();
            return removed;
        }
    }

    public int Clean(string queue, WorkState state, TimeSpan olderThan)
    {
        lock (_gate)
        {
            var before = Now - olderThan;
            var count = _stores.Sum(store => store.Clean(queue, state, before));
            ReleaseWaitersOfDeletedJobs();
            return count;
        }
    }

    public void Pause(string queue)
    {
        SetPaused(queue, true);
    }

    public void Resume(string queue)
    {
        SetPaused(queue, false);
        Refresh();
    }

    private void SetPaused(string queue, bool paused)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queue);

        // Under the lock that also covers starting a job, so nothing starts after Pause has returned.
        lock (_gate)
        {
            _durable.SetPaused(queue, paused);
        }
    }

    public WorkSchedule Schedule(WorkSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ScheduleTimes.Validate(schedule);

        var modules = Modules.From(_modules(), WarnAboutDuplicate);
        var persistence = modules.OptionsOf(schedule.Request.Queue ?? "").Persistence;
        Validate(schedule.Request, modules, persistence);
        var store = StoreFor(persistence);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stopped, this);

            var existing = store.Schedules().FirstOrDefault(other => other.Id == schedule.Id);

            if (existing is not null && existing.Every == schedule.Every && existing.Cron == schedule.Cron)
            {
                schedule = schedule with { NextAt = existing.NextAt, LastAt = existing.LastAt };
            }
            else
            {
                var next = ScheduleTimes.Next(schedule with { NextAt = default }, Now, _time.LocalTimeZone)
                           ?? throw new ArgumentException($"'{schedule.Cron}' never comes.");
                schedule = schedule with { NextAt = next, LastAt = null };
            }

            store.SetSchedule(schedule);
            // The queue may have changed between durable and memory-only since last time.
            OtherThan(store).RemoveSchedule(schedule.Id);
        }

        Refresh();
        return schedule;
    }

    public bool Unschedule(string id)
    {
        lock (_gate)
        {
            // Not Any: that stops at the first one.
            return _stores.Count(store => store.RemoveSchedule(id)) > 0;
        }
    }

    // ---- looking ----

    public WorkItem Get(string id)
    {
        return _stores.Select(store => store.Get(id)).FirstOrDefault(item => item is not null);
    }

    public WorkPage List(WorkQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfNegative(query.Offset);

        var limit = Math.Clamp(query.Limit, 0, WorkQuery.MaxLimit);

        // Nobody knows how the page is divided between the stores, so each gives everything up to its end.
        var pages = _stores
            .Select(store => store.List(query with { Offset = 0, Limit = query.Offset + limit }))
            .ToArray();

        var items = pages.SelectMany(page => page.Items);
        items = query.OldestFirst
            ? items.OrderBy(item => item.AddedAt).ThenBy(item => item.Sequence)
            : items.OrderByDescending(item => item.AddedAt).ThenByDescending(item => item.Sequence);

        return new WorkPage(items.Skip(query.Offset).Take(limit).ToArray(), pages.Sum(page => page.Total));
    }

    public IReadOnlyList<WorkLogLine> Logs(string id, int limit = 1000)
    {
        return _stores.Select(store => store.Logs(id, limit)).FirstOrDefault(lines => lines.Count > 0) ?? [];
    }

    public IReadOnlyList<WorkQueueInfo> Queues()
    {
        var modules = Modules.From(_modules(), WarnAboutDuplicate);
        var paused = _durable.PausedQueues();
        var counts = _stores.SelectMany(store => store.Counts()).ToLookup(count => count.Queue);
        var missing = _stores.SelectMany(store => store.WaitingNames())
            .Where(waiting => !modules.Handlers.ContainsKey(waiting.Name))
            .ToLookup(waiting => waiting.Queue, waiting => waiting.Name);

        return modules.Queues.Keys
            .Concat(counts.Select(group => group.Key))
            .Concat(paused)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .Select(name => new WorkQueueInfo(
                name,
                modules.OptionsOf(name),
                paused.Contains(name),
                counts[name].GroupBy(count => count.State)
                    .ToDictionary(group => group.Key, group => group.Sum(count => count.Count)),
                missing[name].Distinct().ToArray()))
            .ToArray();
    }

    public IReadOnlyList<WorkSchedule> Schedules()
    {
        return _stores.SelectMany(store => store.Schedules()).OrderBy(schedule => schedule.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<WorkItem> WaitAsync(string id, CancellationToken cancellation = default)
    {
        TaskCompletionSource<WorkItem> waiter;

        // Under the lock, so the job cannot finish between looking at it and starting to wait.
        lock (_gate)
        {
            if (Get(id) is not { } item || item.State.IsFinished())
            {
                return Get(id);
            }

            if (_stopped)
            {
                throw new OperationCanceledException("The queue has stopped, so this job will not finish now.");
            }

            waiter = new TaskCompletionSource<WorkItem>(TaskCreationOptions.RunContinuationsAsynchronously);

            if (!_waiters.TryGetValue(id, out var waiters))
            {
                _waiters[id] = waiters = [];
            }

            waiters.Add(waiter);
        }

        try
        {
            return await waiter.Task.WaitAsync(cancellation).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                if (_waiters.TryGetValue(id, out var waiters) && waiters.Remove(waiter) && waiters.Count == 0)
                {
                    _waiters.Remove(id);
                }
            }
        }
    }

    // The lock must be held.
    private void ReleaseWaiters(string id, WorkItem item)
    {
        if (_waiters.Remove(id, out var waiters))
        {
            waiters.ForEach(waiter => waiter.TrySetResult(item));
        }
    }

    // The lock must be held.
    private void ReleaseWaitersOfDeletedJobs()
    {
        foreach (var id in _waiters.Keys.Where(id => Get(id) is null).ToArray())
        {
            ReleaseWaiters(id, null);
        }
    }

    // ---- events ----

    public IAsyncEnumerable<WorkEvent> Watch(CancellationToken cancellation = default)
    {
        // Not an iterator itself: the body of one only starts running when the first event is asked for, and
        // the caller expects to see everything that happens after this call.
        var channel = Channel.CreateBounded<WorkEvent>(
            new BoundedChannelOptions(WatchBuffer) { FullMode = BoundedChannelFullMode.DropOldest });

        lock (_watchers)
        {
            if (_stopping.IsCancellationRequested)
            {
                channel.Writer.Complete();
            }
            else
            {
                _watchers.Add(channel);
            }
        }

        return ReadAsync(channel, cancellation);
    }

    private async IAsyncEnumerable<WorkEvent> ReadAsync(Channel<WorkEvent> channel,
        [EnumeratorCancellation] CancellationToken cancellation)
    {
        try
        {
            await foreach (var workEvent in channel.Reader.ReadAllAsync(cancellation).ConfigureAwait(false))
            {
                yield return workEvent;
            }
        }
        finally
        {
            lock (_watchers)
            {
                _watchers.Remove(channel);
            }
        }
    }

    // The lock must be held: that is what puts events in the order in which things happened.
    private void Publish(WorkEventKind kind, WorkItem item)
    {
        _events.Writer.TryWrite(new WorkEvent(kind, item, Now));

        if (item.State.IsFinished())
        {
            ReleaseWaiters(item.Id, item);
        }
    }

    // The first job is the one the change was about; after it come the parents it unblocked or failed.
    private void PublishParents(IReadOnlyList<WorkItem> changed)
    {
        foreach (var parent in changed.Skip(1))
        {
            Publish(KindOf(parent), parent);
        }
    }

    private static WorkEventKind KindOf(WorkItem item)
    {
        return item.State switch
        {
            WorkState.Completed => WorkEventKind.Completed,
            WorkState.Failed => WorkEventKind.Failed,
            WorkState.Cancelled => WorkEventKind.Cancelled,
            _ => WorkEventKind.Waiting
        };
    }

    // Hands events on outside the lock, one at a time, so a slow observer delays other observers but no job.
    private async Task PumpEventsAsync()
    {
        await foreach (var workEvent in _events.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            lock (_watchers)
            {
                _watchers.ForEach(watcher => watcher.Writer.TryWrite(workEvent));
            }

            try
            {
                foreach (var observer in _modules().OfType<IWorkObserver>())
                {
                    Notify(observer, workEvent);
                }
            }
            catch (ObjectDisposedException)
            {
                // The container is being taken down, and its observers with it.
            }
        }

        CloseWatchers();
    }

    private void Notify(IWorkObserver observer, WorkEvent workEvent)
    {
        try
        {
            observer.OnWorkEvent(workEvent);
        }
        catch (Exception exception)
        {
            _logger?.Error(exception, "[Work] {0} failed on a job event", observer.GetType().FullName);
        }
    }

    private void CloseWatchers()
    {
        lock (_watchers)
        {
            _watchers.ForEach(watcher => watcher.Writer.TryComplete());
        }
    }

    // ---- modules and stores ----

    private IWorkStore StoreFor(WorkPersistence persistence)
    {
        return persistence == WorkPersistence.Durable ? _durable : _memory;
    }

    private IWorkStore OtherThan(IWorkStore store)
    {
        return store == _durable ? _memory : _durable;
    }

    private void WarnAboutDuplicate(string what)
    {
        lock (_warnedAbout)
        {
            if (!_warnedAbout.Add(what))
            {
                return;
            }
        }

        _logger?.Warning("[Work] More than one module provides {0}. The first by class name is used", what);
    }

    /// <summary>
    ///     The handlers and queue settings of the modules loaded at one moment. Made anew each time and not kept,
    ///     so a module that is unloaded is not held on to and one that is replaced is noticed.
    /// </summary>
    private sealed record Modules(
        IReadOnlyDictionary<string, IWorkHandler> Handlers,
        IReadOnlyDictionary<string, IWorkQueueDefinition> Queues)
    {
        public static Modules From(IEnumerable<IModule> modules, Action<string> onDuplicate)
        {
            var all = modules.ToArray();

            return new Modules(
                ByName(all.OfType<IWorkHandler>(), handler => handler.Name, "a handler for", onDuplicate),
                ByName(all.OfType<IWorkQueueDefinition>(), queue => queue.Name, "settings for the queue", onDuplicate));
        }

        public WorkQueueOptions OptionsOf(string queue)
        {
            return Queues.TryGetValue(queue, out var definition) ? definition.Options : WorkQueueOptions.Default;
        }

        private static Dictionary<string, T> ByName<T>(IEnumerable<T> modules, Func<T, string> name, string what,
            Action<string> onDuplicate)
        {
            var byName = new Dictionary<string, T>(StringComparer.Ordinal);

            // In a fixed order, so which of two wins does not depend on the order DLLs were found on disk.
            foreach (var module in modules.OrderBy(module => module.GetType().FullName, StringComparer.Ordinal))
            {
                if (!byName.TryAdd(name(module), module))
                {
                    onDuplicate($"{what} '{name(module)}'");
                }
            }

            return byName;
        }
    }
}
