//
// Manifest.cs
//
// Copyright (C) 2022 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;

namespace Fluint.SDK.Commands.Base;

[Command("manifest", "Lists the modules in the module manifest and whether each one is active.",
    Access = CommandAccess.Read)]
public class Manifest : Command<NoArguments>
{
    private readonly ModulePacket _packet;

    public Manifest(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(NoArguments arguments)
    {
        var manifest = _packet.CurrentRuntime?.ModuleManifest;

        if (manifest is null)
        {
            return CommandResult.Error("This program was started without a module manifest.");
        }

        var modules = manifest.Modules
            .OrderBy(module => module.Abstraction, System.StringComparer.Ordinal)
            .Select(module => new
            {
                @interface = module.Abstraction,
                implementation = module.Implementation,
                assembly = ModuleAssemblyName(module.Assembly),
                // Not ToString(): Transient and Scoped share a value, and .NET does not promise which name it prints.
                lifetime = module.InitializationMethod switch
                {
                    InitializationMethod.Singleton => "singleton",
                    InitializationMethod.Instanced => "instanced",
                    _ => "transient"
                },
                active = manifest.IsActive(module)
            })
            .ToList();

        return CommandResult.Ok(new { count = modules.Count, modules }, manifest.ToString());
    }

    private static string ModuleAssemblyName(string fullName)
    {
        var comma = fullName?.IndexOf(',') ?? -1;
        return comma < 0 ? fullName : fullName![..comma];
    }
}
