//
// LevelWriter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Scripts.Playing;

/// <summary>What the level holds for one object of a run.</summary>
/// <param name="Id">Which entity it is.</param>
/// <param name="Shown">What the run thinks it looks like there.</param>
/// <param name="Pose">Its place, as it was last read or written.</param>
/// <param name="Solid">Its shape, or null.</param>
/// <param name="Class">Its class and properties, or null.</param>
internal sealed record LevelEntry(StableId Id, WorldObject Shown, Pose Pose, Solid? Solid, EntityClass? Class);

/// <summary>Brings what a run has done into the level, object by object, through an edit of the level editor.</summary>
/// <remarks>
///     Before it touches an object it checks that nobody else did: what a person or an agent changed while it was playing
///     stays as they left it. Belongs to the main thread, like the level.
/// </remarks>
/// <param name="level">The level.</param>
/// <param name="start">What was in the level when the run started, by number.</param>
/// <param name="group">The name of the group for new objects.</param>
/// <param name="isPreview">
///     Whether <see cref="Restore" /> comes later. Then objects that are gone are only hidden, because one that is deleted and
///     made again would be another one for everybody who refers to it.
/// </param>
internal sealed class LevelWriter(LevelDocument level, IReadOnlyDictionary<int, LevelEntry> start, bool isPreview)
{
    private readonly Dictionary<(Vector3Key Size, string Material), Solid> _boxes = [];
    private readonly Dictionary<int, LevelEntry> _entries = [];
    private readonly HashSet<int> _hidden = [];
    private readonly Dictionary<string, StableId> _groups = new(StringComparer.Ordinal);

    /// <summary>The objects that somebody else has changed. They are left alone.</summary>
    public HashSet<int> Foreign
    {
        get;
    } = [];

    /// <summary>Reads all solids, entities and copies of prefabs in a level.</summary>
    /// <param name="level">The level.</param>
    /// <param name="isMoved">Which repeats are moved as a whole. The others that such a one shows are one object then. Those of all other repeats are not known, because one box around a ring would be in the way inside of it.</param>
    public static List<LevelEntry> Read(LevelDocument level, Func<Entity, bool>? isMoved = null)
    {
        var entries = new List<LevelEntry>();
        foreach (var entity in level.Objects())
        {
            if (Read(level, entity, entries.Count, isMoved) is { } entry)
            {
                entries.Add(entry);
            }
        }

        return entries;
    }

    /// <summary>How an object is now, as far as this has written it. Null when it is gone or was never written.</summary>
    public LevelEntry? EntryOf(int number)
    {
        return _entries.GetValueOrDefault(number);
    }

    /// <summary>Which object is which number, for what this has made.</summary>
    public IEnumerable<KeyValuePair<int, LevelEntry>> Entries => _entries;

    /// <summary>Whether an object is not any more as it was when this looked at it last.</summary>
    public bool IsChangedByOthers(int number)
    {
        return !_hidden.Contains(number) && (_entries.GetValueOrDefault(number) ?? start.GetValueOrDefault(number)) is { } entry && level.Registry.TryGetEntity(entry.Id, out var entity) && IsChanged(entity, entry);
    }

    /// <summary>Somebody else decides about it from now on.</summary>
    public void Forget(int number)
    {
        _entries.Remove(number);
        _hidden.Remove(number);
        Foreign.Remove(number);
    }

    /// <summary>Makes an object look like this. Null when it is gone.</summary>
    /// <param name="edit">Where to write.</param>
    /// <param name="number">Which object.</param>
    /// <param name="wanted">How it should be.</param>
    /// <param name="group">For a new one: the name of the group it comes into.</param>
    /// <returns>False when somebody in a shared level holds it, so that nobody else can change it now.</returns>
    public bool Write(IEditContext edit, int number, WorldObject? wanted, string group)
    {
        if (Foreign.Contains(number))
        {
            return true;
        }

        var isKnown = _entries.TryGetValue(number, out var entry);
        entry ??= start.GetValueOrDefault(number);
        if (entry == null)
        {
            if (wanted != null)
            {
                if (IsHeld(_groups.GetValueOrDefault(group)))
                {
                    return false;
                }

                _entries.Add(number, Create(edit, wanted, group));
            }

            return true;
        }

        if (!level.Registry.TryGetEntity(entry.Id, out var entity))
        {
            if (!isKnown || wanted != null)
            {
                Foreign.Add(number);
            }

            return true;
        }

        if (IsHeld(entry.Id))
        {
            return false;
        }

        if (IsChanged(entity, entry))
        {
            Foreign.Add(number);
        }
        else if (wanted == null)
        {
            Remove(edit, number, entity, entry);
        }
        else
        {
            _entries[number] = Change(edit, entity, entry, wanted);
        }

        return true;
    }

