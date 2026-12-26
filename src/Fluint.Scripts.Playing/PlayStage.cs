//
// PlayStage.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Scripts.Playing;

public sealed class PlayStages(IPrefabs? prefabs = null) : IPlayStages
{
    public IPlayStage Create(LevelDocument document, Func<LevelDocument, Entity, bool> isActor)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(isActor);
        return new PlayStage(document, isActor, prefabs);
    }
}

/// <summary>The objects of a level that plays, and how <see cref="LevelMotion" /> shows them.</summary>
/// <remarks>
///     An object that is only somewhere else than in the level is a <see cref="MovingPart" />, so that what is loose meets it. One that looks different, and
///     one that is new, is a <see cref="StageThing" />. A copy of a prefab whose parts move by themselves becomes a thing for each of its parts, but only when the first of them
///     has moved. Until then it is drawn like all other copies.
/// </remarks>
internal sealed partial class PlayStage : IPlayStage
{
    private static readonly WorldObject Nothing = new() { Number = -1, Name = "", Pose = default, Shape = default };

    // Whether something in a prefab acts. The same object means the same content.
    private readonly ConditionalWeakTable<PrefabContent, StrongBox<bool>> _acting = [];
    private readonly LevelDocument _document;
    private readonly Dictionary<Entity, int> _numbers = [];
    private readonly Func<LevelDocument, Entity, bool> _isActor;
    private readonly Dictionary<Entity, long> _followed = [];
    private readonly Dictionary<Entity, MovingPart> _moving = [];

    // By the number of the run.
    private readonly Dictionary<int, string> _makers = [];
    private readonly List<StageActor> _new = [];
    private readonly Dictionary<string, PrefabContent> _known = new(StringComparer.Ordinal);
    private readonly IPrefabs? _prefabs;

    // What there is to know about an object besides what scripts see. By number, and nothing for what a script has made.
    private readonly List<Origin?> _origins = [];
    private readonly HashSet<int> _split = [];

    // As which piece an object of the level falls that is loose from the start, and the things that are loose, with what was seen of them.
    private readonly Dictionary<Entity, int> _fallsAtRest = [];
    private readonly SortedDictionary<int, long> _falling = [];
    private readonly Dictionary<int, (StageThing Thing, WorldObject Shown)> _things = [];
    private readonly World _world;
    private readonly HashSet<int> _looks = [];

    // Objects that have gone their own way once. They do not go back into what falls in the level.
    private readonly HashSet<Entity> _left = [];
    private readonly Queue<(int Number, PrefabContent Content)> _made = [];
    private readonly HashSet<Entity> _acts = [];

    // A repeat is two things: all others that it shows, by which the rest of the level knows it, and the whole with the first in it, which its script moves.
    private readonly Dictionary<(Dictionary<Entity, int> Numbers, Entity Repeat), int> _wholes = [];

    // Of every copy whose parts are known: what is in it, and their numbers.
    private readonly Dictionary<int, (LevelDocument Source, Dictionary<Entity, int> Numbers)> _inside = [];

    // What is no thing in space, but somebody has pointed at it.
    private readonly Dictionary<int, Entity> _pointedAt = [];

    // What was above the ground when it was last put somewhere. Empty in a level without a ground.
    private readonly HashSet<int> _above = [];
    private bool _hasGround;
    private long _prefabVersion;
    private long _revision;
    private int _runs;

    // What was copied together, by the document, until the level changes.
    private readonly Dictionary<LevelDocument, CopiedThings> _copied = new(ReferenceEqualityComparer.Instance);

