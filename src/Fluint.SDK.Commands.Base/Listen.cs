// 
// Listen.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System.Net;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Networking.Server;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

// Runs the server loop and does not return until the server stops.
[CommandThread(CommandThread.Caller)]
public class Listen : ICommand
{
    private readonly ModulePacket _packet;

    public Listen(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "listen";

    public CommandResult Run(string[] args)
    {
        var server = _packet.GetSingleton<IServer>();

        var ip = IPAddress.Loopback.ToString();
        if (args.Length > 0)
        {
            ip = args[0];
        }

        server.ServerInfo = new ServerData { IpAddress = ip, Port = 3030, Name = "SDK Server", TickDelay = 10 };
        server.Start();

        return CommandResult.Success;
    }
}