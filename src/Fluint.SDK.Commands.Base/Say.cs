//
// Say.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Networking.Client;

namespace Fluint.SDK.Commands.Base;

// Waits on the network.
[Command("say", "Sends a chat message to the server you are connected to.", Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class Say : Command<Say.Arguments>
{
    private readonly ModulePacket _packet;

    public Say(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        _packet.GetSingleton<IClient>().SendMessage(arguments.Message);

        return CommandResult.Success;
    }

    public sealed class Arguments
    {
        [Parameter("The message to send.", Rest = true)]
        public required string Message
        {
            get;
            init;
        }
    }
}