    public PlayStage(LevelDocument document, Func<LevelDocument, Entity, bool> isActor, IPrefabs? prefabs)
    {
        (_document, _isActor, _prefabs) = (document, isActor, prefabs);
        var entries = LevelWriter.Read(document, IsMovedWhole).Where(entry => document.Registry.TryGetEntity(entry.Id, out var entity) && !document.IsHidden(entity)).Select((entry, i) => entry with { Shown = entry.Shown with { Number = i } }).ToList();
        _world = new World([.. entries.Select(entry => entry.Shown)], document.Objects().Select(document.NameOf), true) { TakeApart = TakeApart };
        foreach (var entry in entries)
        {
            document.Registry.TryGetEntity(entry.Id, out var entity);
            _numbers.Add(entity, entry.Shown.Number);
            _origins.Add(new Origin(entity, entry.Shown, null, default));
        }

        foreach (var entity in document.Objects())
        {
            Act(document, entity, _numbers, document.NameOf(entity), entity, [], []);
        }

        LookForGround();
        foreach (var number in _numbers.Values)
        {
            NoteGround(_world.Find(number)!);
        }

        _world.Dirty.Clear();
        (_revision, _prefabVersion) = (document.ContentRevision, document.Prefabs.Version);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Who is there
    // ---------------------------------------------------------------------------------------------------------

    public IReadOnlyList<StageActor> TakeNew()
    {
        OpenMade();
        if (_new.Count == 0)
        {
            return [];
        }

        StageActor[] all = [.. _new];
        _new.Clear();
        return all;
    }

    public IPlayWorld From(StageActor? who, string by)
    {
        _makers.Add(++_runs, by);
        return _world.For(_runs, who?.Copies ?? [], (id, name, isExact) => Point(who, id, name, isExact));
    }

    public int NumberOf(StableId id)
    {
        return _document.Registry.TryGetEntity(id, out var entity) ? _numbers.GetValueOrDefault(entity, -1) : -1;
    }

    public StableId IdOf(int number)
    {
        return _pointedAt.TryGetValue(number, out var entity) || (_origins.ElementAtOrDefault(number) is { Owner: { } owner, Pieces.IsDefault: true } && (entity = owner) != default) ? _document.IdOf(entity) : StableId.None;
    }

    // From inside of its copies: what is nearest counts, and what is there under the id before what only has the name. What was copied along with the actor goes before both.
    private int Point(StageActor? who, StableId id, string name, bool isExact)
    {
        var copies = who?.Copies ?? [];
        for (var i = copies.Length; !id.IsNone && i >= 0; i--)
        {
            var (source, numbers) = i == 0 ? (_document, _numbers) : _inside.GetValueOrDefault(copies[i - 1]);
            if (source != null && Meant(source, i, id) is { } entity && source.Registry.Has<ObjectName>(entity) | source.Registry.Has<Air>(entity))
            {
                return NumberFor(source, numbers, entity, copies[..i]);
            }
        }

        for (var i = copies.Length; name.Length > 0 && i >= 0; i--)
        {
            var (source, numbers) = i == 0 ? (_document, _numbers) : _inside.GetValueOrDefault(copies[i - 1]);
            foreach (var entity in source?.FindByName(name) ?? [])
            {
                if (NumberFor(source!, numbers, Meant(source!, i, source!.IdOf(entity)) ?? entity, copies[..i]) is var found and >= 0)
                {
                    return found;
                }
            }
        }

        return -1;

        // At each step it is the actor itself, or the copy that it is in.
        Entity? Meant(LevelDocument source, int step, StableId wanted)
        {
            var here = step == copies.Length ? who?.Entity : who!.Links[step]?.Entity;
            if (isExact || here is not { } standing)
            {
                return source.Registry.TryGetEntity(wanted, out var entity) ? entity : null;
            }

            if (!_copied.TryGetValue(source, out var things))
            {
                _copied.Add(source, things = new CopiedThings(source));
            }

            return things.Meant(standing, wanted);
        }
    }

    private int NumberFor(LevelDocument source, Dictionary<Entity, int> numbers, Entity entity, ImmutableArray<int> copies)
    {
        if (_wholes.TryGetValue((numbers, entity), out var whole))
        {
            return whole;
        }

        if (numbers.TryGetValue(entity, out var known))
        {
            return _world.Find(known) == null ? -1 : known;
        }

        OpenMade();
        if (source.Registry.Has<GroupMarker>(entity) && !source.IsHidden(entity))
        {
            Gather(source, entity, numbers, copies);
            return numbers.GetValueOrDefault(entity, -1);
        }

        var isTop = copies.IsEmpty;
        var hidden = isTop && source.IsHidden(entity) ? LevelWriter.ReadOne(source, entity) : null;
        var number = _world.Add(id => hidden != null ? hidden.Shown with { Number = id, IsHidden = true }
            : new WorldObject
            {
                Number = id, Name = source.NameOf(entity), Pose = new UprightPose(source.PoseOf(entity).Position, UprightPose.DirectionOf(source.PoseOf(entity).Rotation)), Turn = source.PoseOf(entity).Rotation,
                Shape = new LevelBounds(Vector3.Zero, Vector3.Zero), ShapeTurn = Quaternion.Identity, In = isTop ? null : copies[^1], IsOnlyPointedAt = true, Source = new ItemSource(source, entity)
            });
        numbers.Add(entity, number);
        _world.Dirty.Remove(number);
        if (hidden != null)
        {
            _origins.Add(new Origin(entity, _world.Find(number)!, null, default));
            return number;
        }

        _origins.Add(null);
        if (isTop)
        {
            _pointedAt.Add(number, entity);
        }

        return number;
    }

    public MotionId MotionOf(int number)
    {
        var owner = number >= 0 && number < _origins.Count ? _origins[number]?.Owner : null;
        return owner is { } entity && _document.Registry.IsAlive(entity) ? new MotionId(_document.IdOf(entity)) : MotionId.Of(_world.Find(number)?.FallsWith ?? number);
    }

    public ImmutableArray<int> CopiesAround(int number)
    {
        var copies = new List<int>();
        for (var at = _world.Find(number)?.In; at is { } copy; at = _world.Find(copy)?.In)
        {
            copies.Insert(0, copy);
        }

        return [.. copies];
    }

    public void Know(string prefab)
    {
        if (!_known.ContainsKey(prefab))
        {
            // Reading one that nobody has asked for yet, such as that of a brush, changes none of those that are there.
            var isCurrent = _document.Prefabs.Version == _prefabVersion;
            var content = (_prefabs ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IPrefabs)}, which no loaded module provides.")).Require(_document, prefab);
            _prefabVersion = isCurrent ? _document.Prefabs.Version : _prefabVersion;
            _known.Add(prefab, content);
            _world.Know(prefab, content);
        }
    }

