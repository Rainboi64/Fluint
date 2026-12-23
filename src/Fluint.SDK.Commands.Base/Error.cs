//
// Error.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;

namespace Fluint.SDK.Commands.Base;

[Command("error", "Writes a line to the log at the error level.", Access = CommandAccess.Write)]
public class Error : Command<Error.Arguments>
{
    private readonly ModulePacket _packet;

    public Error(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        _packet.GetSingleton<ILogger>().Error(arguments.Message);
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
