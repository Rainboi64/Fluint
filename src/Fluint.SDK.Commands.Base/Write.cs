// 
// Write.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using System.IO;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

// The inner command is marshalled on its own; the file is written off the main thread.
[CommandThread(CommandThread.Caller)]
public class Write : ICommand
{
    private readonly ModulePacket _packet;

    public Write(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "write";

    public CommandResult Run(string[] args)
    {
        var length = args.Length;
        if (length < 2)
        {
            return CommandResult.Error(
                "Invalid arguments, please supply the file you want to output to in the following format 'write {filename} {command}'.");
        }

        var parser = _packet.CreateScoped<ICommandRunner>();

        var output = parser.Parse(args[1], args.Skip(2).ToArray());
        File.WriteAllText(args[0], output.Data?.ToString() ?? string.Empty);

        return output;
    }
}