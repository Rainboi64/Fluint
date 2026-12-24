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

    /// <summary>Whether <see cref="Invite" /> works now: the server is running.</summary>
    bool CanInvite => false;

    /// <summary>
    ///     Lets one program in for a while, under a name that Fluint gives it and not the program itself. For a module that starts
    ///     a program which works for one answer of a chat.
    /// </summary>
    /// <param name="caller">Who it is, in every command it runs. It has the rights of this caller.</param>
    /// <returns>Dispose it to shut the program out again. Null when the server is not running.</returns>
    CommandInvitation Invite(CommandCaller caller)
    {
        return null;
    }
}

/// <summary>Where a program that was invited connects to, and with what.</summary>
/// <param name="url">The address of the server.</param>
/// <param name="token">Its own secret, which is worth nothing any more when this is disposed. Never show it or write it into a log.</param>
/// <param name="end">Shuts the program out.</param>
public sealed class CommandInvitation(string url, string token, Action end) : IDisposable
{
    public string Url => url;

    public string Token => token;

    public void Dispose()
    {
        end();
    }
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
