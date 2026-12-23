//
// ICommandServer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Runtime.CompilerServices;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;

namespace Fluint.Layer.Commands;

/// <summary>
///     Something that offers the command gateway to callers outside the process: the MCP server is one.
///     Each host (the editor, the console-only SDK) calls <see cref="Start" /> on every one it finds, once,
///     after its modules are ready. The host knows nothing else about them, so a server is an ordinary
///     optional module: remove or disable its DLL and it is gone.
/// </summary>
[Initialization(InitializationMethod.Instanced)]
public interface ICommandServer : IModule
{
    /// <summary>
    ///     Starts listening, if the start-up arguments or the server's configuration ask for it. A server that
    ///     is switched off does nothing here; that is the default. Must not throw: a server that cannot start
    ///     reports why and leaves the host running.
    /// </summary>
    void Start();
}

/// <summary>
///     What a host calls to start the command servers its modules brought along.
/// </summary>
public static class CommandServers
{
    // The packets that are already watched. It does not keep a packet alive.
    private static readonly ConditionalWeakTable<ModulePacket, object> Watched = new();

    /// <summary>
    ///     Calls <see cref="ICommandServer.Start" /> on every command server in <paramref name="packet" />.
    ///     Call it when commands can run: in the editor that is after the window loop has claimed the main
    ///     thread, so a call that arrives early waits for the first frame instead of running beside the
    ///     start-up code. Safe to call more than once. A server that a later swap brings in is started too.
    /// </summary>
    public static void StartAll(ModulePacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);

        if (Watched.TryAdd(packet, null))
        {
            packet.ModulesChanged += (_, change) =>
            {
                if (change.InstancedChanged)
                {
                    StartNow(packet);
                }
            };
        }

        StartNow(packet);
    }

    private static void StartNow(ModulePacket packet)
    {
        foreach (var server in packet.GetInstances<ICommandServer>())
        {
            try
            {
                server.Start();
            }
            catch (Exception e)
            {
                // A server is optional. One that breaks its promise not to throw does not stop the host.
                ConsoleHelper.WriteWarning($"{server.GetType().FullName} could not start: {e.Message}");
            }
        }
    }
}
