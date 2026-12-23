//
// GraphicsBackendAttribute.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

/// <summary>
///     Marks an assembly as one complete graphics backend. Exactly one backend may be active in a process, because
///     every backend implements the same set of module interfaces.
///     <para>
///         The attribute carries no behaviour. It exists so that whatever picks the backend (a configuration value
///         or a <c>--backend</c> argument) can find the candidates by reading assembly metadata instead of guessing
///         from file names, and can match the requested name against <see cref="Name" />.
///     </para>
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class GraphicsBackendAttribute : Attribute
{
    public GraphicsBackendAttribute(string name)
    {
        Name = name;
    }

    /// <summary>
    ///     The value of <see cref="IGraphicsDevice.BackendName" /> for this backend.
    /// </summary>
    public string Name
    {
        get;
    }

    /// <summary>
    ///     Other names a person might ask for this backend by, such as "Vulkan" for VK.
    /// </summary>
    public string[] Aliases
    {
        get;
        set;
    } = [];

    /// <summary>
    ///     Backends that share support code name the same family ("GL" for GL33 and GL46). Assemblies marked with
    ///     <see cref="GraphicsBackendFamilyAttribute" /> for that family must be active whenever this backend is.
    /// </summary>
    public string Family
    {
        get;
        set;
    }

    /// <summary>
    ///     Operating systems the backend can run on, as <see cref="OperatingSystem.IsOSPlatform" /> names
    ///     ("windows", "macos", "linux"). Empty means all of them.
    /// </summary>
    public string[] Platforms
    {
        get;
        set;
    } = [];

    /// <summary>
    ///     When no backend is requested, the supported backend with the highest priority is used.
    /// </summary>
    public int Priority
    {
        get;
        set;
    }
}

/// <summary>
///     Marks an assembly that holds modules shared by one family of backends (the OpenGL window provider, input and
///     UI renderer for GL33 and GL46). It must be active exactly when a backend of that family is.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class GraphicsBackendFamilyAttribute : Attribute
{
    public GraphicsBackendFamilyAttribute(string family)
    {
        Family = family;
    }

    public string Family
    {
        get;
    }
}
