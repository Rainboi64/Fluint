// 
// ModuleException.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using System;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     Thrown when the module loader cannot register or build a module: nothing implements the requested
///     interface, two modules depend on each other in a circle, a class has no usable constructor, and so on.
///     The message always names the types involved and, when there is one, the chain of modules that led to
///     the failure.
/// </summary>
public class ModuleException : Exception
{
    public ModuleException(string message) : base(message)
    {
    }

    public ModuleException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