    /// <summary>Takes back what was written.</summary>
    /// <param name="edit">Where to write.</param>
    /// <param name="numbers">Which objects, or null for all of them.</param>
    public void Restore(IEditContext edit, IReadOnlyCollection<int>? numbers = null)
    {
        foreach (var (number, entry) in (numbers == null ? _entries : _entries.Where(pair => numbers.Contains(pair.Key))).OrderBy(pair => pair.Key).ToList())
        {
            if (!level.Registry.TryGetEntity(entry.Id, out var entity))
            {
                continue;
            }

            var isHeld = IsHeld(entry.Id);
            if (isHeld || Foreign.Contains(number) || IsChanged(entity, entry))
            {
                Foreign.Add(number);
                if (_hidden.Contains(number) && !isHeld)
                {
                    edit.Remove<HiddenMarker>(entity);
                }

                continue;
            }

            _entries.Remove(number);
            if (!start.TryGetValue(number, out var before))
            {
                edit.Delete(entity);
                continue;
            }

            if (_hidden.Remove(number))
            {
                edit.Remove<HiddenMarker>(entity);
            }

            if (before.Pose != entry.Pose)
            {
                edit.Set(entity, before.Pose);
            }

            if (before.Solid is { } solid && !ReferenceEquals(solid, entry.Solid))
            {
                edit.Set(entity, new SolidShape(solid));
            }

            if (before.Class is not { } owner)
            {
                edit.Remove<EntityClass>(entity);
            }
            else if (before.Class != entry.Class)
            {
                edit.Set(entity, owner);
            }
        }

        // Deleting a group deletes what is in it, so it stays when there is something in it.
        foreach (var (name, id) in _groups.ToList())
        {
            if (level.Registry.TryGetEntity(id, out var members) && level.MembersOf(members).Count == 0 && !IsHeld(id))
            {
                edit.Delete(members);
                _groups.Remove(name);
            }
        }
    }

    /// <summary>What a level holds for one object, or null when that is nothing in space.</summary>
    public static LevelEntry? ReadOne(LevelDocument level, Entity entity)
    {
        return Read(level, entity, 0);
    }

    private static LevelEntry? Read(LevelDocument level, Entity entity, int number, Func<Entity, bool>? isMoved = null)
    {
        var hasShape = level.TryGetSolid(entity, out var solid);
        var hasClass = level.Registry.TryGet<EntityClass>(entity, out var entityClass);
        var repeated = isMoved != null && level.Registry.Has<Repeat>(entity) && isMoved(entity) ? level.Repeats.Of(entity) : null;
        if ((!hasShape && !hasClass && repeated == null && !level.Registry.Has<PrefabLink>(entity)) || !level.Registry.TryGet<Pose>(entity, out var pose) || (repeated != null ? repeated.Bounds : level.BoundsOf(entity)) is not { } bounds)
        {
            return null;
        }

        // A copy of a prefab is where its origin is, and everything else where the middle of it is.
        var center = level.Registry.Has<PrefabLink>(entity) ? pose.Position : bounds.Center;
        var direction = UprightPose.DirectionOf(pose.Rotation);
        EntityClass? role = hasClass ? entityClass : World.ClassOf(level.ContentOf(entity));
        var item = new WorldObject
        {
            Number = number, Name = level.NameOf(entity), Class = role?.ClassName ?? "",
            Properties = role?.Properties ?? PropertyMap.Empty,
            Material = hasShape && solid.Faces.Length > 0 ? solid.Faces[0].Material : "",
            Group = level.GroupOf(entity) is { } group ? level.NameOf(group) : "",
            Pose = new UprightPose(center, direction), Shape = new LevelBounds(bounds.Min - center, bounds.Max - center), ShapeDirection = direction, Turn = pose.Rotation, Source = new ItemSource(level, entity)
        };
        return new LevelEntry(level.IdOf(entity), item, pose, hasShape ? solid : null, hasClass ? entityClass : null);
    }

    private bool IsHeld(StableId id)
    {
        return !id.IsNone && level.Sharing?.HoldOver(level, [id], _ => false) != null;
    }

    private bool IsChanged(Entity entity, LevelEntry entry)
    {
        var registry = level.Registry;
        return registry.TryGet<Pose>(entity, out var pose) is false || pose != entry.Pose
                                                                    || registry.TryGet<SolidShape>(entity, out var shape) != (entry.Solid != null)
                                                                    || (entry.Solid != null && !ReferenceEquals(shape.Solid, entry.Solid) && !shape.Solid.Equals(entry.Solid))
                                                                    || (registry.TryGet<EntityClass>(entity, out var owner) ? owner : null) != entry.Class;
    }