    /// <summary>Finds out whether an object acts, or something in it, and what belongs to it then.</summary>
    /// <param name="source">The document that it is in.</param>
    /// <param name="entity">What it is there.</param>
    /// <param name="numbers">The numbers of the objects of that document.</param>
    /// <param name="name">With the copies in front.</param>
    /// <param name="owner">The object of the level.</param>
    /// <param name="copies">The copies around it.</param>
    /// <param name="links">What they are.</param>
    private void Act(LevelDocument source, Entity entity, Dictionary<Entity, int> numbers, string name, Entity? owner, ImmutableArray<int> copies, ImmutableArray<(LevelDocument, Entity)?> links)
    {
        var isActor = _isActor(source, entity);
        var isRepeat = source.Registry.Has<Repeat>(entity);
        if (isActor && (isRepeat ? !_wholes.ContainsKey((numbers, entity)) : !numbers.ContainsKey(entity)) && source.Registry.Has<GroupMarker>(entity) && !source.IsHidden(entity))
        {
            Gather(source, entity, numbers, copies);
        }
        else if (isActor && !numbers.ContainsKey(entity) && source.Registry.Has<HeightSurface>(entity) && !source.IsHidden(entity))
        {
            // Only so that somebody has the script. A ground is no thing that is moved or that another thing bumps into.
            var place = source.BoundsOf(entity)?.Center ?? Vector3.Zero;
            numbers.Add(entity, _world.Add(id => new WorldObject { Number = id, Name = source.NameOf(entity), Pose = new UprightPose(place, 0), Shape = new LevelBounds(Vector3.Zero, Vector3.Zero), ShapeTurn = Quaternion.Identity, In = copies.IsEmpty ? null : copies[^1] }));
            _origins.Add(null);
        }

        if (!(isRepeat && _wholes.TryGetValue((numbers, entity), out var number)) && !numbers.TryGetValue(entity, out number))
        {
            return;
        }

        if (isActor && (source != _document || _acts.Add(entity)))
        {
            _new.Add(new StageActor(number, name, source, entity, owner, copies, links));
        }

        if (source.Registry.Has<PrefabLink>(entity) && source.ContentOf(entity) is { } content && (HasActors(content) || (owner == null && MarkedLoose.Of(content).NeedsParts)))
        {
            Open(number, content, name, owner, copies.Add(number), links.Add((source, entity)));
        }
    }

