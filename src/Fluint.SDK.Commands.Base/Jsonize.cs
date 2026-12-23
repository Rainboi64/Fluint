//
// Jsonize.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Newtonsoft.Json;

namespace Fluint.SDK.Commands.Base;

// Dangerous although it only reads: turning an arbitrary live object into JSON calls every property getter
// it has, and nothing says those are free of side effects.
[Command("jsonize", "Shows a console variable as JSON.", Access = CommandAccess.Dangerous)]
public class Jsonize : Command<Jsonize.Arguments>
{
    private readonly ModulePacket _packet;

    public Jsonize(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(Arguments arguments)
    {
        var variables = _packet.GetSingleton<ICommandVariables>().AsDictionary();

        if (!variables.TryGetValue(arguments.Name, out var value))
        {
            return CommandResult.Error($"There is no console variable called '{arguments.Name}'. 'dump' lists them.");
        }

        var json = JsonConvert.SerializeObject(value, Formatting.Indented);

        // Parsed back into a plain JSON value, so the data is a tree of values and no longer the object.
        using var document = JsonDocument.Parse(json);
        return CommandResult.Ok(document.RootElement.Clone(), json + "\n");
    }

    public sealed class Arguments
    {
        [Parameter("Name of the console variable.")]
        public required string Name
        {
            get;
            init;
        }
    }
}
