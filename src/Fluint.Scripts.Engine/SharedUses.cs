//
// SharedUses.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>What a script does with a value of the level.</summary>
[Flags]
internal enum SharedUse
{
    None = 0,
    Reads = 1,
    Sets = 2,
    Adds = 4
}

/// <summary>Finds out what a script does with every variable, only from how it is drawn.</summary>
internal static class SharedUses
{
    /// <summary>By the place in <see cref="CheckedScript.Variables" />.</summary>
    public static SharedUse[] Of(CheckedScript script)
    {
        var uses = new SharedUse[script.Variables.Length];
        var bodies = script.Events.Select(one => one.Body).Concat(script.Functions.Select(function => function.Body));
        foreach (var box in bodies.SelectMany(body => body.Boxes))
        {
            See(box.Inputs, uses);
            if (box.Variable >= 0)
            {
                uses[box.Variable] |= box.Kind switch
                {
                    CheckedKind.Set => SharedUse.Sets,
                    CheckedKind.Increase => SharedUse.Adds,
                    _ => SharedUse.Reads
                };
            }
        }

        foreach (var one in script.Events)
        {
            See(one.Needs, uses);
        }

        return uses;
    }

    private static void See(ImmutableArray<CheckedInput> inputs, SharedUse[] uses)
    {
        foreach (var input in inputs)
        {
            if (input.Value is CheckedValue.AllCells { Variable: >= 0 } cells)
            {
                uses[cells.Variable] |= SharedUse.Reads;
            }
        }
    }
}
