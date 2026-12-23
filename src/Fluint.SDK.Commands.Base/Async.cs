using System;
using System.Threading;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;

namespace Fluint.SDK.Commands.Base;

// Only starts a thread. The command it runs is marshalled by the runner like any other.
// Dangerous: it runs another command by name, so whoever may call it may call everything.
[Command("async", "Runs another command on a background thread and returns at once.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class Async : Command<Async.Arguments>
{
    private readonly ModulePacket _packet;

    public Async(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var runner = _packet.CreateScoped<ICommandRunner>();
        var logger = _packet.GetSingleton<ILogger>();

        var command = arguments.Command;
        var commandArguments = arguments.CommandArguments;

        // An exception that escapes a thread's entry method ends the whole process, so everything that can
        // fail inside the thread is caught there and logged.
        var thread = new Thread(() =>
        {
            try
            {
                var result = runner.Run(command, commandArguments);

                if (result.Status == CommandStatus.Failure)
                {
                    logger.Error("[{0}] '{1}' failed: {2}", "Async", command, result.Message);
                }
                else if (result.Message is not null)
                {
                    // Nobody is waiting for this result, so the log is the only place its answer can go.
                    logger.Information("[{0}] '{1}': {2}", "Async", command, result.Message);
                }
            }
            catch (Exception e)
            {
                logger.Error(e, "[{0}] '{1}' threw", "Async", command);
            }
        })
        {
            // A background thread does not keep the process alive after the window closes.
            IsBackground = true,
            Name = $"async {command}"
        };

        thread.Start();

        return CommandResult.Success;
    }

    public sealed class Arguments
    {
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