    private void Remove(IEditContext edit, int number, Entity entity, LevelEntry entry)
    {
        if (isPreview && start.ContainsKey(number))
        {
            _entries[number] = entry;
            if (!level.Registry.Has<HiddenMarker>(entity) && _hidden.Add(number))
            {
                edit.Set(entity, new HiddenMarker());
            }

            return;
        }

        edit.Delete(entity);
        _entries.Remove(number);
    }

    private LevelEntry Change(IEditContext edit, Entity entity, LevelEntry entry, WorldObject wanted)
    {
        var shown = entry.Shown;
        if (wanted.Pose != shown.Pose || wanted.Place != shown.Place)
        {
            // The shape of an object need not be around its zero point, and a run counts from the middle.
            var turn = (double)wanted.Pose.Direction - shown.Pose.Direction;
            var isTilted = wanted.ShapeTurn != null;
            var rotation = isTilted ? wanted.Turn * Quaternion.Conjugate(shown.Turn) : turn == 0 ? Quaternion.Identity : Pose.About(LevelAxis.Y, turn);
            Double3 middle = shown.Pose.Position;
            Double3 target = wanted.Pose.Position;
            var place = Pose.Rotate(rotation, (Double3)entry.Pose.Position - middle) + target;
            entry = entry with { Pose = new Pose(place.ToVector3(), turn == 0 && !isTilted ? entry.Pose.Rotation : Quaternion.Normalize(rotation * entry.Pose.Rotation)) };
            edit.Set(entity, entry.Pose);
        }

        if (wanted.Material != shown.Material && entry.Solid is { } solid)
        {
            entry = entry with { Solid = solid.WithFaces(face => face with { Material = wanted.Material }) };
            edit.Set(entity, new SolidShape(entry.Solid));
        }

        if (wanted.Class != shown.Class || !wanted.Properties.Equals(shown.Properties))
        {
            entry = entry with { Class = new EntityClass(wanted.Class, wanted.Properties) };
            edit.Set(entity, entry.Class.Value);
        }

        return entry with { Shown = wanted };
    }

    private LevelEntry Create(IEditContext edit, WorldObject wanted, string group)
    {
        if (!_groups.TryGetValue(group, out var members) || !level.Registry.TryGetEntity(members, out _))
        {
            var made = edit.Create(edit.FreeName(group), group);
            edit.Set(made, new GroupMarker());
            _groups[group] = members = level.IdOf(made);
        }

        var entity = edit.Create(wanted.Name, wanted.Name);
        var pose = wanted.Place;
        if (wanted.Prefab.Length > 0)
        {
            edit.Set(entity, new PrefabLink(wanted.Prefab, Vector3.One));
        }

        edit.Set(entity, pose);
        edit.Set(entity, new GroupMember(members));
        var size = wanted.Shape.Size;
        var solid = size.X > 0 && wanted.Prefab.Length == 0 ? BoxOf(size, wanted.Material) : null;
        if (solid != null)
        {
            edit.Set(entity, new SolidShape(solid));
        }

        EntityClass? owner = wanted.Class.Length > 0 ? new EntityClass(wanted.Class, wanted.Properties) : null;
        if (owner is { } entityClass)
        {
            edit.Set(entity, entityClass);
        }

        return new LevelEntry(level.IdOf(entity), wanted, pose, solid, owner);
    }

    // A solid never changes, so all blocks of the same size can share one.
    private Solid BoxOf(Vector3 size, string material)
    {
        var key = (new Vector3Key(size.X, size.Y, size.Z), material);
        if (_boxes.TryGetValue(key, out var solid))
        {
            return solid;
        }

        var builder = new SolidBuilder { Material = material };
        for (var corner = 0; corner < 8; corner++)
        {
            builder.AddVertex(size * 0.5f * new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
        }

        builder.AddFace(0, 1, 5, 4);
        builder.AddFace(2, 6, 7, 3);
        builder.AddFace(1, 3, 7, 5);
        builder.AddFace(0, 4, 6, 2);
        builder.AddFace(4, 5, 7, 6);
        builder.AddFace(0, 2, 3, 1);
        solid = builder.Build();
        _boxes.Add(key, solid);
        return solid;
    }

    // Vector3 treats nearly equal sizes as equal, which a key must not.
    private readonly record struct Vector3Key(float X, float Y, float Z);
}
