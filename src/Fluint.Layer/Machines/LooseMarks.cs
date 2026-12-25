//
// LooseMarks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Machines;

/// <summary>Which objects of a level, or of what is in a prefab, are <see cref="Loose" />, and which of them are one piece. As it is now: read it again after a change.</summary>
public sealed class LooseMarks
{
    private const int Deepest = 64;

    private readonly LevelDocument _document;
    private readonly HashSet<Entity> _joined = [];
    private readonly HashSet<Entity> _carryingJoints = [];
    private readonly Dictionary<Entity, (Entity? Root, bool Apart)> _owners = [];
    private List<Entity>? _carriers;

    public LooseMarks(LevelDocument document)
    {
        _document = document;
        foreach (var _ in document.Registry.View<Loose>())
        {
            HasAny = true;
            break;
        }

        if (!HasAny)
        {
            return;
        }

        foreach (var row in document.Registry.View<Joint>())
        {
            var joint = row.Item1;
            if (joint.Carries && document.Registry.TryGetEntity(joint.Part, out var part) && (joint.On.IsNone || document.Registry.TryGetEntity(joint.On, out _)))
            {
                _joined.Add(part);
                if (!joint.On.IsNone)
                {
                    _carryingJoints.Add(row.Entity);
                }
            }
        }
    }

    /// <summary>Whether anything has the mark at all.</summary>
    public bool HasAny
    {
        get;
    }

    /// <summary>The object or group that falls as one piece with this object in it, or null when it stands still or a joint moves it.</summary>
    public Entity? PieceOf(Entity entity)
    {
        if (!HasAny)
        {
            return null;
        }

        var (root, apart) = Owner(entity, 0);
        return !apart ? root
            // What somebody has changed on something living stays with it.
            : _document.Registry.Has<ByHand>(entity) && _document.GroupOf(entity) is { } living ? living : entity;
    }

    /// <summary>
    ///     The loose things that joints fasten other parts to, such as the body that wheels turn on. Such a thing does not fall alone: it is a part of its machine, and carries all of it. In the
    ///     order in which they were made.
    /// </summary>
    public IReadOnlyList<Entity> Carriers
    {
        get
        {
            if (_carriers == null)
            {
                var found = new HashSet<Entity>();
                foreach (var joint in _carryingJoints)
                {
                    if (_document.Registry.TryGetEntity(_document.Registry.Get<Joint>(joint).On, out var on) && PieceOf(on) is { } piece)
                    {
                        found.Add(piece);
                    }
                }

                _carriers = [.. found.OrderBy(_document.IdOf)];
            }

            return _carriers;
        }
    }

    // The nearest thing around an object that says how it moves: a joint, a mark, or nothing.
    private (Entity? Root, bool Apart) Owner(Entity entity, int depth)
    {
        if (_owners.TryGetValue(entity, out var known))
        {
            return known;
        }

        var own = _joined.Contains(entity) ? (null, false)
            : _document.Registry.TryGet<Loose>(entity, out var loose) ? (entity, loose.Apart && _document.Registry.Has<GroupMarker>(entity))
            : depth < Deepest && _document.GroupOf(entity) is { } group ? Owner(group, depth + 1)
            : ((Entity?)null, false);
        _owners[entity] = own;
        return own;
    }
}
