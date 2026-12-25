//
// PageInstance.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Jobs;
using Fluint.Layer.Runtime;

namespace Fluint.Browser;

/// <summary>Fluint in a page.</summary>
internal sealed class PageInstance : IRuntime
{
    private IJobManager? _jobs;

    public int Id
    {
        get;
        private set;
    }

    public InstanceManager? Parent
    {
        get;
        private set;
    }

    public StartupManifest StartupManifest
    {
        get;
        private set;
    }

    public ModuleManifest? ModuleManifest
    {
        get;
        private set;
    }

    public ModulePacket? Packet
    {
        get;
        private set;
    }

    public void Create(int id, StartupManifest startupManifest, ModuleManifest moduleManifest, ModulePacket packet, InstanceManager parent)
    {
        (Id, StartupManifest, ModuleManifest, Packet, Parent) = (id, startupManifest, moduleManifest, packet, parent);
        _jobs = packet.CreateScoped<IJobManager>();
    }

    public void Start()
    {
        _jobs!.Invoke(JobSchedule.Startup, null);
        _jobs.Invoke(JobSchedule.Background, null);
    }

    public void Kill()
    {
        _jobs!.StopAll();
    }
}
