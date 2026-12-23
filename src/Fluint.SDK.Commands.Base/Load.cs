// 
// Load.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.IO;
using System.Threading.Tasks;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

// Reads files and waits on worker threads whose commands are marshalled to the main thread:
// run there, it would wait for commands that are waiting for it.
[CommandThread(CommandThread.Caller)]
[Module("Load Command", "Loads and evaluates commands from filestream seperated by semicolons",
    "use this command to load .flntsc files")]
public class Load : ICommand
{
    private readonly ModulePacket _packet;

    public Load(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "load";

    public CommandResult Run(string[] args)
    {
        var listener = _packet.CreateScoped<ICommandConsole>();

        Parallel.ForEach(args, argument =>
        {
            if (!File.Exists(argument))
            {
                _packet.GetSingleton<ILogger>().Error("[{0}] \"{1}\":Path not found.", "Load", argument);
                return;
            }

            var source = File.ReadAllText(argument);
            var commands = source.Split(";", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var command in commands)
            {
                listener.Execute(command);
            }
        });

        return CommandResult.Success;
    }
}