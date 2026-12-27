//
// MakePlain.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

/// <summary>Turns repeats into normal objects.</summary>
public sealed record MakePlainRequest
{
    [Description("Names or ids of repeats. A group stands for those in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }
}

public sealed class MakePlain : LevelOperation<MakePlainRequest>
{
    public override string Name => "make_plain";

    public override string Description =>
        "Turns repeats into normal objects that can be edited one by one. Each becomes a group with the same name, with a normal copy of the first for each of the others.";

    protected override void Execute(MakePlainRequest request, IEditContext context)
    {
        var repeats = context.FindRepeats(request.Objects);
        if (repeats.Count == 0)
        {
            throw new LevelEditException("not_a_repeat", $"Nothing in {string.Join(", ", request.Objects)} is repeated.", "Everything there is a normal object already. detach_copy does this for copies of prefabs.");
        }

        foreach (var repeat in repeats)
        {
            PlainRepeats.Convert(context, repeat);
        }
    }
}
