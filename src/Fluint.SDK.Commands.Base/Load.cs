//
// Load.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;

namespace Fluint.SDK.Commands.Base;

// Reads files and waits on worker threads whose commands are marshalled to the main thread:
// run there, it would wait for commands that are waiting for it.
[Command("load", "Runs the commands in one or more script files (.flntsc). Commands are separated by ';'.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class Load : Command<Load.Arguments>
{
    private readonly ModulePacket _packet;

    public Load(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var console = _packet.CreateScoped<ICommandConsole>();
        var executed = 0;

        Parallel.ForEach(arguments.Paths, path =>
        {
            if (!File.Exists(path))
            {
                _packet.GetSingleton<ILogger>().Error("[{0}] \"{1}\":Path not found.", "Load", path);
                return;
            }

            var source = File.ReadAllText(path);
            var commands = source.Split(";", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var command in commands)
            {
                console.Execute(command);
                Interlocked.Increment(ref executed);
            }
        });

        return CommandResult.Ok(new { files = arguments.Paths.Length, commands = executed });
    }

    public sealed class Arguments
    {
        [Parameter("The script files to run.", FilePath = true)]
        public required string[] Paths
        {
            get;
            init;
        }
    }
}
