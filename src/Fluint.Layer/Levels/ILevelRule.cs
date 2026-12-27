//
// ILevelRule.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;

namespace Fluint.Layer.Levels;

/// <summary>
///     One thing to look for in a whole level, such as solids that overlap. Every class that implements this is found
///     by the module scan, so a game can bring rules of its own.
/// </summary>
/// <remarks>Like an operation, a rule keeps nothing between calls. It only reads.</remarks>
[Initialization(InitializationMethod.Instanced)]
public interface ILevelRule : IModule
{
    /// <summary>One lower-case word, for example <c>overlap</c>.</summary>
    string Name
    {
        get;
    }

    /// <summary>What it reports and, just as important, what it does not notice.</summary>
    string Description
    {
        get;
    }

    /// <summary>The limits it uses. Callers can change them.</summary>
    IReadOnlyList<LevelRuleSetting> Settings
    {
        get;
    }

    /// <summary>
    ///     Looks, and gives what it finds one by one. A null in between is a pause: nothing was found there, but where there is only one thread a picture can be drawn. A rule for
    ///     notes makes one with <c>yield return null</c> after everything that may take a while.
    /// </summary>
    IEnumerable<LevelFinding?> Check(LevelRuleContext context);

    /// <summary>
    ///     Whether the editor looks by itself while somebody builds, and shows what is found as a small note at the object. Such a rule is about single objects, or about two that
    ///     are close together, so that after a change only those near it are looked at again:
    ///     <list type="bullet">
    ///         <item>it begins at <see cref="LevelRuleContext.ToCheck" /> or <see cref="LevelRuleContext.Neighbours" /> and not at all solids;</item>
    ///         <item>what it finds has a <see cref="LevelFinding.Code" />, all it depends on in <see cref="LevelFinding.About" />, and a <see cref="LevelFinding.Short" /> sentence.
    ///         Without the sentence there is no note.</item>
    ///     </list>
    /// </summary>
    bool IsForNotes => false;
}

/// <summary>A limit of a rule.</summary>
/// <param name="Name">Without the rule's name: <c>min_width</c>. Callers write <c>door.min_width</c>.</param>
/// <param name="Default">Its value unless the caller gives another. Null when the rule finds one for the level itself.</param>
/// <param name="Description">What it means, with the unit.</param>
public sealed record LevelRuleSetting(string Name, double? Default, string Description);

/// <summary>Something a rule found.</summary>
/// <param name="Message">One sentence that names the objects, the measured value and the limit.</param>
/// <param name="Objects">The names of what it is about.</param>
/// <param name="Place">Where, in metres.</param>
public sealed record LevelFinding(string Message, IReadOnlyList<string> Objects, Vector3? Place)
{
    /// <summary>The rule's name. The checker fills it in.</summary>
    public string Rule
    {
        get;
        init;
    } = "";

    /// <summary>Always the same for the same kind of problem, such as <c>open</c>. An <see cref="ILevelRepair" /> knows it by this. Empty when nobody has given it one.</summary>
    public string Code
    {
        get;
        init;
    } = "";

    /// <summary>What it is about, by id: one object or two, the older one first.</summary>
    public IReadOnlyList<StableId> About
    {
        get;
        init;
    } = [];

    /// <summary>The problem in one short sentence for the person who builds, without numbers and without advice. Names of objects go through <see cref="LocalText.Called" />.</summary>
    [JsonIgnore]
    public LocalText? Short
    {
        get;
        init;
    }

    /// <summary>Whether people often do this on purpose, such as a beam that goes into a wall. It is then only counted, and no note comes by itself.</summary>
    [JsonIgnore]
    public bool IsOftenMeant
    {
        get;
        init;
    }

    /// <summary>Whether it is the same problem as another one, although something measured in it may be different.</summary>
    public bool IsSameAs(LevelFinding other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Rule == other.Rule && Code == other.Code && (Code.Length > 0 && About.Count > 0 ? About.SequenceEqual(other.About) : Message == other.Message);
    }
}

/// <summary>What a rule gets: the level and the limits for this check.</summary>
/// <param name="parts">The level.</param>
/// <param name="settings">The limits, by the name that the rule gives them.</param>
/// <param name="changed">Look only at these and what is near them. Null for the whole level.</param>
public sealed class LevelRuleContext(LevelRuleParts parts, IReadOnlyDictionary<string, double?> settings, IReadOnlyCollection<StableId>? changed = null)
{
    // With more it is quicker to go through all from one end to the other.
    private const int Few = 64;

    private readonly IReadOnlySet<StableId>? _changed = changed == null ? null : changed as IReadOnlySet<StableId> ?? changed.ToHashSet();
    private ILookup<(StableId, string), LevelRuleSolid>? _byName;

