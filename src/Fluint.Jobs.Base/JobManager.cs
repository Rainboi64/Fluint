//
// JobManager.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Jobs;
using Fluint.Layer.Miscellaneous;

namespace Fluint.Tasks.Base;

/// <summary>Runs jobs by schedule. Follows module swaps: see <see cref="StartLateJobs" />.</summary>
public class JobManager : IJobManager
{
    // The schedules that happen once. A job that arrives after its moment must be started separately.
    private static readonly JobSchedule[] Once = [JobSchedule.Startup, JobSchedule.Background];

    private readonly InstancedView<Dictionary<JobSchedule, IJob[]>> _jobs;
    private readonly Dictionary<JobSchedule, JobArgs> _past = [];
    private readonly List<Task> _runningBackgroundTasks = [];

    // Which jobs of the "once" schedules this manager has started. Weak, so it does not keep a replaced job alive.
    private readonly ConditionalWeakTable<IJob, object> _started = [];

    public JobManager(ModulePacket packet)
    {
        _jobs = packet.ViewInstances(modules => modules.OfType<IJob>()
            .GroupBy(job => job.Schedule)
            .ToDictionary(group => group.Key, group => group.OrderBy(job => job.Priority).ToArray()));

        // Build the jobs now, so that one that cannot be built is reported at startup.
        _ = _jobs.Value;

        // A handler must not keep this manager alive as long as the packet, so it only holds a weak reference.
        var self = new WeakReference<JobManager>(this);
        packet.ModulesChanged += (_, _) =>
        {
            if (self.TryGetTarget(out var manager))
            {
                manager.StartLateJobs();
            }
        };
    }

    public void Invoke(JobSchedule schedule, JobArgs args)
    {
        if (!Enum.IsDefined(schedule))
        {
            throw new NotImplementedException("Couldn't find schedule.");
        }

        if (Once.Contains(schedule))
        {
            _past[schedule] = args;
        }

        foreach (var job in _jobs.Value.GetValueOrDefault(schedule, []))
        {
            Start(job, schedule, args);
        }
    }

    /// <summary>
    ///     After a swap: starts the startup and background jobs that are new, because their moment has passed.
    ///     The ones that were there before are not started a second time.
    /// </summary>
    private void StartLateJobs()
    {
        foreach (var (schedule, args) in _past.ToArray())
        {
            foreach (var job in _jobs.Value.GetValueOrDefault(schedule, []))
            {
                if (!_started.TryGetValue(job, out _))
                {
                    Start(job, schedule, args);
                }
            }
        }
    }

    private void Start(IJob job, JobSchedule schedule, JobArgs args)
    {
        if (!Once.Contains(schedule))
        {
            job.Start(args);
            return;
        }

        _started.AddOrUpdate(job, args);

        if (schedule == JobSchedule.Startup)
        {
            job.Start(args);
            return;
        }

        _runningBackgroundTasks.RemoveAll(task => task.IsCompleted);
        _runningBackgroundTasks.Add(Task.Run(() =>
        {
            try
            {
                job.Start(args);
            }
            catch (Exception exception)
            {
                // Nobody awaits this task, so an exception that escaped would sit inside it unseen: the job
                // would just stop.
                ConsoleHelper.WriteError($"Background job {job.GetType().Name} failed: {exception}");
            }
        }));
    }

    public void Invoke(JobSchedule schedule)
    {
        Invoke(schedule, new JobArgs(this));
    }

    public void StopAll()
    {
        // Task.Dispose() does not stop a task. It only frees the wait handle of one that has finished, and
        // throws on one that is still running. A running job can only stop itself (see IJob), and its
        // thread-pool thread is a background thread, so it ends with the process.
        foreach (var task in _runningBackgroundTasks)
        {
            if (task.IsCompleted)
            {
                task.Dispose();
            }
        }

        _runningBackgroundTasks.RemoveAll(task => task.IsCompleted);
    }
}