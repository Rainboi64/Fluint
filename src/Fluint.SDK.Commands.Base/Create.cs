//
// Create.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;

namespace Fluint.SDK.Commands.Base;

// Dangerous: it builds any module by type name, and constructors can do anything.
[Command("create", "Creates (or fetches) a module by its interface name and stores it in a console variable.",
    Access = CommandAccess.Dangerous)]
public class Create : Command<Create.Arguments>
{
    private readonly ModulePacket _packet;

    public Create(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        object result = null;

        var transient = _packet.ScopedMappings.Keys.FirstOrDefault(type => type.FullName == arguments.Type);
        var singleton = _packet.SingletonMappings.Keys.FirstOrDefault(type => type.FullName == arguments.Type);

        if (singleton is not null)
        {
            result = _packet.SingletonMappings[singleton];
        }
        else if (transient is not null)
        {
            result = _packet.FetchAndCreateInstance(_packet.ScopedMappings[transient]);
        }
        else
        {
            return CommandResult.Error($"No transient or singleton module interface is called '{arguments.Type}'.");
        }

        _packet.GetSingleton<ICommandVariables>().Add(arguments.Name, result);

        return CommandResult.Ok(
            new { name = arguments.Name, type = result.GetType().FullName },
            $"{arguments.Name} => {result}");
    }

    public sealed class Arguments
    {
        [Parameter("Full name of the module interface, for example Fluint.Layer.Diagnostics.ILogger.")]
        public required string Type
        {
            get;
            init;
        }

        [Parameter("Name of the console variable to store it in.")]
        public required string Name
        {
            get;
            init;
        }
    }
}
