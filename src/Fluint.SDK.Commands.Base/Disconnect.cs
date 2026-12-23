//
// Disconnect.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Networking.Client;

namespace Fluint.SDK.Commands.Base;

// Waits on the network.
[Command("disconnect", "Disconnects from the Fluint server.", Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class Disconnect : Command<NoArguments>
{
    private readonly ModulePacket _packet;

    public Disconnect(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(NoArguments arguments)
    {
        var client = _packet.GetSingleton<IClient>();
        client.Disconnect();

        return CommandResult.Success;
    }
}
