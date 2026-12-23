//
// DeviceShutdownJob.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Jobs;

namespace Fluint.Graphics.API.Common;

/// <summary>
///     Runs while the window is closing and still exists: the last moment at which GPU objects can be deleted.
/// </summary>
public class DeviceShutdownJob : IJob
{
    private readonly ModulePacket _packet;

    public DeviceShutdownJob(ModulePacket packet)
    {
        _packet = packet;
    }

    public JobSchedule Schedule => JobSchedule.WindowDisposing;
    public int Priority => 0;

    public void Start(JobArgs args)
    {
        _packet.GetSingleton<IGraphicsDevice>().Dispose();
    }
}
