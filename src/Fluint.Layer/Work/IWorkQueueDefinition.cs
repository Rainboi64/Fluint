//
// IWorkQueueDefinition.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Work;

/// <summary>
///     The settings of one named queue. A module adds one small class per queue it cares about; a queue nobody
///     defines exists all the same, with <see cref="WorkQueueOptions.Default" />.
/// </summary>
/// <remarks>
///     A class found by the container rather than a call such as <c>Configure("import", ...)</c>, because then
///     there is no moment at which it has to be called, and replacing the module replaces the settings.
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IWorkQueueDefinition : IModule
{
    string Name
    {
        get;
    }

    WorkQueueOptions Options
    {
        get;
    }
}

public enum WorkPersistence
{
    /// <summary>In the application database: the jobs are still there after a restart or a crash.</summary>
    Durable,

    /// <summary>
    ///     Gone when the program ends. For work that means nothing without the session it belongs to. The jobs do
    ///     survive a module being replaced, because the host holds them, not the module.
    /// </summary>
    Memory
}

/// <summary>
///     How long finished jobs are kept. A job goes when either limit is passed.
/// </summary>
public sealed record WorkRetention(int MaxCount, TimeSpan MaxAge);

public sealed record WorkQueueOptions
{
    public static readonly WorkQueueOptions Default = new();

    /// <summary>
    ///     How many jobs of this queue may run at the same time. 1 also means strictly in order.
    /// </summary>
    public int Concurrency
    {
        get;
        init;
    } = 1;

    /// <summary>
    ///     Where newly added jobs are kept. Changing it leaves existing jobs where they are; they still run.
    /// </summary>
    public WorkPersistence Persistence
    {
        get;
        init;
    } = WorkPersistence.Durable;

    /// <summary>
    ///     How many times a job may be found abandoned by a crashed process and be started again. One more and it
    ///     fails, because a job that is running every time the program dies is probably what kills it.
    /// </summary>
    public int MaxStalls
    {
        get;
        init;
    } = 1;

    /// <summary>Applies to completed jobs, and separately to cancelled ones.</summary>
    public WorkRetention KeepCompleted
    {
        get;
        init;
    } = new(200, TimeSpan.FromDays(7));

    /// <summary>Failed jobs are kept longer, because somebody may want to look at them.</summary>
    public WorkRetention KeepFailed
    {
        get;
        init;
    } = new(1000, TimeSpan.FromDays(30));
}
