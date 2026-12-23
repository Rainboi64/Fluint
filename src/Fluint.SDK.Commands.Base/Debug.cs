//
// Debug.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;

namespace Fluint.SDK.Commands.Base;

[Command("debug", "Writes a line to the log at the debug level.", Access = CommandAccess.Write)]
public class Debug : Command<Debug.Arguments>
{
    private readonly ModulePacket _packet;

    public Debug(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        _packet.GetSingleton<ILogger>().Debug(arguments.Message);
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
