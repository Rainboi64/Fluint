//
// LevelWriter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Flows.Engine;

/// <summary>What the level holds for one object of a flow.</summary>
/// <param name="Id">Which entity it is.</param>
/// <param name="Shown">What the flow thinks it looks like there.</param>
/// <param name="Pose">Its place, as it was last read or written.</param>
/// <param name="Solid">Its shape, or null.</param>
/// <param name="Class">Its class and properties, or null.</param>
internal sealed record LevelEntry(StableId Id, FlowObject Shown, Pose Pose, Solid? Solid, EntityClass? Class);

/// <summary>Brings what a flow has done into the level, object by object, through an edit of the level editor.</summary>
/// <remarks>
///     Before it touches an object it checks that nobody else did: what a person or an agent changed while the flow was playing
///     stays as they left it. Belongs to the main thread, like the level.
/// </remarks>
/// <param name="level">The level.</param>
/// <param name="start">What was in the level when the flow started, by number.</param>
/// <param name="group">The name of the group for new objects.</param>
/// <param name="isPreview">
///     Whether <see cref="Restore" /> comes later. Then objects that are gone are only hidden, because one that is deleted and
///     made again would be another one for everybody who refers to it.
/// </param>
internal sealed class LevelWriter(LevelDocument level, IReadOnlyList<LevelEntry> start, string group, bool isPreview)
{
    private readonly Dictionary<(Vector3Key Size, string Material), Solid> _boxes = [];
    private readonly Dictionary<int, LevelEntry> _entries = [];
    private readonly HashSet<int> _hidden = [];
    private StableId _group;

    /// <summary>The objects that somebody else has changed. They are left alone.</summary>
    public HashSet<int> Foreign
    {
        get;
    } = [];

    /// <summary>Reads all solids, entities and copies of prefabs in a level.</summary>
    public static List<LevelEntry> Read(LevelDocument level)
    {
        var entries = new List<LevelEntry>();
        foreach (var entity in level.Objects())
        {
            if (Read(level, entity, entries.Count) is { } entry)
            {
                entries.Add(entry);
            }
        }

        return entries;
    }

    /// <summary>Makes an object look like this. Null when it is gone.</summary>
    /// <returns>False when somebody in a shared level holds it, so that nobody else can change it now.</returns>
    public bool Write(IEditContext edit, int number, FlowObject? wanted)
    {
        if (Foreign.Contains(number))
        {
            return true;
        }

        var isKnown = _entries.TryGetValue(number, out var entry);
        entry ??= number < start.Count ? start[number] : null;
        if (entry == null)
        {
            if (wanted != null)
            {
                if (IsHeld(_group))
                {
                    return false;
                }

                _entries.Add(number, Create(edit, wanted));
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

    /// <summary>Takes back everything that was written.</summary>
    public void Restore(IEditContext edit)
    {
        var hasLeft = false;
        foreach (var (number, entry) in _entries.OrderBy(pair => pair.Key))
        {
            if (!level.Registry.TryGetEntity(entry.Id, out var entity))
            {
                continue;
            }

            var isHeld = IsHeld(entry.Id);
            if (isHeld || Foreign.Contains(number) || IsChanged(entity, entry))
            {
                Foreign.Add(number);
                hasLeft |= number >= start.Count;
                if (_hidden.Contains(number) && !isHeld)
                {
                    edit.Remove<HiddenMarker>(entity);
                }

                continue;
            }

            if (number >= start.Count)
            {
                edit.Delete(entity);
                continue;
            }

            var before = start[number];
            if (_hidden.Contains(number))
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

        // Deleting a group deletes what is in it, so it stays when there is something in it that somebody else has touched.
        if (!hasLeft && level.Registry.TryGetEntity(_group, out var members) && level.MembersOf(members).Count == 0 && !IsHeld(_group))
        {
            edit.Delete(members);
        }
    }

    private static LevelEntry? Read(LevelDocument level, Entity entity, int number)
    {
        var hasShape = level.TryGetSolid(entity, out var solid);
        var hasClass = level.Registry.TryGet<EntityClass>(entity, out var entityClass);
        if ((!hasShape && !hasClass && !level.Registry.Has<PrefabLink>(entity)) || !level.Registry.TryGet<Pose>(entity, out var pose) || level.BoundsOf(entity) is not { } bounds)
        {
            return null;
        }

        var center = bounds.Center;
        var direction = DirectionOf(pose.Rotation);
        var item = new FlowObject
        {
            Number = number, Name = level.NameOf(entity), Class = hasClass ? entityClass.ClassName : "",
            Properties = hasClass ? entityClass.Properties : PropertyMap.Empty,
            Material = hasShape && solid.Faces.Length > 0 ? solid.Faces[0].Material : "",
            Group = level.GroupOf(entity) is { } group ? level.NameOf(group) : "",
            Pose = new FlowPose(center, direction), Shape = new LevelBounds(bounds.Min - center, bounds.Max - center), ShapeDirection = direction
        };
        return new LevelEntry(level.IdOf(entity), item, pose, hasShape ? solid : null, hasClass ? entityClass : null);
    }

    /// <summary>Where the north side of an object looks, whatever other way it is tilted.</summary>
    private static float DirectionOf(Quaternion rotation)
    {
        var north = Pose.Rotate(rotation, new Double3(0, 0, -1));
        if (Math.Abs(north.X) < 1e-9 && Math.Abs(north.Z) < 1e-9)
        {
            return 0; // It looks straight up or down.
        }

        // Rounded, because a quarter turn should be 90 and not 89.99999.
        return (float)Math.Round(Math.Atan2(-north.X, -north.Z) * 180 / Math.PI, 3) + 0f;
    }

    private bool IsHeld(StableId id)
    {
        return level.Sharing?.HoldOver(level, [id], _ => false) != null;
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
        if (isPreview && number < start.Count)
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

    private LevelEntry Change(IEditContext edit, Entity entity, LevelEntry entry, FlowObject wanted)
    {
        var shown = entry.Shown;
        if (wanted.Pose != shown.Pose)
        {
            // The shape of an object need not be around its zero point, and a flow counts from the middle.
            var turn = (double)wanted.Pose.Direction - shown.Pose.Direction;
            var rotation = turn == 0 ? Quaternion.Identity : Pose.About(LevelAxis.Y, turn);
            Double3 middle = shown.Pose.Position;
            Double3 target = wanted.Pose.Position;
            var place = Pose.Rotate(rotation, (Double3)entry.Pose.Position - middle) + target;
            entry = entry with { Pose = new Pose(place.ToVector3(), turn == 0 ? entry.Pose.Rotation : Quaternion.Normalize(rotation * entry.Pose.Rotation)) };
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

    private LevelEntry Create(IEditContext edit, FlowObject wanted)
    {
        if (!level.Registry.TryGetEntity(_group, out _))
        {
            var made = edit.Create(edit.FreeName(group), group);
            edit.Set(made, new GroupMarker());
            _group = level.IdOf(made);
        }

        var entity = edit.Create(wanted.Name, wanted.Name);
        var pose = new Pose(wanted.Pose.Position, wanted.Pose.Direction == 0 ? Quaternion.Identity : Pose.About(LevelAxis.Y, wanted.Pose.Direction));
        edit.Set(entity, pose);
        edit.Set(entity, new GroupMember(_group));
        var size = wanted.Shape.Size;
        var solid = size.X > 0 ? BoxOf(size, wanted.Material) : null;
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
