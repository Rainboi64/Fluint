//
// LevelRepeats.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>
///     What the repeats of a level show. It follows from the level alone, so it is never saved, undone or sent to others, and is put together
///     when somebody asks after a change.
/// </summary>
public sealed class LevelRepeats
{
    private readonly LevelDocument _document;
    private readonly Dictionary<Entity, Made> _made = [];
    private readonly HashSet<Entity> _open = [];
    private ILookup<StableId, Entity>? _members;
    private long _membersRevision = -1;
    private long _revision = -1;
    private long _pieces;

    internal LevelRepeats(LevelDocument document)
    {
        _document = document;
    }

    /// <summary>Whether anything in the level is repeated.</summary>
    public bool HasAny
    {
        get
        {
            foreach (var _ in _document.Registry.View<Repeat>())
            {
                return true;
            }

            return false;
        }
    }

    /// <summary>What a repeat shows beside the first. Null when the object is none.</summary>
    public RepeatContent? Of(Entity entity)
    {
        if (!_document.Registry.Has<Repeat>(entity))
        {
            return null;
        }

        var revision = _document.ContentRevision;
        if (revision != _revision)
        {
            (_revision, _pieces) = (revision, 0);
            foreach (var gone in _made.Keys.Where(known => !_document.Registry.IsAlive(known) || !_document.Registry.Has<Repeat>(known)).ToList())
            {
                _made.Remove(gone);
            }

            // Always in the same order, so that with too many it is always the same ones that are not shown.
            var all = new List<Entity>();
            foreach (var row in _document.Registry.View<Repeat>())
            {
                all.Add(row.Entity);
            }

            foreach (var one in all.OrderBy(_document.IdOf))
            {
                Bring(one, revision);
            }
        }

        return _made.TryGetValue(entity, out var made) ? made.Content : null;
    }

    /// <summary>The names of what is shown several times: all that is in the repeat and could be seen, also in groups.</summary>
    public IReadOnlyList<Entity> FirstOf(Entity repeat)
    {
        return [.. Inside(repeat).Select(item => item.Entity)];
    }

    /// <summary>The repeat around an object, the innermost one, or null.</summary>
    public Entity? Around(Entity entity)
    {
        for (var (depth, current) = (0, entity); depth < 64 && _document.GroupOf(current) is { } group; depth++)
        {
            if (_document.Registry.Has<Repeat>(group))
            {
                return group;
            }

            current = group;
        }

        return null;
    }

    /// <summary>How much there is to draw in all but the first, as in <see cref="PrefabContent.Weight" />, without putting anything together.</summary>
    /// <param name="repeat">The repeat.</param>
    /// <param name="prefabs">What is known about the prefabs.</param>
    public long WeightOf(Entity repeat, IReadOnlyDictionary<string, PrefabContent> prefabs)
    {
        return Math.Min(WeightOf(repeat, prefabs, 0), RepeatContent.MostPieces + 1);
    }

    private long WeightOf(Entity repeat, IReadOnlyDictionary<string, PrefabContent> prefabs, int depth)
    {
        var registry = _document.Registry;
        if (!registry.TryGet<Repeat>(repeat, out var numbers) || numbers.Problem != null)
        {
            return 0;
        }

        long weight = 0;
        foreach (var (member, _) in Inside(repeat))
        {
            weight += registry.TryGet<PrefabLink>(member, out var link) ? prefabs.GetValueOrDefault(link.Path ?? "")?.Weight ?? 1
                : registry.Has<Grown>(member) ? _document.Growths.WeightOf(_document.IdOf(member), prefabs)
                : registry.Has<Repeat>(member) ? depth < 8 ? WeightOf(member, prefabs, depth + 1) : RepeatContent.MostPieces : 1;
        }

        return Math.Min(weight, RepeatContent.MostPieces + 1) * (numbers.Total - 1);
    }

    private void Bring(Entity entity, long revision)
    {
        if (_made.TryGetValue(entity, out var known) && known.Revision == revision)
        {
            return;
        }

        // Two users can put two repeats into each other. Then the inner one shows nothing.
        if (!_open.Add(entity))
        {
            return;
        }

        try
        {
            var registry = _document.Registry;
            registry.TryGet<Repeat>(entity, out var repeat);
            var frame = _document.PoseOf(entity);
            var parts = new List<Part>();
            foreach (var (member, isHidden) in Inside(entity))
            {
                if (registry.Has<Repeat>(member))
                {
                    Bring(member, revision);
                }

                if (!isHidden)
                {
                    parts.Add(PartOf(member));
                }
            }

            if (known == null || known.IsRefused || known.Repeat != repeat || known.Frame != frame || !known.Parts.AsSpan().SequenceEqual(parts.ToArray()))
            {
                // With other numbers the first is still the same, and whoever has drawn it need not do so again.
                var shape = known is { IsRefused: false, Content.Problem: null } && known.Repeat.Kind != RepeatKind.Mirror && known.Parts.AsSpan().SequenceEqual(parts.ToArray())
                    ? known.Content.Shape : (ImmutableArray<LevelPiece>?)null;
                known = new Made([.. parts], repeat, frame, Make(entity, repeat, frame, parts, shape));
                _made[entity] = known;
            }

            known.Revision = revision;
            _pieces += (long)known.Content.Shape.Length * known.Content.Places.Length;
            if (_pieces > RepeatContent.MostPieces)
            {
                _pieces -= (long)known.Content.Shape.Length * known.Content.Places.Length;
                _made[entity] = new Made(known.Parts, repeat, frame, Refused(frame, string.Create(CultureInfo.InvariantCulture,
                    $"{_document.NameOf(entity)} shows only the first, because all repeats together would have more than {RepeatContent.MostPieces:#,0} objects.")))
                {
                    Revision = revision, IsRefused = true // With fewer others it can be shown again.
                };
            }
        }
        finally
        {
            _open.Remove(entity);
        }
    }

