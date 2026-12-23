// 
// ModuleRegistration.cs
// 
// Copyright (C) 2026 Yaman Alhalabi

using System;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     One line of the container's lookup table: "when somebody asks for <paramref name="Abstraction" />, build
///     <paramref name="Implementation" />, and keep it for <paramref name="Lifetime" />".
/// </summary>
/// <param name="Abstraction">
///     The module interface. For a generic module this is the open definition (<c>IRepository&lt;&gt;</c>).
/// </param>
/// <param name="Implementation">The class that is built. Open (<c>Repository&lt;&gt;</c>) for a generic module.</param>
/// <param name="Lifetime">How many objects are made and who owns them.</param>
public sealed record ModuleRegistration(Type Abstraction, Type Implementation, InitializationMethod Lifetime)
{
    public override string ToString()
    {
        var lifetime = Lifetime switch
        {
            InitializationMethod.Transient => "Transient",
            InitializationMethod.Singleton => "Singleton",
            InitializationMethod.Instanced => "Instanced",
            _ => Lifetime.ToString()
        };

        return $"{TypeNames.Describe(Abstraction)} -> {TypeNames.Describe(Implementation)} ({lifetime})";
    }
}
