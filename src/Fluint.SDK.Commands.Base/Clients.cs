//
// Clients.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Networking.Server;

namespace Fluint.SDK.Commands.Base;

[Command("clients", "Lists the clients connected to this machine's server.", Access = CommandAccess.Read)]
public class Clients : Command<NoArguments>
{
    private readonly ModulePacket _packet;

    public Clients(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(NoArguments arguments)
    {
        var clients = _packet.GetSingleton<IServer>().Clients
            .Select(client => new { username = client.Username, id = client.ID.ToString() })
            .ToList();

        return CommandResult.Ok(clients);
    }
}