    public LevelDocument Document => parts.Document;

    /// <summary>Everything solid that is not hidden, with what is in copies of prefabs.</summary>
    public IReadOnlyList<LevelRuleSolid> Solids => parts.Solids;

    /// <summary>The entities that are points, also those in copies of prefabs.</summary>
    public IReadOnlyList<LevelRulePoint> Points => parts.Points;

    /// <summary>The solids to look at: all, or those that have changed.</summary>
    public IEnumerable<LevelRuleSolid> ToCheck => _changed == null ? parts.Solids : _changed.SelectMany(parts.SolidsOf);

    /// <summary>Whether an object is one of those to look at. Of two that are near each other, one is enough.</summary>
    public bool IsToCheck(StableId id)
    {
        return _changed == null || _changed.Contains(id);
    }

    /// <summary>
    ///     Pairs of solids to look at whose boxes are at most this far apart, the older object first. All others cannot touch. Two in the same copy of a prefab are
    ///     left out: that is checked with the prefab, not again for each of its copies. A null in between is a pause, as in <see cref="ILevelRule.Check" />, to hand on.
    /// </summary>
    public IEnumerable<(LevelRuleSolid First, LevelRuleSolid Second)?> Neighbours(float gap)
    {
        var solids = parts.Solids;
        if (_changed is { Count: <= Few })
        {
            foreach (var a in ToCheck)
            {
                foreach (var b in solids)
                {
                    // Of two that have both changed, the one that comes first in order does it.
                    if (IsNear(a, b, gap) && !ReferenceEquals(a, b) && (!_changed.Contains(b.Id) || IsFirst(a, b)))
                    {
                        yield return InOrder(a, b);
                    }
                }

                yield return null;
            }

            yield break;
        }

        // Sorted from west to east, a solid needs to look only at those that start before it ends.
        var sorted = solids.OrderBy(solid => solid.Bounds.Min.X).ToArray();
        for (var i = 0; i < sorted.Length; i++)
        {
            for (var j = i + 1; j < sorted.Length && sorted[j].Bounds.Min.X <= sorted[i].Bounds.Max.X + gap; j++)
            {
                if (IsNear(sorted[i], sorted[j], gap) && (IsToCheck(sorted[i].Id) || IsToCheck(sorted[j].Id)))
                {
                    yield return InOrder(sorted[i], sorted[j]);
                }
            }

            yield return null;
        }

        static bool IsNear(LevelRuleSolid first, LevelRuleSolid second, float gap)
        {
            var (a, b) = (first.Bounds, second.Bounds);
            return a.Min.X <= b.Max.X + gap && b.Min.X <= a.Max.X + gap && a.Min.Y <= b.Max.Y + gap && b.Min.Y <= a.Max.Y + gap && a.Min.Z <= b.Max.Z + gap && b.Min.Z <= a.Max.Z + gap
                   && !first.IsInSameCopyAs(second);
        }

        static (LevelRuleSolid, LevelRuleSolid) InOrder(LevelRuleSolid a, LevelRuleSolid b)
        {
            return IsFirst(a, b) ? (a, b) : (b, a);
        }

        static bool IsFirst(LevelRuleSolid a, LevelRuleSolid b)
        {
            var order = a.Id.CompareTo(b.Id);
            return order < 0 || (order == 0 && a.Order < b.Order);
        }
    }

    /// <summary>The solids whose boxes reach into another box, without looking at all of them.</summary>
    public IEnumerable<LevelRuleSolid> SolidsIn(LevelBounds box)
    {
        return parts.SolidsIn(box);
    }

    /// <summary>All that a ray in this box can meet, for <see cref="ILevelQueries.Raycast" />: also ground, and what stands for a missing prefab.</summary>
    public IReadOnlyCollection<Entity> ObjectsIn(LevelBounds box)
    {
        return parts.ObjectsIn(box);
    }

    /// <summary>What a ray of <see cref="ILevelQueries.Raycast" /> hit. Null when it is not one of <see cref="Solids" />.</summary>
    public LevelRuleSolid? SolidOf(LevelRayHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);
        _byName ??= Solids.ToLookup(solid => (solid.Id, solid.Name));
        return _byName[(hit.Id, hit.Name)].FirstOrDefault();
    }

    /// <summary>The value of one of the rule's own settings.</summary>
    public double? Find(string setting)
    {
        return settings[setting];
    }

    /// <summary>The value of a setting that has a default.</summary>
    public double Get(string setting)
    {
        return settings[setting] ?? throw new InvalidOperationException($"{setting} has no value.");
    }
}

