//
// Program.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using Fluint.Browser;
using Fluint.Layer;
using Fluint.Layer.Configuration;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Runtime;
using Fluint.Layer.Threading;
using Fluint.Layer.Windowing;
using Fluint.Windowing.Browser;

// The same way in as on the desktop: the modules are wired by the container and get a window. Only the loop belongs to the page, so
// Main is over before the first picture.
var began = Stopwatch.GetTimestamp();
using (var client = new HttpClient())
{
    await using var files = await client.GetStreamAsync(new Uri(new Uri(Page.Address()), "files.zip"));
    await ZipFile.ExtractToDirectoryAsync(files, AppContext.BaseDirectory, true);
}

Console.WriteLine($"Fluint: files in memory after {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms, in {AppContext.BaseDirectory}");
var workspace = new LevelWorkspace("/projects/none");
var manager = new InstanceManager(new StartupManifest(args, "", ""),
    modules => modules.SetActive("Fluint.Graphics.API.Common.UI.ImGuiPuppetJob", false), // There are no panels in a page yet.
    services =>
    {
        services.AddInstance(workspace);
        services.Prefer(typeof(IWindowProvider).FullName!, typeof(BrowserWindowProvider).FullName!);
        services.Prefer(typeof(IInputManager).FullName!, typeof(PageInput).FullName!);
        services.Prefer(typeof(IGestureManager).FullName!, typeof(PageGestures).FullName!);
        services.Prefer(typeof(IBackground).FullName!, typeof(Slices).FullName!);
    }, builtIn: BuiltIn.Modules());
var id = manager.CreateInstance<PageInstance>();
manager.Start(id);
var packet = manager.Instances[id].Packet;

// They are there to end what never ends. In a page the same work takes longer, and there are pictures in between.
var limits = packet.GetSingleton<IConfigurationManager>().Get<RunLimits>();
(limits.SecondsToGrow, limits.SecondsToTry, limits.SecondsPerTick) = (limits.SecondsToGrow * 20, limits.SecondsToTry * 20, limits.SecondsPerTick * 20);

var provider = packet.CreateScoped<IWindowProvider>();
var window = packet.CreateScoped<IWindow>();
provider.Adopt(window);
window.Puppet<Player>();
provider.Start();
Console.WriteLine($"Fluint: modules and window ready after {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms, backend {manager.GraphicsBackend}");
