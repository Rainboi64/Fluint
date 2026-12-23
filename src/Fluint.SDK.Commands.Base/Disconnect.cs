// 
// Disconnect.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Networking.Client;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

// Waits on the network.
[CommandThread(CommandThread.Caller)]
public class Disconnect : ICommand
{
    private readonly ModulePacket _packet;

    public Disconnect(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "disconnect";

    public CommandResult Run(string[] args)
    {
        var client = _packet.GetSingleton<IClient>();
        client.Disconnect();

        return CommandResult.Success;
    }
}