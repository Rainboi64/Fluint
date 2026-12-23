// 
// Dump.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System.Text;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands.Base;

public class Dump : ICommand
{
    private readonly ModulePacket _packet;

    public Dump(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "dump";

    public CommandResult Run(string[] args)
    {
        var memory = _packet.GetSingleton<ICommandVariables>().AsDictionary();

        var builder = new StringBuilder();

        foreach (var (name, obj) in memory)
        {
            builder.AppendLine($"{name} => {obj}");
        }

        builder.AppendLine($"Count: {memory.Count}");

        return new CommandResult(builder.ToString());
    }
}