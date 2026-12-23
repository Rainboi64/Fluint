// 
// ModuleConflict.cs
// 
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     Reported when more than one active class implements the same transient or singleton module interface.
///     Only one of them can answer a request, so the loader picks <paramref name="Chosen" /> with a fixed rule
///     (see <see cref="ModuleCollection" />) and ignores the rest.
/// </summary>
/// <param name="Abstraction">The module interface that has several implementations.</param>
/// <param name="Chosen">The implementation the loader will use.</param>
/// <param name="Ignored">The implementations that lost, in the order the rule ranks them.</param>
public sealed record ModuleConflict(Type Abstraction, Type Chosen, IReadOnlyList<Type> Ignored)
{
    public override string ToString()
    {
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
