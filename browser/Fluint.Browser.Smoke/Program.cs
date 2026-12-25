//
// Program.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using Fluint.Graphics.API.Common.Windowing;
using Fluint.Graphics.API.GLCommon;
using Fluint.Graphics.API.WebGL;
using Fluint.Graphics.Backend.Smoke;
using Fluint.Layer.Mathematics;

// The files of a page are in memory, and at the beginning there are none.
Directory.CreateDirectory(Fluint.Graphics.API.Common.GraphicsFactoryBase.ShaderDirectory);
foreach (var name in typeof(Canvas).Assembly.GetManifestResourceNames())
{
    using var shader = File.Create(Path.Combine(Fluint.Graphics.API.Common.GraphicsFactoryBase.ShaderDirectory, name));
    typeof(Canvas).Assembly.GetManifestResourceStream(name)!.CopyTo(shader);
}

var logger = new CollectingLogger();
var device = new WebGLDevice(null) { Logger = logger };
try
{
    device.AttachSurface(new Canvas());
}
catch (Exception exception)
{
    Console.WriteLine($"{exception}\nThe end.");
    return;
}

foreach (var line in logger.Lines)
{
    Console.WriteLine(line);
}

var failed = new Suite(device, new GLGraphicsFactory(device), logger).Run();
Console.WriteLine(failed == 0 ? "All checks passed." : $"{failed} check(s) FAILED.");
Console.WriteLine("The end.");

internal sealed class Canvas : IWindowSurface
{
    public Vector2i FramebufferSize => new(Suite.Size * 2, Suite.Size * 2);

    public bool VSync
    {
        set
        {
        }
    }

    public void MakeCurrent()
    {
    }

    public void Present()
    {
    }
}
