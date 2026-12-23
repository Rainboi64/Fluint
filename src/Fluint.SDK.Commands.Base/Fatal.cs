//
// Fatal.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;

namespace Fluint.SDK.Commands.Base;

[Command("fatal", "Writes a line to the log at the fatal level.", Access = CommandAccess.Write)]
public class Fatal : Command<Fatal.Arguments>
{
    private readonly ModulePacket _packet;

    public Fatal(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        _packet.GetSingleton<ILogger>().Fatal(arguments.Message);
        return CommandResult.Success;
    }

    public sealed class Arguments
    {
        [Parameter("The text to log.", Rest = true)]
        public required string Message
        {
            get;
            init;
        }
    }
}
