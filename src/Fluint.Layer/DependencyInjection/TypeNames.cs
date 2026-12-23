// 
// TypeNames.cs
// 
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Linq;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     Readable type names for error messages: namespace included, generic arguments written the C# way
///     (<c>Fluint.IRepository&lt;System.Int32&gt;</c> instead of <c>IRepository`1[[System.Int32, ...]]</c>).
/// </summary>
internal static class TypeNames
{
    public static string Describe(Type type)
    {
        if (type is null)
        {
            return "(unknown type)";
        }

        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        if (!type.IsGenericType)
        {
            return type.FullName ?? type.Name;
        }

        var definition = type.GetGenericTypeDefinition();
        var name = definition.FullName ?? definition.Name;
        var tick = name.IndexOf('`');
        if (tick >= 0)
        {
            name = name[..tick];
        }

        var arguments = type.IsGenericTypeDefinition
            ? new string(',', type.GetGenericArguments().Length - 1)
            : string.Join(", ", type.GetGenericArguments().Select(Describe));

        return $"{name}<{arguments}>";
    }
}
