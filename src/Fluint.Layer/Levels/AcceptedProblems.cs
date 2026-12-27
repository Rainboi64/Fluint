//
// AcceptedProblems.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels;

/// <summary>
///     What a rule would find wrong with the object, and somebody has said that it is meant: a beam that goes into a wall. It is saved with the level, so it
///     is quiet for everybody. A problem between two objects is written on one of them; ask <see cref="LevelDocument.IsAccepted" />.
/// </summary>
/// <param name="All">In no particular order.</param>
[Component("fluint.accepted")]
public readonly record struct AcceptedProblems(ImmutableArray<AcceptedProblem> All)
{
    // The array itself only knows whether it is the same one, and undo needs "exactly the value I left".
    public bool Equals(AcceptedProblems other)
    {
        return All.AsSpan().SequenceEqual(other.All.AsSpan());
    }

    public override int GetHashCode()
    {
        return All.IsDefaultOrEmpty ? 0 : All.Aggregate(0, HashCode.Combine);
    }
}

/// <summary>One problem that is meant.</summary>
/// <param name="Code">See <see cref="LevelFinding.Code" />.</param>
/// <param name="With">The other object, or <see cref="StableId.None" /> when it is about this one alone.</param>
public readonly record struct AcceptedProblem(string Code, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] StableId With = default);
