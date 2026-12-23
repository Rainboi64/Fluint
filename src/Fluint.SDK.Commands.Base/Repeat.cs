// 
// Repeat.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

// Each repetition is marshalled on its own, so the window keeps drawing between them.
[CommandThread(CommandThread.Caller)]
public class Repeat : ICommand
{
    private readonly ModulePacket _packet;

    public Repeat(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "repeat";

    public CommandResult Run(string[] args)
    {
        var length = args.Length;
        if (length < 2)
        {
            return CommandResult.Error(
                "Invalid arguments, please supply the amount of times the command will be executed in the following format 'repeat {count} {command}'.");
        }

        if (!int.TryParse(args[0], out var count))
        {
            return CommandResult.Error(
                "Invalid arguments, please supply the amount of times the command will be executed in the following format 'repeat {count} {command}'.");
        }

        var parser = _packet.CreateScoped<ICommandRunner>();

        for (var i = 0; i < count; i++)
        {
            parser.Parse(args[1], args.Skip(2).ToArray());
        }

        return CommandResult.Success;
    }
}