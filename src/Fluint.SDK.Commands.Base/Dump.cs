//
// Dump.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Linq;
using System.Text;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;

namespace Fluint.SDK.Commands.Base;

[Command("dump", "Lists the console variables made with 'create'.", Access = CommandAccess.Read)]
public class Dump : Command<NoArguments>
{
    private readonly ModulePacket _packet;

    public Dump(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(NoArguments arguments)
    {
        var variables = _packet.GetSingleton<ICommandVariables>().AsDictionary();

        var builder = new StringBuilder();

        foreach (var (name, obj) in variables)
        {
            builder.AppendLine($"{name} => {obj}");
        }

        builder.AppendLine($"Count: {variables.Count}");

        // Only names and type names leave here. The objects themselves are live modules, not data.
        var data = variables.ToDictionary(pair => pair.Key, pair => pair.Value?.GetType().FullName);

        return CommandResult.Ok(data, builder.ToString());
    }
}
