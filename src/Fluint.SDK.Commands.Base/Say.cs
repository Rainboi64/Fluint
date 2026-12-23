// 
// Say.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Networking.Client;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

// Waits on the network.
[CommandThread(CommandThread.Caller)]
public class Say : ICommand
{
    private readonly ModulePacket _packet;

    public Say(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "say";

    public CommandResult Run(string[] args)
    {
        var client = _packet.GetSingleton<IClient>();
        foreach (var message in args)
        {
            client.SendMessage(message);
        }

        return CommandResult.Success;
    }
}