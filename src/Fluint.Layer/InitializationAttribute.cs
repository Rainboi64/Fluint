//
// InitializationAttribute.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;

namespace Fluint.Layer;

/// <summary>
///     Declares the lifetime of a module interface. See <see cref="Layer.InitializationMethod" /> for what each
///     lifetime means.
/// </summary>
/// <remarks>
///     It is public so that a module written outside <c>Fluint.Layer</c> can declare a lifetime for its own
///     interfaces. An interface without it is treated as <see cref="Layer.InitializationMethod.Transient" />,
///     with a warning.
/// </remarks>
/// <example>
///     <code>
///     [Initialization(InitializationMethod.Singleton)]
///     public interface IMyService : IModule { }
///     </code>
/// </example>
[AttributeUsage(AttributeTargets.Interface, AllowMultiple = false, Inherited = false)]
public sealed class InitializationAttribute : Attribute
{
    public readonly InitializationMethod InitializationMethod;

    public InitializationAttribute(InitializationMethod method)
    {
        InitializationMethod = method;
    }
}
