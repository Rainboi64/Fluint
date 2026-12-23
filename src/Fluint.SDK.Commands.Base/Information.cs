//
// Information.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;

namespace Fluint.SDK.Commands.Base;

[Command("information", "Writes a line to the log at the information level.", Access = CommandAccess.Write)]
public class Information : Command<Information.Arguments>
{
    private readonly ModulePacket _packet;

    public Information(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        _packet.GetSingleton<ILogger>().Information(arguments.Message);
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
