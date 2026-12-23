using System;
using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Xunit;

namespace Fluint.Layer.Ecs.Tests;

// Named components: part of the document, so they are recorded, snapshotted and replicated.

[Component("test.position")]
public record struct Position(float X, float Y);

[Component("test.velocity")]
public record struct Velocity(float X, float Y);

[Component("test.health")]
public record struct Health(int Value);

/// <summary>A named component holding a managed reference (an immutable string).</summary>
[Component("test.name")]
public record struct Name(string Value);

/// <summary>A tag: a component with no data. Having it is the information.</summary>
[Component("test.hidden")]
public record struct Hidden;

// Runtime-only components: no name, so they never leave the process.

public record struct Scratch(int Value);

public record struct MeshHandle(object Mesh);

internal static class TestHelpers
{
    /// <summary>The entities a single-component view yields, in the order it yields them.</summary>
    public static List<Entity> ToList<T1>(this View<T1> view) where T1 : struct
    {
        var result = new List<Entity>();
        foreach (var row in view)
        {
            result.Add(row.Entity);
        }

        return result;
    }

    public static List<Entity> ToList<T1, T2>(this View<T1, T2> view) where T1 : struct where T2 : struct
    {
        var result = new List<Entity>();
        foreach (var row in view)
        {
            result.Add(row.Entity);
        }

        return result;
    }

    public static List<Entity> Reversed(this ReadOnlySpan<Entity> entities)
    {
        var result = new List<Entity>(entities.ToArray());
        result.Reverse();
        return result;
    }

    public static void AssertSameContent(RegistrySnapshot expected, RegistrySnapshot actual)
    {
        Assert.Equal(expected.Entities, actual.Entities);
        Assert.Equal(expected.Components, actual.Components);
    }
}
