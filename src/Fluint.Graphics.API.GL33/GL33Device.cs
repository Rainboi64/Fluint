//
// GL33Device.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using Fluint.Graphics.API.GLCommon;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;

[assembly: GraphicsBackend("GL33", Aliases = ["OpenGL", "GL"], Family = "GL", Priority = 10)]

namespace Fluint.Graphics.API.GL33;

/// <summary>
///     The OpenGL 3.3 core backend. It is the lowest common denominator: every call it makes exists in OpenGL 3.3,
///     so it runs on old integrated GPUs and on macOS, where OpenGL stopped at 4.1.
///     <para>
///         There is nothing to override. <see cref="GLDevice" /> already is the 3.3 implementation; this class only
///         names the backend and states which context and shading language version it wants.
///     </para>
/// </summary>
public sealed class GL33Device : GLDevice
{
    public GL33Device(ModulePacket packet) : base(packet)
    {
    }

    public override string BackendName => "GL33";

    public override Version ContextVersion => new(3, 3);

    public override string GlslVersionDirective => "#version 330 core";
}
