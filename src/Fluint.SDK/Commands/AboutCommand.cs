//
// About.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Reflection;
using Fluint.Layer.Commands;

namespace Fluint.SDK.Commands;

[Command("about", "Shows which program is running: the name and version of the executable.",
    Access = CommandAccess.Read)]
public class About : Command<NoArguments>
{
    public override CommandResult Run(NoArguments arguments)
    {
        var assembly = Assembly.GetExecutingAssembly().GetName();

        return CommandResult.Ok(
            new { name = assembly.Name, version = assembly.Version?.ToString() },
            $"Working Assembly: {assembly}");
    }
}
