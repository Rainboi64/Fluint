using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Work;

namespace Fluint.Layer.Runtime;

public class SdkInstance : IRuntime
{
    public void Create(int id, StartupManifest startupManifest, ModuleManifest moduleManifest, ModulePacket packet,
        InstanceManager parent)
    {
        Packet = packet;
        Parent = parent;
        Id = id;
        ModuleManifest = moduleManifest;
        StartupManifest = startupManifest;
    }

    public int Id
    {
        get;
        private set;
    }

    public InstanceManager Parent
    {
        get;
        private set;
    }

    public StartupManifest StartupManifest
    {
        get;
        private set;
    }

    public ModuleManifest ModuleManifest
    {
        get;
        private set;
    }

    public ModulePacket Packet
    {
        get;
        private set;
    }


    public void Start()
    {
        // Servers that offer the commands to other programs (the MCP server, when it is enabled). Started
        // here so that the console-only host has them too; in the editor this is a second, harmless call.
        CommandServers.StartAll(Packet);

        // The editor also does this when its window opens; whoever is second does nothing. Without a window there
        // is no such moment, so the console-only program relies on this line. The check is for a manifest that
        // was written before the queue existed, or one in which it is disabled.
        if (Packet.IsRegistered(typeof(IWorkQueue)))
        {
            Packet.GetSingleton<IWorkQueue>().Start();
        }

        var listener = Packet.CreateScoped<ICommandConsole>();
        listener.Listen();
    }

    public void Kill()
    {
    }
}