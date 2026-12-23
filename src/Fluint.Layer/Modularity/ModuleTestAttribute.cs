//
// ModuleTestAttribute.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Modularity;

/// <summary>
///     Marks a public method without parameters (or an async one returning <c>Task</c>) as a test of the module it
///     is in. It passes when it returns and fails when it throws. The class is built by the module loader, so
///     its constructor can ask for modules.
/// </summary>
/// <remarks>
///     These tests travel inside the module DLL so that they can run in any Fluint, without the .NET SDK or a
///     test framework. They run in the separate process that tries a new version before it is offered for a swap.
/// </remarks>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ModuleTestAttribute : Attribute;

/// <summary>Assertions for <see cref="ModuleTestAttribute" /> methods. They throw, so they also work in release builds.</summary>
public static class Check
{
    public static void That(bool condition, string message)
    {
        if (!condition)
        {
            throw new ModuleCheckException(message);
        }
    }

    public static void Equal<T>(T expected, T actual)
    {
        That(EqualityComparer<T>.Default.Equals(expected, actual), $"Expected {expected}, but got {actual}.");
    }
}

/// <summary>Thrown by <see cref="Check" />.</summary>
public sealed class ModuleCheckException(string message) : Exception(message);
