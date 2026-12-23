//
// Listen.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Net;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Networking.Server;

namespace Fluint.SDK.Commands.Base;

// Runs the server loop and does not return until the server stops.
[Command("listen", "Starts a Fluint server and serves until it stops.", Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class Listen : Command<Listen.Arguments>
{
    private readonly ModulePacket _packet;

    public Listen(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var server = _packet.GetSingleton<IServer>();

        server.ServerInfo = new ServerData { IpAddress = arguments.Ip, Port = 3030, Name = "SDK Server", TickDelay = 10 };
        server.Start();

        return CommandResult.Success;
    }

    public sealed class Arguments
    {
        [Parameter("The IP address to listen on.")]
        public string Ip
        {
            get;
            init;
        } = IPAddress.Loopback.ToString();
    }
}
