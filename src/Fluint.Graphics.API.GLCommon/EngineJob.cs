//
// EngineJob.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Jobs;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     Runs once the window has created the OpenGL context: lets the device inspect the context and switch on
///     error reporting before anything is drawn.
/// </summary>
public class EngineJob : IJob
{
    private readonly ModulePacket _packet;

    public EngineJob(ModulePacket packet)
    {
        _packet = packet;
    }

    public JobSchedule Schedule => JobSchedule.WindowReady;
    public int Priority => 1;

    public void Start(JobArgs args)
    {
        GLDevice.From(_packet.GetSingleton<IGraphicsDevice>()).InitializeContext();
    }
}

/// <summary>
///     Runs while the window is closing and the context still exists: the last moment at which OpenGL objects can
///     be deleted.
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