/// <summary>A point with a class, such as a lamp.</summary>
public sealed record LevelRulePoint(Entity Entity, string Name, string Class, Vector3 Position)
{
    /// <summary>Of the object.</summary>
    public StableId Id
    {
        get;
        init;
    }
}

/// <summary>A solid with what most rules need to know about it.</summary>
/// <param name="Entity">The object. Everything in a copy of a prefab has the copy.</param>
/// <param name="Name">Its name, in a copy <c>door-1/leaf</c>.</param>
/// <param name="Solid">The shape.</param>
/// <param name="Pose">Where it is.</param>
/// <param name="Bounds">The box around it.</param>
public sealed record LevelRuleSolid(Entity Entity, string Name, Solid Solid, Pose Pose, LevelBounds Bounds)
{
    /// <summary>Of the object.</summary>
    public StableId Id
    {
        get;
        init;
    }

    // Tells the solids of one object apart.
    internal int Order
    {
        get;
        init;
    }

    /// <summary>What it means to the game, or null.</summary>
    public EntityClass? Role
    {
        get;
        init;
    }

    /// <summary>The prefab it comes from, or null for a normal object.</summary>
    public string? Prefab
    {
        get;
        init;
    }

    /// <summary>Whether both are in the same copy. How they lie is then a matter of the prefab and not of this level.</summary>
    public bool IsInSameCopyAs(LevelRuleSolid other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Prefab != null && Entity == other.Entity;
    }

    /// <summary>Whether a point of the world is inside.</summary>
    public bool Contains(Double3 point)
    {
        return Bounds.Contains(point.ToVector3()) && Solid.Contains(Pose.ToLocal(point));
    }
}

/// <summary>Runs the rules.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelChecker : IModule
{
    /// <summary>All rules, by name.</summary>
    IReadOnlyList<LevelRuleInfo> GetRules();

    /// <param name="document">The level. It is not changed.</param>
    /// <param name="rules">The names of the rules to use. Null or empty for all.</param>
    /// <param name="settings">Limits that differ from the defaults, such as <c>door.min_width</c>.</param>
    /// <exception cref="LevelEditException">There is no such rule or setting.</exception>
    LevelCheckReport Check(LevelDocument document, IReadOnlyCollection<string>? rules = null,
        IReadOnlyDictionary<string, double>? settings = null);

    /// <summary>
    ///     Does one piece of looking for what is worth a note, see <see cref="ILevelRule.IsForNotes" />, and says whether there is more. One piece is short, so that it can
    ///     be done with <see cref="IBackground" /> also where there is only one thread.
    /// </summary>
    /// <param name="problems">What is known so far, and where to look. Its level may belong to another thread than the one on the screen.</param>
    bool Look(LevelProblems problems);

    /// <summary>
    ///     The repairs of all modules for things that were found, the most likely first. Each one was tried on a copy: it can be done, the problem
    ///     is gone afterwards, and neither its rule nor one of those for notes finds anything new, except what is often meant, see <see cref="LevelFinding.IsOftenMeant" />. This takes as long as making the copy.
    /// </summary>
    /// <param name="document">The level they were found in, or a <see cref="LevelDocument.CopyToRead" /> of it. It is not changed.</param>
    /// <param name="findings">From <see cref="Check" /> or <see cref="LevelProblems.Findings" />.</param>
    /// <returns>For each of them its repairs, in the same order.</returns>
    IReadOnlyList<IReadOnlyList<LevelRepair>> RepairsFor(LevelDocument document, IReadOnlyList<LevelFinding> findings)
    {
        return BeginRepairs(document, findings).ToEnd();
    }

    /// <summary>The same in short pieces, for <see cref="IBackground" />. The level must not change until it is finished.</summary>
    Steps<IReadOnlyList<IReadOnlyList<LevelRepair>>> BeginRepairs(LevelDocument document, IReadOnlyList<LevelFinding> findings);
}

/// <summary>A rule as data. The names of its settings have the rule's name in front.</summary>
public sealed record LevelRuleInfo(string Name, string Description, IReadOnlyList<LevelRuleSetting> Settings);

/// <param name="Rules">The rules that looked.</param>
/// <param name="Findings">What they found, rule by rule.</param>
/// <param name="Failed">Rules that could not finish, with the reason. The others are not affected.</param>
/// <param name="Accepted">What they found that somebody has said is meant, see <see cref="AcceptedProblems" />.</param>
public sealed record LevelCheckReport(IReadOnlyList<string> Rules, IReadOnlyList<LevelFinding> Findings, IReadOnlyList<string> Failed, IReadOnlyList<LevelFinding> Accepted);
