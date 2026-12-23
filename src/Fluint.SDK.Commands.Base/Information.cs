// 
// Information.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

public class Information : ICommand
{
    private readonly ModulePacket _packet;

    public Information(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "information";

    public CommandResult Run(string[] args)
    {
        var logger = _packet.GetSingleton<ILogger>();
        foreach (var message in args)
        {
            logger.Information(message);
        }

        return CommandResult.Success;
        ;
    }
}