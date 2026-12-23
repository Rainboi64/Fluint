//
// Connect.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Net;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Networking.Client;
using Fluint.Layer.Networking.Server;

namespace Fluint.SDK.Commands.Base;

// Waits on the network.
[Command("connect", "Connects to a Fluint server.", Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class Connect : Command<Connect.Arguments>
{
    private readonly ModulePacket _packet;

    public Connect(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var client = _packet.GetSingleton<IClient>();

        if (client.IsConnected)
        {
            return CommandResult.Error("Already connected. Use 'disconnect' first.");
        }

        if (client.ClientInfo.ID == Guid.Empty)
        {
            // The user name is looked up here and is not the parameter's declared default: a default is part
            // of the command's public description, and that is no place for the name of the person logged in.
            client.ClientInfo = new ClientData { Username = arguments.Name ?? Environment.UserName, ID = Guid.NewGuid() };
        }

        client.Connect(new ServerData { IpAddress = arguments.Ip, Port = 3030, Name = "Fluint Server", TickDelay = 10 });

        return CommandResult.Success;
    }

    public sealed class Arguments
    {
        [Parameter("The server's IP address.")]
        public string Ip
        {
            get;
            init;
        } = IPAddress.Loopback.ToString();

        [Parameter("The name to show to other users. Left out: your user name on this computer.")]
        public string Name
        {
            get;
            init;
        }
    }
}
