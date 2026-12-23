//
// Rebuild.cs
//
// Copyright (C) 2022 Yaman Alhalabi
//

using System.IO;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;

namespace Fluint.SDK.Commands.Base;

// Scans assemblies and writes a file; touches no editor state.
[Command("rebuild", "Scans a folder for module DLLs and writes the module manifest again.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class Rebuild : Command<Rebuild.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        var manifest = ModulesManager.GenerateManifest(arguments.Directory);

        var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(arguments.Manifest, json);

        return CommandResult.Ok(new { modules = manifest.Modules.Count(), manifest = arguments.Manifest });
    }

    public sealed class Arguments
    {
        [Parameter("The folder to scan.", FilePath = true)]
        public string Directory
        {
            get;
            init;
        } = "base";

        [Parameter("The manifest file to write.", FilePath = true)]
        public string Manifest
        {
            get;
            init;
        } = "moduleManifest.json";
    }
}
