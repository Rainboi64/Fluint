//
// Program.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using Fluint.Browser;
using Fluint.Input.Base;
using Fluint.Layer;
using Fluint.Layer.Configuration;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Runtime;
using Fluint.Layer.Storage;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Layer.Windowing;
using Fluint.Runtime;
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
CommandKey.IsMac = Page.IsMac();
var workspace = new LevelWorkspace("/projects/none");
if (Page.Option("open") == "")
{
    workspace.Start.Show(); // Nobody has said what to open, so the person is asked.
}

var manager = new InstanceManager(new StartupManifest(args, "", ""),
    configureServices: services =>
    {
        services.AddInstance(workspace);
        services.AddInstance<IApplicationStorage>(new PageStorage(new PageStates(Page.Recall("state"), text => Page.Keep("state", text))));
        services.AddInstance<IOutsideFiles>(new OutsideFiles());
        services.AddInstance<IProjectShelf>(new Shelf(PageStore.Only));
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

// The browser opens a window of its own with Cmd+N and does not ask anybody.
packet.GetSingleton<IConfigurationManager>().Add(new InputBindingsConfiguration(new Dictionary<string, List<Binding>>
{
    ["default"] = [new Binding { Tag = "map.file.new", MainCombination = [Key.LeftAlt, Key.N], SecondaryCombination = [] }]
}));

try
{
    var provider = packet.CreateScoped<IWindowProvider>();
    var window = packet.CreateScoped<IWindow>();
    provider.Adopt(window);
    window.Puppet<Host>();
    ScreenHost.Show(packet, args, window);
    provider.Start();
}
catch (Exception exception)
{
    // The browser says nothing of its own about what goes wrong in here.
    Console.Error.WriteLine(exception);
    throw;
}

Console.WriteLine($"Fluint: modules and window ready after {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms, backend {manager.GraphicsBackend}");
