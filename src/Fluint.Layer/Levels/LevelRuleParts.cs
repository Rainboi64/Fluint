//
// LevelRuleParts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels;

/// <summary>What <see cref="ILevelRule" />s look at: every solid and every point of a level that is not hidden, taken apart once and then only where something has changed.</summary>
public sealed class LevelRuleParts
{
    private static readonly Of Nothing = new([], []);

    private readonly Dictionary<StableId, Of> _objects = [];
    // Groups and layers, with what decides whether the things in them are hidden.
    private readonly Dictionary<StableId, (bool IsHidden, StableId Group, StableId Layer)> _holders = [];
    private readonly List<LevelRuleSolid> _solids = [];
    private readonly List<LevelRulePoint> _points = [];

    private sealed record Of(LevelRuleSolid[] Solids, LevelRulePoint[] Points);

    /// <param name="document">The level.</param>
    /// <param name="isEmpty">Whether to begin with nothing, for a level that is told with <see cref="Add" /> piece by piece.</param>
    public LevelRuleParts(LevelDocument document, bool isEmpty = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        Document = document;
        if (!isEmpty)
        {
            Add([.. document.Objects().Select(document.IdOf)]);
        }
    }

    public LevelDocument Document
    {
        get;
    }

    /// <summary>Everything solid, with what is in copies of prefabs and what repeats show.</summary>
    public IReadOnlyList<LevelRuleSolid> Solids => _solids;

    /// <summary>The entities that are points.</summary>
    public IReadOnlyList<LevelRulePoint> Points => _points;

    /// <summary>The solids of one object. None when it is hidden or gone.</summary>
    public IReadOnlyList<LevelRuleSolid> SolidsOf(StableId id)
    {
        return _objects.GetValueOrDefault(id, Nothing).Solids;
    }

    /// <summary>
    ///     What looks different after a change: also what is in a group that is hidden now, what a repeat shows of something in it, and copies of a prefab that has changed. It
    ///     only finds out; whoever asks goes on with <see cref="Remove" /> and <see cref="Add" />.
    /// </summary>
    /// <param name="changed">What was changed itself. All of it is in the answer.</param>
    /// <param name="hasPrefabs">Whether prefabs were read again.</param>
    public IReadOnlySet<StableId> AffectedBy(IReadOnlyCollection<StableId> changed, bool hasPrefabs = false)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var affected = changed.ToHashSet();
        var registry = Document.Registry;
        foreach (var id in changed)
        {
            if (!_holders.TryGetValue(id, out var before))
            {
                continue;
            }

            if (!registry.TryGetEntity(id, out var entity) || before != HolderOf(entity))
            {
                // Rare, and nobody knows how deep the things in it are. So all are compared.
                AddDifferent(_objects.Keys.Where(other => !affected.Contains(other)).ToList());
                return affected;
            }
        }

        if (hasPrefabs)
        {
            var copies = new List<StableId>();
            foreach (var row in registry.View<PrefabLink>())
            {
                copies.Add(Document.IdOf(row.Entity));
            }

            AddDifferent(copies);
        }

        var repeats = new List<StableId>();
        foreach (var row in registry.View<Repeat>())
        {
            repeats.Add(Document.IdOf(row.Entity));
        }

        AddDifferent(repeats);
        return affected;

        void AddDifferent(List<StableId> candidates)
        {
            foreach (var id in candidates.Where(id => !affected.Contains(id)))
            {
                if (_objects.TryGetValue(id, out var known) && registry.TryGetEntity(id, out var entity) && !IsSame(known, Read(id, entity)))
                {
                    affected.Add(id);
                }
            }
        }
    }

    /// <summary>Forgets objects.</summary>
    public void Remove(IReadOnlySet<StableId> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        var hadAny = false;
        foreach (var id in objects)
        {
            _holders.Remove(id);
            hadAny |= _objects.Remove(id, out var known) && known.Solids.Length + known.Points.Length > 0;
        }

        if (hadAny)
        {
            _solids.RemoveAll(solid => objects.Contains(solid.Id));
            _points.RemoveAll(point => objects.Contains(point.Id));
        }
    }

    /// <summary>Takes objects in that are not known yet, or were removed. Those that are not there any more are left out.</summary>
    public void Add(IReadOnlyCollection<StableId> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        foreach (var id in objects)
        {
            if (!Document.Registry.TryGetEntity(id, out var entity) || Document.IsSetting(entity))
            {
                continue;
            }

            if (Document.Registry.Has<GroupMarker>(entity) || Document.Registry.Has<LayerMarker>(entity))
            {
                _holders[id] = HolderOf(entity);
            }

            var parts = Read(id, entity);
            _objects[id] = parts;
            _solids.AddRange(parts.Solids);
            _points.AddRange(parts.Points);
        }
    }

    private (bool, StableId, StableId) HolderOf(Entity entity)
    {
        var registry = Document.Registry;
        return (registry.Has<HiddenMarker>(entity), registry.TryGet<GroupMember>(entity, out var member) ? member.Group : default, registry.TryGet<OnLayer>(entity, out var on) ? on.Layer : default);
    }

    private Of Read(StableId id, Entity entity)
    {
        if (Document.IsHidden(entity))
        {
            return Nothing;
        }

        var prefab = Document.Registry.TryGet<PrefabLink>(entity, out var link) ? link.Path : null;
        var (solids, points) = (new List<LevelRuleSolid>(1), new List<LevelRulePoint>());
        foreach (var piece in Document.PiecesOf(entity).Where(piece => !piece.IsPlaceholder))
        {
            if (piece.IsPoint)
            {
                points.Add(new LevelRulePoint(entity, piece.Name, piece.Role?.ClassName ?? "", piece.Pose.Position) { Id = id });
            }
            else
            {
                solids.Add(new LevelRuleSolid(entity, piece.Name, piece.Solid!, piece.Pose, piece.Bounds()!.Value) { Id = id, Order = solids.Count, Role = piece.Role, Prefab = prefab });
            }
        }

        return solids.Count + points.Count == 0 ? Nothing : new Of([.. solids], [.. points]);
    }

    private static bool IsSame(Of a, Of b)
    {
        return a.Points.AsSpan().SequenceEqual(b.Points) && a.Solids.Length == b.Solids.Length
               && a.Solids.Zip(b.Solids).All(pair => ReferenceEquals(pair.First.Solid, pair.Second.Solid) && pair.First.Pose == pair.Second.Pose && pair.First.Name == pair.Second.Name);
    }
}
