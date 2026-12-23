// 
// ModuleConflict.cs
// 
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     Reported when more than one thing could answer a request for the same type: several active classes
///     implement one transient or singleton module interface, or a module implements a type the host also
///     registered an instance for. Only one can answer, so the loader picks <paramref name="Chosen" /> with a
///     fixed rule (see <see cref="ModuleCollection" />) and ignores the rest.
/// </summary>
/// <param name="Abstraction">The type that has several candidates.</param>
/// <param name="Chosen">
///     The implementation the loader will use. When <paramref name="ChosenIsHostInstance" /> is true, this is
///     the class of the instance the host registered.
/// </param>
/// <param name="Ignored">The module classes that lost, in the order the rule ranks them.</param>
/// <param name="ChosenIsHostInstance">
///     True when the winner is an instance registered with <see cref="ModuleCollection.AddInstance(Type, object)" />.
///     An explicit registration by the host always beats a module found by scanning.
/// </param>
public sealed record ModuleConflict(
    Type Abstraction,
    Type Chosen,
    IReadOnlyList<Type> Ignored,
    bool ChosenIsHostInstance = false)
{
    public override string ToString()
    {
        if (ChosenIsHostInstance)
        {
            return
                $"The host registered an instance ({TypeNames.Describe(Chosen)}) for " +
                $"{TypeNames.Describe(Abstraction)}, and {Ignored.Count} active module(s) implement it too: " +
                $"{string.Join(", ", Ignored.Select(DescribeWithAssembly))}. Using the host's instance, because " +
                "an explicit registration beats a module found by scanning. To silence this, set " +
                "\"Active\": false on those entries in moduleManifest.json, or deactivate their whole assembly.";
        }

        var candidates = new[] { Chosen }.Concat(Ignored).Select(DescribeWithAssembly);

        return
            $"{Ignored.Count + 1} active modules implement {TypeNames.Describe(Abstraction)}: " +
            $"{string.Join(", ", candidates)}. " +
            $"Using {TypeNames.Describe(Chosen)} (public classes first, then alphabetical by full type name). " +
            "To choose another one, set \"Active\": false on the entries you do not want in moduleManifest.json, " +
            "or deactivate their whole assembly.";
    }

    private static string DescribeWithAssembly(Type type)
    {
        return $"{TypeNames.Describe(type)} [{type.Assembly.GetName().Name}]";
    }
}
