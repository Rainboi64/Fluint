// 
// GlVersion.cs
// 
// Copyright (C) 2021 Yaman Alhalabi

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.UI;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon.Commands;

[Command("glversion", "Reports the OpenGL version, renderer and vendor of the main window.",
    Access = CommandAccess.Read)]
public class GlVersion : Command<NoArguments>
{
    private readonly ModulePacket _packet;

    public GlVersion(ModulePacket packet)
    {
        _packet = packet;
    }

    public override CommandResult Run(NoArguments arguments)
    {
        var logger = _packet.GetSingleton<ILogger>();

        var window = _packet.GetSingleton<IGuiInstanceManager>().Windows.FirstOrDefault();
        if (window is null)
        {
            return CommandResult.Error("Couldn't find window object");
        }

        // Commands run on the main thread, which is the only one the OpenGL context is current on.
        var version = GL.GetString(StringName.Version);
        var shadingLanguage = GL.GetString(StringName.ShadingLanguageVersion);
        var renderer = GL.GetString(StringName.Renderer);
        var vendor = GL.GetString(StringName.Vendor);

        logger.Information("[{0}] OpenGL Version: {1}", "OpenGLCommon", version);
        logger.Information("[{0}] Version: {1}", "OpenGLCommon", shadingLanguage);
        logger.Information("[{0}] Renderer: {1}", "OpenGLCommon", renderer);
        logger.Information("[{0}] Vendor: {1}", "OpenGLCommon", vendor);
        logger.Information("[{0}] Extensions: {1}", "OpenGLCommon", GL.GetString(StringName.Extensions));

        // The answer is returned as well as logged, so a caller that cannot read the log still gets it.
        return CommandResult.Ok(
            new { version, shading_language = shadingLanguage, renderer, vendor },
            $"OpenGL {version}, GLSL {shadingLanguage}, {renderer} ({vendor})");
    }
}
