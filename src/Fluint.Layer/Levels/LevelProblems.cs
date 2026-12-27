//
// LevelProblems.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels;

/// <summary>
///     The problems of a level that are worth a note, kept while it changes: after a change only what is near it is looked at again. Data without any thinking of its own;
///     <see cref="ILevelChecker.Look" /> does the work.
/// </summary>
/// <param name="document">The level, best a copy that follows it, see <see cref="LevelFollower" />. Whoever changes it says so with <see cref="Notice" />.</param>
public sealed class LevelProblems(LevelDocument document)
{
    private readonly Queue<StableId> _waiting = [];
    private List<LevelFinding> _found = [];
    private IReadOnlyCollection<StableId> _current = [];

    public LevelDocument Document => document;

    /// <summary>The solids and points of what was looked at so far.</summary>
    public LevelRuleParts Parts
    {
        get;
    } = new(document, true);

    /// <summary>What was found, the worst first. It is complete once <see cref="ILevelChecker.Look" /> has said that there is no more.</summary>
    public ImmutableArray<LevelFinding> Findings
    {
        get;
        private set;
    } = [];

    /// <summary>How many objects still have to be looked at.</summary>
    public int Waiting => _waiting.Count;

    /// <summary>What <see cref="ILevelChecker.Look" /> is in the middle of. Nobody else needs it.</summary>
    public IEnumerator<object?>? Work
    {
        get;
        set;
    }

    /// <summary>These are new, different or gone. What was known about them is forgotten.</summary>
    /// <param name="changed">By id.</param>
    /// <param name="hasPrefabs">Whether prefabs were read again.</param>
    public void Notice(IReadOnlyCollection<StableId> changed, bool hasPrefabs = false)
    {
        // What it was in the middle of is looked at from the beginning.
        var affected = Parts.AffectedBy([.. changed, .. _current], hasPrefabs);
        (_current, Work) = ([], null);
        Parts.Remove(affected);
        _found.RemoveAll(finding => finding.About.Any(affected.Contains));
        List<StableId> all = [.. affected.Concat(_waiting).Distinct().Order()];
        _waiting.Clear();
        foreach (var id in all)
        {
            _waiting.Enqueue(id);
        }
    }

    /// <summary>
    ///     The next objects to look at. Whoever takes them adds them to the <see cref="Parts" /> before looking. Those that come later are not there yet, so two that are near each
    ///     other are compared once.
    /// </summary>
    /// <param name="most">How many at most.</param>
    public IReadOnlyCollection<StableId> Next(int most)
    {
        var next = new HashSet<StableId>();
        while (next.Count < most && _waiting.TryDequeue(out var id))
        {
            next.Add(id);
        }

        return _current = next;
    }

    /// <summary>Takes in what was found about the <see cref="Next" /> objects. Of several with the same code about the same objects the first one counts.</summary>
    public void Add(LevelFinding finding)
    {
        _found.Add(finding);
    }

    /// <summary>All was looked at.</summary>
    /// <param name="rank">What comes first, smallest first.</param>
    public void Finish(Func<LevelFinding, int> rank)
    {
        _current = [];
        _found = [.. _found.DistinctBy(finding => (finding.Code, finding.About[0], finding.About[^1]))];
        Findings = [.. _found.OrderBy(rank).ThenBy(finding => finding.Rule, StringComparer.Ordinal).ThenBy(finding => finding.About[0]).ThenBy(finding => finding.About[^1])];
    }
}
