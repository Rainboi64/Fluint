//
// TypeCaches.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.Loader;

namespace Fluint.Layer.Runtime;

/// <summary>
///     Makes libraries forget the types they have seen, so that they do not keep a replaced module in memory.
/// </summary>
/// <remarks>
///     System.Text.Json, for example, remembers how to read the properties of every class it has written. .NET has
///     a convention for exactly this, made for editing code while debugging: a library names a class with a static
///     <c>ClearCache(Type[])</c> method in a <see cref="MetadataUpdateHandlerAttribute" />. <c>dotnet watch</c>
///     calls those methods after a change, and this does the same after a swap. Clearing is harmless, the next use
///     fills the cache again. Newtonsoft.Json does not follow the convention.
/// </remarks>
internal static class TypeCaches
{
    public static void Clear()
    {
        // Only the default context: what is loaded for one module goes away with that module.
        var handlers = AssemblyLoadContext.Default.Assemblies
            .SelectMany(assembly => assembly.GetCustomAttributes<MetadataUpdateHandlerAttribute>())
            .Select(attribute => attribute.HandlerType.GetMethod("ClearCache",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, [typeof(Type[])]))
            .OfType<MethodInfo>();

        foreach (var handler in handlers)
        {
            try
            {
                handler.Invoke(null, [null]);
            }
            catch (TargetInvocationException)
            {
                // A cache that cannot be cleared shows up as an old version that stays in memory, with a warning.
            }
        }
    }
}
