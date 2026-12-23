//
// Program.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Graphics.API.GL33;
using Fluint.Graphics.API.GL46;
using Fluint.Graphics.API.GLCommon;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace Fluint.Graphics.Backend.Smoke;

/// <summary>
///     Drives an OpenGL backend through the graphics contracts without the editor: it creates a hidden window,
///     renders small scenes into an off-screen target and reads the pixels back.
///     <para>
///         Usage: <c>dotnet run --project tests/Fluint.Graphics.Backend.Smoke -- [GL33|GL46] [--verbose]</c>.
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

        GLDevice device = backend switch
        {
            "GL33" => new GL33Device(null),
            "GL46" => new GL46Device(null),
            _ => null
        };

        if (device == null)
        {
            Console.Error.WriteLine($"Unknown backend '{backend}'. Use GL33 or GL46.");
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
            window = new NativeWindow(new NativeWindowSettings
            {
                StartVisible = false,
                StartFocused = false,
                Profile = ContextProfile.Core,
                Flags = device.ContextFlags,
                APIVersion = device.ContextVersion,
                ClientSize = new Vector2i(Suite.Size, Suite.Size),
                DepthBits = 24
            });
        }
        catch (Exception exception)
        {
            windowError ??= exception.Message;
        }

        if (windowError != null || window == null)
        {
            Console.Error.WriteLine(
                $"Could not create an OpenGL {device.ContextVersion} context on this machine: {windowError}");
            return 3;
        }

        using (window)
        {
            window.MakeCurrent();
            device.InitializeContext();

            Console.WriteLine($"{backend}: asked for OpenGL {device.ContextVersion}, got {GL.GetString(StringName.Version)}");
            Console.WriteLine($"      {GL.GetString(StringName.Renderer)}");
            Console.WriteLine($"      driver debug output: {(device.IsDebugOutputActive ? "on" : "off, using glGetError")}");
            Console.WriteLine();

            var failed = new Suite(device, logger).Run();

            Console.WriteLine();
            Console.WriteLine(failed == 0 ? "All checks passed." : $"{failed} check(s) FAILED.");
            return failed == 0 ? 0 : 1;
        }
    }
}
