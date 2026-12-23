using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;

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

        var listener = Packet.CreateScoped<ICommandConsole>();
        listener.Listen();
    }

    public void Kill()
    {
    }
}