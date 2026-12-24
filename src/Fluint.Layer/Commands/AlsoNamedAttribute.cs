//
// AlsoNamedAttribute.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;

namespace Fluint.Layer.Commands;

/// <summary>Other names under which commands take the value of an enum: what it was called in an earlier version, or what people call it.</summary>
/// <remarks>Answers and lists of what can be chosen only have its real name.</remarks>
[AttributeUsage(AttributeTargets.Field)]
public sealed class AlsoNamedAttribute(params string[] names) : Attribute
{
    public IReadOnlyList<string> Names => names;

    /// <summary>The other names of a value. Empty when it has none.</summary>
    public static IReadOnlyList<string> Of(Enum value)
    {
        return value.GetType().GetField(value.ToString())?.GetCustomAttribute<AlsoNamedAttribute>()?.Names ?? [];
    }
}
