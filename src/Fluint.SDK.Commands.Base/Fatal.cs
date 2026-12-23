// 
// Fatal.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

public class Fatal : ICommand
{
    private readonly ModulePacket _packet;

    public Fatal(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "fatal";

    public CommandResult Run(string[] args)
    {
        var logger = _packet.GetSingleton<ILogger>();
        foreach (var message in args)
        {
            logger.Fatal(message);
        }

        return CommandResult.Success;
        ;
    }
}