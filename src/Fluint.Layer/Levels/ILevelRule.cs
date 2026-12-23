//
// ILevelRule.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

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

    IEnumerable<LevelFinding> Check(LevelRuleContext context);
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
}

/// <summary>What a rule gets: the level and the limits for this check.</summary>
public sealed class LevelRuleContext
{
    private readonly IReadOnlyDictionary<string, double?> _settings;

    public LevelRuleContext(LevelDocument document, IReadOnlyDictionary<string, double?> settings)
    {
        ArgumentNullException.ThrowIfNull(document);
        _settings = settings;
        Document = document;
        Solids = document.Objects().Where(entity => !document.IsHidden(entity) && document.TryGetSolid(entity, out _))
            .Select(entity => document.TryGetSolid(entity, out var solid) && document.BoundsOf(entity) is { } bounds
                ? new LevelRuleSolid(entity, document.NameOf(entity), solid, document.PoseOf(entity), bounds) : null)
            .OfType<LevelRuleSolid>().ToList();
    }

    public LevelDocument Document
    {
        get;
    }

    /// <summary>Everything solid that is not hidden.</summary>
    public IReadOnlyList<LevelRuleSolid> Solids
    {
        get;
    }

    /// <summary>The value of one of the rule's own settings.</summary>
    public double? Find(string setting)
    {
        return _settings[setting];
    }

    /// <summary>The value of a setting that has a default.</summary>
    public double Get(string setting)
    {
        return _settings[setting] ?? throw new InvalidOperationException($"{setting} has no value.");
    }
}

/// <summary>A solid with what most rules need to know about it.</summary>
public sealed record LevelRuleSolid(Entity Entity, string Name, Solid Solid, Pose Pose, LevelBounds Bounds)
{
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
}

/// <summary>A rule as data. The names of its settings have the rule's name in front.</summary>
public sealed record LevelRuleInfo(string Name, string Description, IReadOnlyList<LevelRuleSetting> Settings);

/// <param name="Rules">The rules that looked.</param>
/// <param name="Findings">What they found, rule by rule.</param>
/// <param name="Failed">Rules that could not finish, with the reason. The others are not affected.</param>
public sealed record LevelCheckReport(IReadOnlyList<string> Rules, IReadOnlyList<LevelFinding> Findings, IReadOnlyList<string> Failed);
