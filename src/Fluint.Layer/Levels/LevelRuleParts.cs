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
    private static readonly Of Nothing = new([], [], default);

    private readonly Dictionary<StableId, Of> _objects = [];
    // Groups and layers, with what decides whether the things in them are hidden.
    private readonly Dictionary<StableId, (bool IsHidden, StableId Group, StableId Layer)> _holders = [];
    private readonly List<LevelRuleSolid> _solids = [];
    private readonly List<LevelRulePoint> _points = [];

    // Put together when somebody asks, and again after a change.
    private BoxIndex<LevelRuleSolid>? _solidsByPlace;
    private BoxIndex<Entity>? _objectsByPlace;

    private sealed record Of(LevelRuleSolid[] Solids, LevelRulePoint[] Points, Look Look);

    /// <summary>All that decides what the parts of an object are. The form is one of the things that never change, so a copy or a repeat does not have to be taken apart to compare it.</summary>
    private readonly record struct Look(bool IsHidden, object? Form, Pose Pose, string? Name);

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

    /// <summary>The solids whose boxes reach into another box.</summary>
    public IEnumerable<LevelRuleSolid> SolidsIn(LevelBounds box)
    {
        return (_solidsByPlace ??= new BoxIndex<LevelRuleSolid>([.. _solids.Select(solid => (solid, solid.Bounds))])).In(box);
    }

    /// <summary>The objects that can be met in a box: solids, ground, and what stands for a missing prefab. Those that are hidden are left out.</summary>
    public IReadOnlyCollection<Entity> ObjectsIn(LevelBounds box)
    {
        return [.. (_objectsByPlace ??= new BoxIndex<Entity>(Meetable())).In(box)];

        List<(Entity, LevelBounds)> Meetable()
        {
            var all = new List<(Entity, LevelBounds)>();
            foreach (var entity in Document.Objects().Where(entity => !Document.IsHidden(entity)))
            {
                var bounds = Document.PiecesOf(entity).Where(piece => !piece.IsPoint).Select(piece => piece.Bounds()).Aggregate(Document.GroundOf(entity)?.Bounds, LevelBounds.Union);
                if (bounds is { } around)
                {
                    all.Add((entity, around));
                }
            }

            return all;
        }
    }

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
            foreach (var id in candidates)
            {
                if (_objects.TryGetValue(id, out var known) && !affected.Contains(id) && registry.TryGetEntity(id, out var entity) && !IsSame(known.Look, LookOf(entity)))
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
        (_solidsByPlace, _objectsByPlace) = (null, null);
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
        (_solidsByPlace, _objectsByPlace) = (null, null);
        foreach (var _ in Adding(objects))
        {
        }
    }

    /// <summary>The same with a pause after every part, for whoever cannot do it all at once.</summary>
    public IEnumerable<object?> Adding(IReadOnlyCollection<StableId> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        (_solidsByPlace, _objectsByPlace) = (null, null);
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

            var look = LookOf(entity);
            var (solids, points) = (new List<LevelRuleSolid>(1), new List<LevelRulePoint>());
            foreach (var piece in look.IsHidden ? [] : Document.PiecesOf(entity).Where(piece => !piece.IsPlaceholder))
            {
                if (piece.IsPoint)
                {
                    points.Add(new LevelRulePoint(entity, piece.Name, piece.Role?.ClassName ?? "", piece.Pose.Position) { Id = id });
                }
                else
                {
                    var prefab = Document.Registry.TryGet<PrefabLink>(entity, out var link) ? link.Path : null;
                    solids.Add(new LevelRuleSolid(entity, piece.Name, piece.Solid!, piece.Pose, piece.Bounds()!.Value) { Id = id, Order = solids.Count, Role = piece.Role, Prefab = prefab });
                }

                yield return null;
            }

            _objects[id] = new Of([.. solids], [.. points], look);
            _solids.AddRange(solids);
            _points.AddRange(points);
            yield return null;
        }
    }

    private (bool, StableId, StableId) HolderOf(Entity entity)
    {
        var registry = Document.Registry;
        return (registry.Has<HiddenMarker>(entity), registry.TryGet<GroupMember>(entity, out var member) ? member.Group : default, registry.TryGet<OnLayer>(entity, out var on) ? on.Layer : default);
    }

    private Look LookOf(Entity entity)
    {
        object? form = Document.Repeats.Of(entity);
        form ??= Document.ContentOf(entity);
        form ??= Document.TryGetSolid(entity, out var solid) ? solid : null;
        return new Look(Document.IsHidden(entity), form, Document.PoseOf(entity), Document.NameOf(entity));
    }

    private static bool IsSame(in Look a, in Look b)
    {
        return a.IsHidden == b.IsHidden && ReferenceEquals(a.Form, b.Form) && a.Pose == b.Pose && a.Name == b.Name;
    }
}
