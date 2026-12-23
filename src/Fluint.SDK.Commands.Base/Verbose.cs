//
// Verbose.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;

namespace Fluint.SDK.Commands.Base;

[Command("verbose", "Writes a line to the log at the verbose level.", Access = CommandAccess.Write)]
public class Verbose : Command<Verbose.Arguments>
{
    private readonly ModulePacket _packet;

    public Verbose(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        _packet.GetSingleton<ILogger>().Verbose(arguments.Message);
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
