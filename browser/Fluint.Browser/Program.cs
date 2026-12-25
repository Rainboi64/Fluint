//
// Program.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using Fluint.Browser;
using Fluint.Layer;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Runtime;
using Fluint.Layer.Windowing;

// The same way in as on the desktop: the modules are found in a folder, wired by the container, and get a window. Only the loop
// belongs to the page, so Main is over before the first picture.
var began = Stopwatch.GetTimestamp();
var manager = new InstanceManager(new StartupManifest(args, "", ""),
    modules => modules.SetActive("Fluint.Graphics.API.Common.UI.ImGuiPuppetJob", false), // There are no panels in a page yet.
    services =>
    {
        services.AddInstance(new LevelWorkspace("/project"));
        services.Prefer(typeof(IWindowProvider).FullName!, "Fluint.Windowing.Browser.BrowserWindowProvider");
        services.Prefer("Fluint.Layer.Input.IInputManager", "Fluint.Windowing.Browser.NoInput");
    });
var id = manager.CreateInstance<PageInstance>();
manager.Start(id);
var packet = manager.Instances[id].Packet;
var provider = packet.CreateScoped<IWindowProvider>();
var window = packet.CreateScoped<IWindow>();
provider.Adopt(window);
window.Puppet<TurningBlock>();
provider.Start();
Console.WriteLine($"Fluint: modules and window ready after {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms, backend {manager.GraphicsBackend}");
