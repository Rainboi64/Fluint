//
// Profiler.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.UI;

namespace Fluint.Diagnostics.Base.Commands;

[Command("profiler", "Shows how long each part of the last frame took.", Access = CommandAccess.Read)]
public class Profiler : Command<NoArguments>
{
    private readonly ModulePacket _packet;

    public Profiler(ModulePacket packet, ILogger logger)
    {
        _packet = packet;
    }

    public override CommandResult Run(NoArguments arguments)
    {
        var window = _packet.GetSingleton<IGuiInstanceManager>().Windows.FirstOrDefault();
        if (window is null)
        {
            return CommandResult.Error("Couldn't find window object");
        }

        var details = window.Profiler.GetDetails();
        var table = new ConsoleTable();
        table.AddColumn(new[] { "Keys", "Values" });
        foreach (var pair in details)
        {
            table.AddRow(pair.Key, pair.Value);
        }

        // A TimeSpan is not a JSON value; milliseconds are.
        var milliseconds = details.ToDictionary(pair => pair.Key, pair => pair.Value.TotalMilliseconds);

        return CommandResult.Ok(new { milliseconds }, table.ToMarkDownString());
    }
}