    // Whether a script is on a repeat or on a group around it.
    private bool IsMovedWhole(Entity repeat)
    {
        var depth = 0;
        for (Entity? at = repeat; at is { } one && depth < 64; at = _document.GroupOf(one), depth++)
        {
            if (_isActor(_document, one))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Makes a group one object.</summary>
    private void Gather(LevelDocument source, Entity group, Dictionary<Entity, int> numbers, ImmutableArray<int> copies)
    {
        var parts = new List<int>();
        if (source.Registry.Has<Repeat>(group) && numbers.TryGetValue(group, out var others))
        {
            parts.Add(others);
        }

        Add(group);
        var bounds = parts.Aggregate((LevelBounds?)null, (box, part) => LevelBounds.Union(box, _world.Find(part)!.Bounds));
        if (bounds is not { } around)
        {
            return;
        }

        // It has no place of its own, so that is the middle of what is in it.
        var number = _world.Add(id => new WorldObject
        {
            Number = id, Name = source.NameOf(group), Pose = new UprightPose(around.Center, 0), Shape = new LevelBounds(around.Min - around.Center, around.Max - around.Center), ShapeTurn = Quaternion.Identity,
            In = copies.IsEmpty ? null : copies[^1]
        });
        if (source.Registry.Has<Repeat>(group))
        {
            _wholes.Add((numbers, group), number);
        }
        else
        {
            numbers.Add(group, number);
        }

        _origins.Add(null);
        _world.Bind(number, parts, false);

        void Add(Entity of)
        {
            foreach (var member in source.MembersOf(of))
            {
                if (source.Registry.Has<Repeat>(member))
                {
                    if (_isActor(source, member) && !_wholes.ContainsKey((numbers, member)))
                    {
                        Gather(source, member, numbers, copies);
                    }

                    if (_wholes.TryGetValue((numbers, member), out var whole))
                    {
                        parts.Add(whole);
                        continue;
                    }

                    if (numbers.TryGetValue(member, out var shown))
                    {
                        parts.Add(shown);
                    }

                    Add(member);
                }
                else if (numbers.TryGetValue(member, out var known))
                {
                    parts.Add(known);
                }
                else if (source.Registry.Has<GroupMarker>(member))
                {
                    // One that acts moves everything in it by itself.
                    if (_isActor(source, member))
                    {
                        Gather(source, member, numbers, copies);
                    }

                    if (numbers.TryGetValue(member, out var inner))
                    {
                        parts.Add(inner);
                    }
                    else
                    {
                        Add(member);
                    }
                }
            }
        }
    }

    private bool HasActors(PrefabContent content)
    {
        return _acting.GetValue(content, inside => new StrongBox<bool>(inside.Source is { } source && source.Objects().Any(entity => _isActor(source, entity) || (source.ContentOf(entity) is { Path.Length: > 0 } inner && HasActors(inner))))).Value;
    }

    /// <summary>Makes what is in a copy known one by one.</summary>
    private void Open(int copy, PrefabContent content, string name, Entity? owner, ImmutableArray<int> copies, ImmutableArray<(LevelDocument, Entity)?> links)
    {
        var place = _world.Find(copy)!.Place;
        var pieces = content.Pieces;
        Open(copy, content.Source!, pieces, place, name, owner, copies, links);
    }

    // The pieces are those of the outermost copy, in its size, in the order of the objects.
    private void Open(int copy, LevelDocument source, ImmutableArray<LevelPiece> pieces, Pose place, string name, Entity? owner, ImmutableArray<int> copies, ImmutableArray<(LevelDocument, Entity)?> links)
    {
        var (numbers, parts, at) = (new Dictionary<Entity, int>(), new List<int>(), 0);
        foreach (var entity in source.Objects())
        {
            var count = source.PiecesOf(entity, true).Count();
            ImmutableArray<LevelPiece> own = [.. pieces.Skip(at).Take(count).Where(piece => !piece.IsHidden)];
            at += count;
            if (own.IsEmpty)
            {
                continue;
            }

            // Several pieces are another copy, which is where its origin is. One is where the middle of it is.
            var isCopy = source.ContentOf(entity) != null;
            var origin = isCopy ? source.PoseOf(entity) : own[0].Pose;
            var local = BoundsOf([.. own.Select(piece => piece with { Pose = origin.ToLocal(piece.Pose) })]);
            var center = isCopy ? Vector3.Zero : local.Center;
            var back = origin.ToWorld(Pose.At(center));
            var world = place.ToWorld(back);
            var role = source.Registry.TryGet<EntityClass>(entity, out var given) ? given : World.ClassOf(source.ContentOf(entity)) ?? new EntityClass("", PropertyMap.Empty);
            var number = _world.Add(id => new WorldObject
            {
                Number = id, Name = source.NameOf(entity), In = copy, Pose = new UprightPose(world.Position, UprightPose.DirectionOf(world.Rotation)), Turn = world.Rotation,
                Shape = new LevelBounds(local.Min - center, local.Max - center), ShapeTurn = Quaternion.Identity, Material = MaterialOf(own[0]), Class = role.ClassName,
                Properties = role.Properties, Group = source.GroupOf(entity) is { } group ? source.NameOf(group) : "", Source = new ItemSource(source, entity)
            });
            _origins.Add(new Origin(owner, _world.Find(number)!, $"{name}/{source.NameOf(entity)}", [.. own.Select(piece => piece with { Pose = back.ToLocal(piece.Pose) })]) { InCopy = back });
            numbers.Add(entity, number);
            parts.Add(number);
        }

        _world.Bind(copy, parts, true);
        _inside[copy] = (source, numbers);
        foreach (var entity in source.Objects())
        {
            Act(source, entity, numbers, $"{name}/{source.NameOf(entity)}", owner, copies, links);
        }

        // A copy in the level has marks of its own, which say how it falls.
        if (owner == null)
        {
            Loosen(source, numbers);
        }
    }

    /// <summary>What is marked in a prefab is loose in a copy that was made from the moment it is there.</summary>
    private void Loosen(LevelDocument source, Dictionary<Entity, int> numbers)
    {
        var marks = new LooseMarks(source);
        var pieces = new List<(Entity Piece, List<int> Parts)>();
        foreach (var entity in source.Objects())
        {
            if (!numbers.TryGetValue(entity, out var number) || source.Registry.Has<GroupMarker>(entity))
            {
                continue;
            }

            var piece = marks.PieceOf(entity) ?? (source.ContentOf(entity) is { } inner && !_world.IsOpened(number) && MarkedLoose.Of(inner).IsWhole ? entity : null);
            if (piece is not { } with)
            {
                continue;
            }

            var known = pieces.FindIndex(one => one.Piece == with);
            if (known < 0)
            {
                pieces.Add((with, [number]));
            }
            else
            {
                pieces[known].Parts.Add(number);
            }
        }

        foreach (var (piece, parts) in pieces)
        {
            _world.Loosen([.. parts.SelectMany(_world.LeavesOf)], numbers.GetValueOrDefault(piece, parts[0]));
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // What others do
    // ---------------------------------------------------------------------------------------------------------

    public void Follow()
    {
        foreach (var number in _falling.Keys.ToList())
        {
            var thing = _things[number].Thing;
            if (_falling[number] != thing.Version)
            {
                _falling[number] = thing.Version;
                _world.Follow(number, thing.Pose, thing.Speed, thing.Turning, thing.IsAsleep);
                _world.Dirty.Remove(number);
            }
        }

        foreach (var part in _document.Motion.Parts)
        {
            if (part.Copy != null)
            {
                continue; // Scripts know a repeat as one thing, which is where it is in the level.
            }

            var with = -1;
            foreach (var entity in part.Objects)
            {
                if (_moving.TryGetValue(entity, out var own) && ReferenceEquals(own, part))
                {
                    break; // It was moved from here.
                }

                if (!_numbers.TryGetValue(entity, out var number))
                {
                    continue;
                }

                with = with < 0 ? number : with;
                if (_followed.TryAdd(entity, -1))
                {
                    if (part.IsLoose)
                    {
                        _fallsAtRest.Add(entity, with);
                        _world.Fall(number, with);
                    }
                    else
                    {
                        _world.Hold(number, "A joint moves it");
                    }
                }

                if (IsTaken(entity, number))
                {
                    continue; // A script has taken it out of what falls in the level.
                }

                // A loose one can be asleep in the same place where it was seen before.
                if (_followed[entity] != part.Version || (part.IsLoose && _world.Find(number) is { } known && known.IsAsleep != part.IsAsleep))
                {
                    _followed[entity] = part.Version;
                    var atRest = _origins[number]!.AtRest.Place;
                    var place = part.Motion.Moved(atRest);
                    if (part.IsLoose || part.IsFree)
                    {
                        // A script looks at it before a step is made, and then only these say how fast it goes.
                        _world.Follow(number, place, part.SpeedOf(place.Position).ToVector3(), part.Turning.ToVector3(), part.IsAsleep);
                    }
                    else
                    {
                        _world.Follow(number, place, part.SpeedAt(atRest.Position).ToVector3());
                    }

                    if (!_things.ContainsKey(number))
                    {
                        _world.Dirty.Remove(number);
                    }
                }
            }
        }
    }

    private void LookForGround()
    {
        _hasGround = false;
        foreach (var _ in _document.Registry.View<HeightSurface>())
        {
            _hasGround = true;
            break;
        }
    }

    private void NoteGround(WorldObject item)
    {
        if (!_hasGround && _above.Count == 0)
        {
            return;
        }

        var (isAbove, middle) = (false, item.Bounds.Center);
        foreach (var row in _document.Registry.View<HeightSurface>())
        {
            if (_document.Values.SurfaceOf(row.Entity)?.Under(middle) is { } under)
            {
                isAbove = under.Position.Y <= middle.Y;
                if (!isAbove)
                {
                    break;
                }
            }
        }

        if (isAbove)
        {
            _above.Add(item.Number);
        }
        else
        {
            _above.Remove(item.Number);
        }
    }

    // Whether the thing in place of an object of the level goes its own way, and is not only another look of it.
    private bool IsTaken(Entity entity, int number)
    {
        return _document.Motion.IsCovered(entity) && !IsOnlyLook(entity, _world.Find(number)?.FallsWith);
    }

    private bool IsOnlyLook(Entity entity, int? with)
    {
        return !_left.Contains(entity) && _followed.ContainsKey(entity) && (_fallsAtRest.TryGetValue(entity, out var atRest) ? with == atRest : with == null);
    }

    public IReadOnlyList<int> TouchedWith(int number)
    {
        var all = new SortedSet<int>(_world.FallingWith(number));
        foreach (var one in all.ToList())
        {
            all.UnionWith(_world.WholesAround(one));
        }

        return [.. all];
    }

    /// <summary>Makes the parts of a copy known, so that each can fall for itself.</summary>
    private void TakeApart(int number)
    {
        OpenMade();
        if (_world.IsOpened(number) || _origins[number] is not { } origin || _world.Find(number) is not { In: null } item)
        {
            return;
        }

        if (origin.Owner is not { } owner)
        {
            if (_known.TryGetValue(item.Prefab, out var made) && made.Source != null)
            {
                _split.Add(number);
                _document.Motion.Take(number);
                _things.Remove(number);
                _falling.Remove(number);
                Open(number, made, item.Name, null, [number], [null]);
            }
        }
        else if (_document.Registry.IsAlive(owner) && _document.ContentOf(owner) is { Source: not null } content)
        {
            Open(number, content, origin.AtRest.Name, owner, [number], [(_document, owner)]);
            _things.Remove(number);
            _falling.Remove(number);
            _looks.Remove(number);
            _document.Motion.Take(number);
        }

        if (_above.Contains(number))
        {
            _above.UnionWith(_world.LeavesOf(number));
        }

        // Something that flies goes on flying when it breaks.
        foreach (var leaf in item.FallsWith == null ? [] : _world.LeavesOf(number))
        {
            var place = _world.Find(leaf)!.Place;
            _world.Follow(leaf, place, (item.Speed + Double3.Cross(item.Turning, (Double3)place.Position - item.Pose.Position)).ToVector3(), item.Turning);
        }
    }

    public string? Update()
    {
        if (_document.ContentRevision == _revision)
        {
            return null;
        }

        _revision = _document.ContentRevision;
        _copied.Clear();
        if (_document.Prefabs.Version != _prefabVersion && _origins.Exists(origin => origin is { Name: not null }))
        {
            return "A prefab was changed.";
        }

        _prefabVersion = _document.Prefabs.Version;
        LookForGround();
        var seen = new HashSet<int>();
        foreach (var entry in LevelWriter.Read(_document, IsMovedWhole))
        {
            _document.Registry.TryGetEntity(entry.Id, out var entity);
            if (_document.IsHidden(entity))
            {
                continue;
            }

            var isKnown = _numbers.TryGetValue(entity, out var number);
            if (isKnown)
            {
                seen.Add(number);
                var before = _origins[number]!.AtRest;
                var now = entry.Shown with { Number = number };
                if (now == before)
                {
                    continue;
                }

                if (IsTouched(entity, number))
                {
                    return $"\"{before.Name}\" was changed, which a script has changed too.";
                }

                _world.TakeOver(number, now);
                _origins[number] = new Origin(entity, now, null, default);
                NoteGround(now);
                continue;
            }

            number = _world.Add(id => entry.Shown with { Number = id });
            _numbers.Add(entity, number);
            _origins.Add(new Origin(entity, _world.Find(number)!, null, default));
            NoteGround(_world.Find(number)!);
            _world.Dirty.Remove(number);
            seen.Add(number);
        }

        foreach (var (entity, number) in _numbers.Where(pair => _origins[pair.Value] != null && !seen.Contains(pair.Value)).ToList())
        {
            if (IsTouched(entity, number))
            {
                return $"\"{_origins[number]!.AtRest.Name}\" is gone, which a script has changed.";
            }

            _numbers.Remove(entity);
            _world.TakeOver(number, null);
        }

        foreach (var entity in _document.Objects())
        {
            if (!_acts.Contains(entity) && _isActor(_document, entity))
            {
                Act(_document, entity, _numbers, _document.NameOf(entity), entity, [], []);
            }
        }

        return null;
    }

    private bool IsTouched(Entity entity, int number)
    {
        return _things.ContainsKey(number) || _split.Contains(number) || _moving.ContainsKey(entity) || _document.Motion.IsCovered(entity);
    }

    // ---------------------------------------------------------------------------------------------------------
    // What is seen
    // ---------------------------------------------------------------------------------------------------------

    public void Show()
    {
        if (_looks.Count > 0)
        {
            Follow(); // What only looks different goes where the object in the level goes.
        }

        if (_world.Dirty.Count == 0 && _world.Pushes.Count == 0)
        {
            return;
        }

        OpenMade();
        var motion = _document.Motion;
        foreach (var number in _world.Dirty.Order())
        {
            Show(motion, number, _world.Find(number), _origins[number]);
        }

        _world.Dirty.Clear();
        foreach (var (block, push) in _world.Pushes)
        {
            Push(motion, block, push);
        }

        _world.Pushes.Clear();
    }

    private void Push(LevelMotion motion, int block, WorldPush push)
    {
        var pushed = new HashSet<MotionId>();
        foreach (var leaf in _world.LeavesOf(block))
        {
            MotionId? who = _things.TryGetValue(leaf, out var known) && known.Thing is { IsLoose: true, FallsWith: { } with } ? MotionId.Of(with)
                : leaf < _origins.Count && _origins[leaf]?.Owner is { } owner && motion.PartOf(owner) is { IsLoose: true } part ? new MotionId(part.Id) : null;
            if (who is { } one && pushed.Add(one))
            {
                motion.Add(new Push(one, push.Speed, push.Turning));
            }
        }
    }

    /// <summary>What is in the copies that were made is known one by one, when something in them acts.</summary>
    private void OpenMade()
    {
        var wishes = new List<(int Number, WorldLoose Wish)>();
        while (_origins.Count < _world.Objects.Count)
        {
            var number = _origins.Count;
            var item = _world.Find(number);
            var wish = _world.TakeWish(number);
            if (item is not { Prefab.Length: > 0 } || !_known.TryGetValue(item.Prefab, out var content))
            {
                _origins.Add(null);
                if (wish is { } own && item != null)
                {
                    _world.Loosen(number, own);
                }

                continue;
            }

            _origins.Add(new Origin(null, item, item.Name, content.Pieces));
            var marks = MarkedLoose.Of(content);
            wish ??= marks.IsWhole ? new WorldLoose(true) : null;
            if (wish is { } wanted)
            {
                wishes.Add((number, wanted));
            }

            if (HasActors(content) || (wish == null && marks.NeedsParts))
            {
                _split.Add(number);
                _made.Enqueue((number, content));
            }
        }

        // Its parts get the numbers after all that were made together with it.
        while (_made.TryDequeue(out var made))
        {
            Open(made.Number, made.Content, _world.Find(made.Number)!.Name, null, [made.Number], [null]);
        }

        foreach (var (number, wish) in wishes)
        {
            _world.Loosen(number, wish);
        }
    }

    private void Show(LevelMotion motion, int number, WorldObject? item, Origin? origin)
    {
        if (item is { Parts: var changed } && !ReferenceEquals(changed, ItemParts.None) && item.In == null && (origin?.Owner ?? (_pointedAt.TryGetValue(number, out var pointed) ? pointed : null)) is { } owned)
        {
            foreach (var (type, value) in changed.All)
            {
                motion.Put(owned, type, value);
            }
        }

        if (item is { IsOnlyPointedAt: true })
        {
            return;
        }

        if (_split.Contains(number) || (origin == null && item is { Shape.Size: var size } && (size.X <= 0 || item.MadeBy == null)))
        {
            return; // Its parts are there instead, or it is a group.
        }

        if (origin is { Owner: { } owner, Pieces.IsDefault: false } && !IsInMade(origin.AtRest))
        {
            Split(motion, owner, number);
            if (_split.Contains(number))
            {
                return;
            }
        }

        var isInLevel = origin is { Owner: not null, Pieces.IsDefault: true };
        if (item is null or { IsHidden: true })
        {
            motion.Take(number);
            _things.Remove(number);
            _falling.Remove(number);
            _looks.Remove(number);
            if (isInLevel)
            {
                motion.Cover(origin!.Owner!.Value);
            }

            return;
        }

        if (_things.TryGetValue(number, out var known) && LooksLike(item, known.Shown))
        {
            if (!known.Thing.IsLoose)
            {
                NoteGround(item);
                known.Thing.MoveTo(item.Place);
            }

            return;
        }

        if (isInLevel && known.Thing == null && LooksLike(item, origin!.AtRest with { FallsWith = _fallsAtRest.TryGetValue(origin.Owner!.Value, out var atRest) ? atRest : null }))
        {
            if (_followed.ContainsKey(origin.Owner!.Value))
            {
                return; // Something else moves it.
            }

            NoteGround(item);
            Move(motion, origin.Owner!.Value, origin.AtRest, item);
            return;
        }

        if (isInLevel)
        {
            motion.Cover(origin!.Owner!.Value);
        }

        Put(motion, item, origin);
    }

    private void Put(LevelMotion motion, WorldObject item, Origin? origin)
    {
        var number = item.Number;
        if (item.FallsWith == null || (origin?.Owner == null && !_things.ContainsKey(number) && !_above.Contains(number)))
        {
            NoteGround(item);
        }

        var thing = new StageThing(number, origin?.Owner, origin?.Name ?? item.Name, PiecesFor(item, origin)) { FallsWith = item.FallsWith, StoodAbove = _above.Contains(number), IsOnlyLook = origin?.Owner is { } owner && IsOnlyLook(owner, item.FallsWith) }
            .Fall(item.Place, item.Speed, item.Turning, item.IsAsleep);
        if (thing is { Owner: { } left, IsOnlyLook: false })
        {
            _left.Add(left);
        }

        _things[number] = (thing, item);
        motion.Put(thing);
        if (thing.IsLoose)
        {
            _falling[number] = thing.Version;
        }
        else
        {
            _falling.Remove(number);
        }

        if (thing.IsOnlyLook)
        {
            _looks.Add(number);
        }
        else
        {
            _looks.Remove(number);
        }
    }

    private bool IsInMade(WorldObject item)
    {
        var at = item;
        while (at.In is { } copy)
        {
            at = _world.Find(copy) ?? Nothing;
        }

        return at.MadeBy != null;
    }

    /// <summary>A copy of the level is drawn part by part from now on.</summary>
    private void Split(LevelMotion motion, Entity owner, int part)
    {
        if (motion.IsCovered(owner))
        {
            return;
        }

        motion.Cover(owner);
        for (var number = 0; number < _origins.Count; number++)
        {
            if (_origins[number] is { Pieces.IsDefault: false } origin && origin.Owner == owner && _world.Find(number) is { } item)
            {
                if (_world.IsOpened(number))
                {
                    _split.Add(number);
                    continue;
                }

                Put(motion, item, origin);
            }
        }
    }

    public IReadOnlyList<MovingPart> Move(int number)
    {
        var parts = new List<MovingPart>();
        var numbers = _world.PartsOf(number) is { } members && !_world.IsOpened(number) ? members : [number];
        foreach (var one in numbers)
        {
            if (one < _origins.Count && _origins[one] is { Owner: { } entity, Pieces.IsDefault: true } && !MovesOtherwise(entity) && !_moving.ContainsKey(entity))
            {
                var part = new MovingPart(_document.IdOf(entity), Only(entity)) { GoesEvenly = true };
                _moving.Add(entity, part);
                parts.Add(part);
            }
            else if (one != number)
            {
                parts.AddRange(Move(one));
            }
        }

        return parts;
    }

    private bool MovesOtherwise(Entity entity)
    {
        for (Entity? at = entity; at is { } one; at = _document.GroupOf(one))
        {
            if (_document.Registry.Has<Loose>(one))
            {
                return true;
            }

            var id = _document.IdOf(one);
            foreach (var row in _document.Registry.View<Joint>())
            {
                if (row.Item1.Part == id)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void Move(LevelMotion motion, Entity entity, WorldObject atRest, WorldObject item)
    {
        if (!_moving.TryGetValue(entity, out var part))
        {
            _moving.Add(entity, part = new MovingPart(_document.IdOf(entity), Only(entity)) { GoesEvenly = true });
            motion.Add(part);
        }

        var turn = Quaternion.Normalize(item.Turn * Quaternion.Conjugate(atRest.Turn));
        var move = new RigidMotion(turn.X, turn.Y, turn.Z, turn.W, Double3.Zero);
        part.Move(move with { Shift = (Double3)item.Pose.Position - move.Moved((Double3)atRest.Pose.Position) });
    }

    // An array, because the level keeps it. The type that [entity] makes would be one of this module, and hold it in memory after a swap.
    private static IReadOnlyList<Entity> Only(Entity entity)
    {
        return new[] { entity };
    }

    private static bool LooksLike(WorldObject item, WorldObject other)
    {
        return item.Material == other.Material && item.Class == other.Class && item.FallsWith == other.FallsWith && item.IsHidden == other.IsHidden && item.OwnSize == other.OwnSize && item.Properties.Equals(other.Properties);
    }

    private ImmutableArray<LevelPiece> PiecesFor(WorldObject item, Origin? origin)
    {
        ImmutableArray<LevelPiece> pieces;
        if (origin is { Pieces: { IsDefault: false } own })
        {
            pieces = own;
        }
        else if (origin is { Owner: { } entity } && _document.Registry.IsAlive(entity))
        {
            var back = origin.AtRest.Place;
            pieces = [.. _document.PiecesOf(entity, origin.AtRest.IsHidden).Select(piece => piece with { Pose = back.ToLocal(piece.Pose) })];
        }
        else
        {
            var size = item.Shape.Size;
            var place = Pose.At(new Vector3(0, size.Y / -2, 0));
            pieces = [new LevelPiece(StableId.None, item.Name, null, place, place) { Box = new PieceBox(size, item.Material) }];
        }

        if (item.OwnSize is { } wanted && origin is { AtRest.Size: var before })
        {
            var factor = new Vector3(By(wanted.X, before.X), By(wanted.Y, before.Y), By(wanted.Z, before.Z));
            pieces = [.. pieces.Select(piece => piece.Stretched(factor))];
        }

        // What a copy as a whole is made of cannot be said, so only one piece gets another material.
        if (pieces.Length == 1)
        {
            var piece = pieces[0];
            if (item.Material != (origin?.AtRest.Material ?? item.Material) && !piece.IsPoint)
            {
                piece = piece with { Solid = piece.Solid!.WithFaces(face => face with { Material = item.Material }) };
            }

            pieces = [piece with { Role = item.Class.Length > 0 ? new EntityClass(item.Class, item.Properties) : null }];
        }

        return pieces;
    }

    private static float By(float now, float before)
    {
        return before > 0 ? now / before : 1;
    }

    private static string MaterialOf(LevelPiece piece)
    {
        return piece.Box is { } box ? box.Material : piece.Solid is { Faces.Length: > 0 } solid ? solid.Faces[0].Material : "";
    }

    private static LevelBounds BoundsOf(ImmutableArray<LevelPiece> pieces)
    {
        return pieces.Where(piece => !piece.IsHidden).Aggregate((LevelBounds?)null, (box, piece) => LevelBounds.Union(box, piece.Bounds())) ?? default;
    }

    /// <param name="Owner">The object of the level that it is or belongs to. Null for what a script has made.</param>
    /// <param name="AtRest">How it was at the beginning.</param>
    /// <param name="Name">For a part of a copy, with the copies in front.</param>
    /// <param name="Pieces">For a copy that was made, and for a part of a copy: what it consists of, relative to its place.</param>
    private sealed record Origin(Entity? Owner, WorldObject AtRest, string? Name, ImmutableArray<LevelPiece> Pieces)
    {
        /// <summary>For a part of a copy: where it is at rest, seen from the copy.</summary>
        public Pose InCopy
        {
            get;
            init;
        } = Pose.Identity;
    }
}
