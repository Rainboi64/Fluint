//
// AcceptProblem.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

/// <summary>Says that something a rule finds wrong is meant.</summary>
public sealed record AcceptProblemRequest
{
    [Description("The code of the problem, as level-check says it, for example \"overlap\".")]
    public required string Problem
    {
        get;
        init;
    }

    [Description("Name or id of the object it is about, or of both when it is about two.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("False when it is not meant after all, and should be reported again.")]
    public bool Accepted
    {
        get;
        init;
    } = true;
}

public sealed class AcceptProblem : LevelOperation<AcceptProblemRequest>
{
    public override string Name => "accept_problem";

    public override string Description =>
        "Says that a problem is meant, for example a beam that goes into a wall: it is not reported any more, for nobody. Saved with the level. " +
        "The command level-accept does it for many at once.";

    protected override void Execute(AcceptProblemRequest request, IEditContext context)
    {
        if (request.Problem.Length is 0 or > 64 || request.Problem.Any(letter => !char.IsAsciiLetterLower(letter) && letter != '_'))
        {
            throw new LevelEditException("invalid_problem", $"\"{request.Problem}\" is not the code of a problem.", "level-check says the codes, for example \"overlap\".");
        }

        var (document, objects) = (context.Document, context.FindAll(request.Objects));
        if (objects.Count > 2)
        {
            throw new LevelEditException("too_many", $"A problem is about one object or two, and these are {objects.Count}.", "Use the command level-accept to accept all problems of many objects.");
        }

        // On the older one, so that it is always in the same place.
        Entity[] sorted = [.. objects.OrderBy(document.IdOf)];
        for (var i = 0; i < sorted.Length; i++)
        {
            var own = new AcceptedProblem(request.Problem, sorted.Length == 2 ? document.IdOf(sorted[1 - i]) : default);
            var before = document.Registry.TryGet<AcceptedProblems>(sorted[i], out var accepted) && !accepted.All.IsDefault ? accepted.All : [];
            ImmutableArray<AcceptedProblem> after = request.Accepted && i == 0 ? before.Contains(own) ? before : before.Add(own) : request.Accepted ? before : before.Remove(own);
            if (after.Length == before.Length)
            {
                continue;
            }

            if (after.IsEmpty)
            {
                context.Remove<AcceptedProblems>(sorted[i]);
            }
            else
            {
                context.Set(sorted[i], new AcceptedProblems(after));
            }
        }
    }
}
