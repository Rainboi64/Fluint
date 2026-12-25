//
// Program.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using System.IO;
using Fluint.Browser;
using Fluint.Layer;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Runtime;

// <zipped project> <seconds>: what fluintRun(seconds) gives in the page.
var folder = Directory.CreateTempSubdirectory("fluint-run-").FullName;
try
{
    var workspace = new LevelWorkspace(folder);
    var manager = new InstanceManager(new StartupManifest([], "", ""), configureServices: services => services.AddInstance(workspace), builtIn: BuiltIn.Modules());
    var packet = manager.Instances[manager.CreateInstance<PageInstance>()].Packet;
    var projects = new Projects(workspace, packet.GetSingleton<ILevelDocuments>(), packet.GetSingleton<ILevelEditor>(), folder);
    var level = projects.Open(Path.GetFileName(args[0]), File.ReadAllBytes(args[0]));
    Console.WriteLine(Run.Measure(level, packet.GetSingleton<ILevelRunner>(), double.Parse(args[1], CultureInfo.InvariantCulture)));
}
finally
{
    Directory.Delete(folder, true);
}
