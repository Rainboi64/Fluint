//
// Program.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Graphics.API.GL33;
using Fluint.Graphics.API.GL46;
using Fluint.Graphics.API.Common;
using Fluint.Graphics.API.GLCommon;
using Fluint.Graphics.API.Metal;
using Fluint.Graphics.API.VK;
using Fluint.Layer.Graphics.API;
using OpenTK.Mathematics;
using OpenTK.Windowing.Desktop;

namespace Fluint.Graphics.Backend.Smoke;

/// <summary>
///     Drives a graphics backend through the graphics contracts without the editor: it creates a hidden window,
///     renders small scenes into an off-screen target and reads the pixels back.
///     <para>
///         Usage: <c>dotnet run --project tests/Fluint.Graphics.Backend.Smoke -- [GL33|GL46|Metal|VK] [--verbose] [--scene picture.png [--frames n]]</c>.
///         The exit code is 0 when every check passed, 1 when one failed, 3 when the machine cannot create the
///         context the backend needs.
///     </para>
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        var backend = args.Length > 0 && !args[0].StartsWith('-') ? args[0].ToUpperInvariant() : "GL33";
        var logger = new CollectingLogger { Echo = Array.IndexOf(args, "--verbose") >= 0 };

        GraphicsDeviceBase device;
        Func<IGraphicsFactory> createFactory;

        switch (backend)
        {
            case "GL33":
                device = new GL33Device(null);
                createFactory = () => new GLGraphicsFactory(device);
                break;
            case "GL46":
                device = new GL46Device(null);
                createFactory = () => new GLGraphicsFactory(device);
                break;
            case "METAL":
                device = new MetalDevice(null) { IsBackBufferReadable = true };
                createFactory = () => new MetalGraphicsFactory(device);
                break;
            case "VK":
                device = new VulkanDevice(null) { IsBackBufferReadable = true };
                createFactory = () => new VulkanGraphicsFactory(device);
                break;
            default:
                Console.Error.WriteLine($"Unknown backend '{backend}'. Use GL33, GL46, Metal or VK.");
                return 2;
        }

        device.Logger = logger;

        // Without this, OpenTK turns a GLFW error into an exception thrown from inside a native callback, which
        // ends the process before the catch below can report anything useful.
        string windowError = null;
        GLFWProvider.SetErrorCallback((_, description) => windowError ??= description);

        NativeWindow window = null;
        try
        {
            var settings = new NativeWindowSettings
            {
                StartVisible = false,
                StartFocused = false,
                ClientSize = new Vector2i(Suite.Size * 2, Suite.Size * 2)
            };

            device.ConfigureWindow(settings);
            window = new NativeWindow(settings);

            if (windowError == null)
            {
                device.AttachWindow(window);
            }
        }
        catch (Exception exception)
        {
            windowError ??= exception.Message;
        }

        if (windowError != null || window == null)
        {
            Console.Error.WriteLine(
                $"{backend} cannot start on this machine: {windowError}");
            return 3;
        }

        using (window)
        {
            foreach (var line in logger.Lines)
            {
                Console.WriteLine(line);
            }

            Console.WriteLine();

            var scene = Array.IndexOf(args, "--scene");
            if (scene >= 0)
            {
                var frames = Array.IndexOf(args, "--frames");
                Scene.Save(device, createFactory(), logger, args[scene + 1],
                    frames >= 0 ? Math.Max(int.Parse(args[frames + 1]), 6) : 6);
                Console.WriteLine($"Saved {args[scene + 1]}");
                device.Dispose();
                return 0;
            }

            var failed = new Suite(device, createFactory(), logger).Run();

            Console.WriteLine();
            Console.WriteLine(failed == 0 ? "All checks passed." : $"{failed} check(s) FAILED.");
            return failed == 0 ? 0 : 1;
        }
    }
}
