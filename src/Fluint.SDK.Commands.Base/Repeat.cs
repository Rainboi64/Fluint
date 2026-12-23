//
// Repeat.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;

namespace Fluint.SDK.Commands.Base;

// Each repetition is marshalled on its own, so the window keeps drawing between them.
[Command("repeat", "Runs another command several times in a row.", Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class Repeat : Command<Repeat.Arguments>
{
    private readonly ModulePacket _packet;

    public Repeat(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var runner = _packet.CreateScoped<ICommandRunner>();

        var messages = new List<string>();
        var failures = 0;

        for (var i = 0; i < arguments.Count; i++)
        {
            var result = runner.Run(arguments.Command, arguments.CommandArguments);

            // The inner command no longer prints for itself, so what it said is passed on from here.
            if (result.Message is not null)
            {
                messages.Add(result.Message);
            }

            if (result.Status == CommandStatus.Failure)
            {
                failures++;
            }
        }

        return new CommandResult(
            failures == 0 ? CommandStatus.Success : CommandStatus.Failure,
            new { runs = arguments.Count, failures },
            messages.Count == 0 ? null : string.Join('\n', messages));
    }

    public sealed class Arguments
    {
        [Parameter("How many times to run the command.", Minimum = 0)]
        public required int Count
        {
            get;
            init;
        }

        [Parameter("The command to run.")]
        public required string Command
        {
            get;
            init;
        }

        [Parameter("The arguments of that command, as they would be typed.", Name = "arguments", Rest = true)]
        public string[] CommandArguments
        {
            get;
            init;
        } = [];
    }
}