    private Part PartOf(Entity member)
    {
        var registry = _document.Registry;
        object? form = registry.Has<Repeat>(member) ? _made.GetValueOrDefault(member)?.Content.Content : _document.ContentOf(member);
        form ??= _document.TryGetSolid(member, out var solid) ? solid : null;
        return new Part(member, form, _document.PoseOf(member), _document.NameOf(member), registry.TryGet<EntityClass>(member, out var role) ? role : null);
    }

    private RepeatContent Make(Entity entity, Repeat repeat, Pose frame, List<Part> parts, ImmutableArray<LevelPiece>? known)
    {
        var name = _document.NameOf(entity);
        if (repeat.Problem is { } problem)
        {
            return Refused(frame, $"{name} shows only the first. {problem}");
        }

        // Counted before it is put together: a repeat in a repeat in a repeat soon has more than there is room for.
        var others = repeat.Total - 1;
        var weight = parts.Sum(part => part.Form is PrefabContent content ? content.Weight : 1);
        if (weight * others > RepeatContent.MostPieces)
        {
            return Refused(frame, string.Create(CultureInfo.InvariantCulture, $"{name} shows only the first, because it would have {weight * others:#,0} objects."));
        }

        var shape = known ?? parts.SelectMany(part => _document.PiecesOf(part.Entity)).ToImmutableArray();
        if (repeat.Kind == RepeatKind.Mirror)
        {
            return new RepeatContent(frame, [.. shape.Select(piece => RepeatContent.Mirror(piece, frame))], [Pose.Identity], null);
        }

        var middle = repeat is { Kind: RepeatKind.Around, Upright: true }
            ? MiddleOf(shape) ?? frame.Position : default;
        var places = new Pose[others];
        for (var i = 0; i < places.Length; i++)
        {
            places[i] = repeat.PlaceOf(frame, i + 1, middle);
        }

        return new RepeatContent(frame, shape, [.. places], null);
    }

    // Not that of the box around them: turned together with everything else, a box around something else would come out.
    private static Double3? MiddleOf(ImmutableArray<LevelPiece> pieces)
    {
        var sum = pieces.Aggregate(Double3.Zero, (all, piece) => all + (piece.IsPoint ? piece.Pose.Position : piece.Pose.ToWorld((piece.Box?.Bounds ?? piece.Solid!.Bounds())?.Center ?? Vector3.Zero)));
        return pieces.IsEmpty ? null : sum * (1.0 / pieces.Length);
    }

    private static RepeatContent Refused(Pose frame, string problem)
    {
        return new RepeatContent(frame, [], [], problem);
    }

    /// <summary>What is in it, also in groups, but not what is only shown by a repeat in it. With whether it is hidden by itself, its layer or a group in here.</summary>
    private List<(Entity Entity, bool IsHidden)> Inside(Entity repeat)
    {
        var registry = _document.Registry;
        if (_membersRevision != _document.Revision)
        {
            (_members, _membersRevision) = (MembersNow(), _document.Revision);
        }

        var found = new List<(Entity, bool)>();
        var seen = new HashSet<Entity> { repeat };
        var waiting = new Queue<(Entity Entity, bool IsHidden)>([(repeat, false)]);
        while (waiting.TryDequeue(out var group))
        {
            foreach (var member in _members![_document.IdOf(group.Entity)])
            {
                if (!seen.Add(member))
                {
                    continue;
                }

                var isHidden = group.IsHidden || registry.Has<HiddenMarker>(member) || (_document.LayerOf(member) is { } layer && registry.Has<HiddenMarker>(layer));
                var isGroup = registry.Has<GroupMarker>(member);
                if (!isGroup || registry.Has<Repeat>(member))
                {
                    found.Add((member, isHidden));
                }

                if (isGroup || registry.Has<Grown>(member))
                {
                    waiting.Enqueue((member, isHidden)); // What was changed by hand is an object of its own.
                }
            }
        }

        return found;
    }

    private ILookup<StableId, Entity> MembersNow()
    {
        var all = new List<(StableId Group, StableId Id, Entity Entity)>();
        foreach (var row in _document.Registry.View<GroupMember>())
        {
            all.Add((row.Item1.Group, _document.IdOf(row.Entity), row.Entity));
        }

        return all.OrderBy(member => member.Id).ToLookup(member => member.Group, member => member.Entity);
    }

    /// <summary>All that decides what a member looks like. The form is one of the objects that never change.</summary>
    private readonly record struct Part(Entity Entity, object? Form, Pose Pose, string Name, EntityClass? Role)
    {
        public bool Equals(Part other)
        {
            return Entity == other.Entity && ReferenceEquals(Form, other.Form) && Pose == other.Pose && Name == other.Name && Nullable.Equals(Role, other.Role);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Entity, Pose);
        }
    }

    private sealed class Made(Part[] parts, Repeat repeat, Pose frame, RepeatContent content)
    {
        public Part[] Parts => parts;
        public Repeat Repeat => repeat;
        public Pose Frame => frame;
        public RepeatContent Content => content;
        public long Revision;
        public bool IsRefused;
    }
}
