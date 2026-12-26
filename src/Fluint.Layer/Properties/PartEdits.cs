//
// PartEdits.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Reflection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Layer.Properties;

/// <summary>Writes a component into a level whose type is only known while Fluint runs.</summary>
public static class PartEdits
{
    private static readonly MethodInfo Give = typeof(PartEdits).GetMethod(nameof(SetTyped), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>Gives an object a component, or takes it away.</summary>
    /// <param name="context">The edit.</param>
    /// <param name="entity">The object.</param>
    /// <param name="type">Which component.</param>
    /// <param name="value">With its values, or null when the object should no longer have it.</param>
    public static void SetPart(this IEditContext context, Entity entity, Type type, object? value)
    {
        ArgumentNullException.ThrowIfNull(context);
        Give.MakeGenericMethod(type).Invoke(null, BindingFlags.DoNotWrapExceptions, null, [context, entity, value], null);
    }

    private static void SetTyped<T>(IEditContext context, Entity entity, object? value) where T : struct
    {
        if (value is T part)
        {
            context.Set(entity, part);
        }
        else
        {
            context.Remove<T>(entity);
        }
    }
}
