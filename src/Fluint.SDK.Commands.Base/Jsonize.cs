// 
// Jsonize.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Commands;
using Newtonsoft.Json;

namespace Fluint.SDK.Commands.Base;

public class Jsonize : ICommand
{
    private readonly ModulePacket _packet;

    public Jsonize(ModulePacket packet)
    {
        _packet = packet;
    }

    public string Command => "jsonize";

    public CommandResult Run(string[] args)
    {
        if (args.Length < 1)
        {
            CommandResult.Error("please an object to jsonize");
        }

        var memory = _packet.GetSingleton<ICommandVariables>().AsDictionary();

        var obj = memory[args[0]];
        return new CommandResult($"{JsonConvert.SerializeObject(obj, Formatting.Indented)}\n");
    }
}