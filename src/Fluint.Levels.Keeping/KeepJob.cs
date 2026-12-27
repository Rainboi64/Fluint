//
// KeepJob.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Jobs;
using Fluint.Layer.Levels.Keeping;

namespace Fluint.Levels.Keeping;

/// <summary>Looks once per frame, whatever the window shows.</summary>
public sealed class KeepJob(IKeptWork? kept = null) : IJob
{
    public JobSchedule Schedule => JobSchedule.WindowUpdate;

    public int Priority => 100;

    public void Start(JobArgs args)
    {
        kept?.Update();
    }
}
