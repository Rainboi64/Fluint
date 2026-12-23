# Background jobs

`IWorkQueue` runs jobs in the background, in the style of [BullMQ](https://docs.bullmq.io). The jobs are rows in
Fluint's SQLite application database instead of keys in Redis, and the workers are inside the program.

It is not the same thing as `IJob`. An `IJob` is a lifecycle hook: called at a fixed moment, on the thread that
reached that moment, and forgotten. A queued job is a stored request that can wait, be retried, listed and
cancelled, and survive a restart.

## Adding a kind of job

Write a class that implements `IWorkHandler` in any module. It is found by its `Name`; there is nothing to register.

```csharp
public class BakeLightsHandler : IWorkHandler
{
    public string Name => "bake-lights";

    public async Task<object> RunAsync(IWorkContext work, CancellationToken cancellation)
    {
        var settings = work.Data<BakeSettings>();

        for (var i = 0; i < settings.Lights; i++)
        {
            await BakeOne(i, cancellation);
            work.ReportProgress(100 * (i + 1) / settings.Lights);
        }

        return new { baked = settings.Lights };
    }
}
```

Then add jobs from anywhere:

```csharp
var added = queue.Add(new WorkRequest
{
    Name = "bake-lights",
    Data = WorkJson.From(new { lights = 12 }),
    Origin = WorkOrigin.System("MyModule"),
    Attempts = 3,
    Backoff = WorkBackoff.Exponential(TimeSpan.FromSeconds(1))
});
```

Or from the console: `work-add bake-lights {"lights":12} --attempts 3`. `help work-add` lists the options.

## Managing jobs from the console

| To | Use |
|---|---|
| look around | `work-queues`, `work-list`, `work-handlers`, `work-schedules` |
| inspect one job | `work-show`, `work-logs`, `work-wait` |
| add jobs | `work-add`, `work-schedule`, `work-unschedule` |
| change one job | `work-retry`, `work-cancel`, `work-promote`, `work-remove` |
| change a queue | `work-pause`, `work-resume`, `work-clean` |

## Rules for handlers

* **Running twice must be harmless.** A job runs at least once, not exactly once. If the program dies after the
  work was done but before that was saved, the job runs again.
* **Look at the cancellation token.** Cancelling, stopping and unloading all go through it. A handler that ignores it
  cannot be stopped, only abandoned, and its result is then thrown away.
* **Handlers do not run on the main thread.** Use `IMainThreadDispatcher` to touch the scene or the UI.
* **Keep nothing in fields.** Modules can be replaced while the program runs. What has to survive belongs in the
  job's data, its progress or the database.

## Queue settings

A queue exists as soon as a job names it. To change its defaults (one job at a time, stored on disk), implement
`IWorkQueueDefinition`; `ImportQueue` in `Fluint.IO.Base` is an example. A queue with `WorkPersistence.Memory`
forgets its jobs when the program ends.
