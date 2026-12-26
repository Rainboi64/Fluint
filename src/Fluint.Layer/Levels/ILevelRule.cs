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

    /// <summary>
    ///     Whether the editor should look by itself while somebody builds, and show what has a <see cref="LevelFinding.Short" /> sentence at the part it
    ///     is about. Asked after every change, so it has to be answered at once: is there anything in the level that this rule is about?
    /// </summary>
    bool IsForNotes(LevelDocument document)
    {
        return false;
    }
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

    /// <summary>Always the same for the same kind of problem, such as <c>gears_apart</c>. An <see cref="ILevelRepair" /> knows it by this. Empty when nobody has given it one.</summary>
    public string Code
    {
        get;
        init;
    } = "";

    /// <summary>What it is about, by id. The first is where somebody has to look.</summary>
    public IReadOnlyList<StableId> About
    {
        get;
        init;
    } = [];

    /// <summary>What was measured, by name, for whoever repairs it.</summary>
    public IReadOnlyDictionary<string, double> Measured
    {
        get;
        init;
    } = new Dictionary<string, double>();

    /// <summary>The problem in one short sentence for the person who builds, without numbers and without advice. Names of objects go through <see cref="LocalText.Called" />. Without one it is only found by a check.</summary>
    [JsonIgnore]
    public LocalText? Short
    {
        get;
        init;
    }

    /// <summary>The reason, in one more short sentence.</summary>
    [JsonIgnore]
    public LocalText? Reason
    {
        get;
        init;
    }

    /// <summary>Whether it is the same problem as another one, although a distance in it may have changed.</summary>
    public bool IsSameAs(LevelFinding other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Rule == other.Rule && Code == other.Code && (Code.Length > 0 ? About.SequenceEqual(other.About) : Message == other.Message);
    }

    /// <summary>What stays the same as long as nothing about the problem changes. Whoever leaves it alone means exactly this.</summary>
    [JsonIgnore]
    public string Signature => $"{Rule}/{Code}/{string.Join(',', About)}/{Message}";
}

/// <summary>What a rule gets: the level and the limits for this check.</summary>
public sealed class LevelRuleContext
{
    private readonly IReadOnlyDictionary<string, double?> _settings;
    private readonly Lazy<IReadOnlyList<LevelRuleSolid>> _solids;
    private readonly Lazy<IReadOnlyList<LevelRulePoint>> _points;
    private ILookup<(StableId, string), LevelRuleSolid>? _byName;

    public LevelRuleContext(LevelDocument document, IReadOnlyDictionary<string, double?> settings)
    {
        ArgumentNullException.ThrowIfNull(document);
        _settings = settings;
        Document = document;
        // Rules that ask for neither, such as those for machines, do not wait for them.
        var pieces = new Lazy<List<(Entity Entity, LevelPiece Piece)>>(() => document.Objects().Where(entity => !document.IsHidden(entity))
            .SelectMany(entity => document.PiecesOf(entity).Where(piece => !piece.IsPlaceholder).Select(piece => (Entity: entity, Piece: piece))).ToList());
        _solids = new Lazy<IReadOnlyList<LevelRuleSolid>>(() => pieces.Value.Where(item => !item.Piece.IsPoint).Select(item => new LevelRuleSolid(item.Entity, item.Piece.Name, item.Piece.Solid!, item.Piece.Pose,
            item.Piece.Bounds()!.Value) { Role = item.Piece.Role, Prefab = PrefabOf(item.Entity), Whole = WholeOf(item.Entity) }).ToList());
        _points = new Lazy<IReadOnlyList<LevelRulePoint>>(() => pieces.Value.Where(item => item.Piece.IsPoint)
            .Select(item => new LevelRulePoint(item.Entity, item.Piece.Name, item.Piece.Role?.ClassName ?? "", item.Piece.Pose.Position)).ToList());
        return;

        string? PrefabOf(Entity entity)
        {
            return document.Registry.TryGet<Grown>(WholeOf(entity), out var grown) ? grown.Script : document.Registry.TryGet<PrefabLink>(entity, out var link) ? link.Path : null;
        }

        // What was changed by hand still belongs to the living object.
        Entity WholeOf(Entity entity)
        {
            return document.Registry.Has<ByHand>(entity) && document.GroupOf(entity) is { } thing ? thing : entity;
        }
    }

    public LevelDocument Document
    {
        get;
    }

    /// <summary>Everything solid that is not hidden, with what is in copies of prefabs.</summary>
    public IReadOnlyList<LevelRuleSolid> Solids => _solids.Value;

    /// <summary>The entities that are points, also those in copies of prefabs.</summary>
    public IReadOnlyList<LevelRulePoint> Points => _points.Value;

    /// <summary>What a ray of <see cref="ILevelQueries.Raycast" /> hit. Null when it is not one of <see cref="Solids" />.</summary>
    public LevelRuleSolid? SolidOf(LevelRayHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);
        _byName ??= Solids.ToLookup(solid => (Document.IdOf(solid.Entity), solid.Name));
        return _byName[(hit.Id, hit.Name)].FirstOrDefault();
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

/// <summary>A point with a class, such as a lamp.</summary>
public sealed record LevelRulePoint(Entity Entity, string Name, string Class, Vector3 Position);

/// <summary>A solid with what most rules need to know about it.</summary>
/// <param name="Entity">The object. Everything in a copy of a prefab has the copy.</param>
/// <param name="Name">Its name, in a copy <c>door-1/leaf</c>.</param>
/// <param name="Solid">The shape.</param>
/// <param name="Pose">Where it is.</param>
/// <param name="Bounds">The box around it.</param>
public sealed record LevelRuleSolid(Entity Entity, string Name, Solid Solid, Pose Pose, LevelBounds Bounds)
{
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

    /// <summary>The copy or the living object that it is a part of.</summary>
    public Entity Whole
    {
        get;
        init;
    } = Entity;

    /// <summary>Whether both are in the same copy or living object. How they lie is then a matter of the prefab or the script and not of this level.</summary>
    public bool IsInSameCopyAs(LevelRuleSolid other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Prefab != null && Whole == other.Whole;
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

    /// <summary>The rules that have something to look at in this level while somebody builds, see <see cref="ILevelRule.IsForNotes" />. Quick.</summary>
    IReadOnlyList<string> RulesForNotes(LevelDocument document);

    /// <summary>
    ///     The repairs of all modules for something that was found, the most likely first. Each one was tried on a copy: it can be done, the problem
    ///     is gone afterwards, and its rule finds nothing new. This takes as long as several checks.
    /// </summary>
    /// <param name="document">The level it was found in, or a <see cref="LevelDocument.CopyToRead" /> of it. It is not changed.</param>
    /// <param name="finding">From <see cref="Check" />.</param>
    IReadOnlyList<LevelRepair> RepairsFor(LevelDocument document, LevelFinding finding);
}

/// <summary>A rule as data. The names of its settings have the rule's name in front.</summary>
public sealed record LevelRuleInfo(string Name, string Description, IReadOnlyList<LevelRuleSetting> Settings);

/// <param name="Rules">The rules that looked.</param>
/// <param name="Findings">What they found, rule by rule.</param>
/// <param name="Failed">Rules that could not finish, with the reason. The others are not affected.</param>
public sealed record LevelCheckReport(IReadOnlyList<string> Rules, IReadOnlyList<LevelFinding> Findings, IReadOnlyList<string> Failed);
