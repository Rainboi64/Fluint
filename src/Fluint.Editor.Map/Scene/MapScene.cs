//
// MapScene.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Scene;

/// <summary>
///     A copy of the level that is quick to draw and to hit with the mouse, kept up to date by comparing.
/// </summary>
/// <remarks>
///     Nobody has to tell it about changes. Once per frame it compares the document's revision with the last one it saw,
///     and when that went up, each object with its own copy. So it does not matter who edited, the person or an agent,
///     and there is no event subscription that could keep a replaced module alive.
/// </remarks>
public sealed class MapScene(ISolidTriangulator triangulator)
{
    private readonly Dictionary<StableId, SceneObject> _objects = [];
    private readonly HashSet<StableId> _seen = [];
    // Calculated once for all copies. Forgotten together with the content, so nobody has to clean up.
    private readonly ConditionalWeakTable<PrefabContent, Task<SceneShape>> _shapes = [];
    // Large things that grow are cut into triangles on another thread. Until then they look as they did.
    private readonly List<Task> _waiting = [];
    // What the machines of the level move while they run, and where it is at rest.
    private readonly List<Follower> _moving = [];
    // The blocks among them. Two that look the same share a shape, however many machines there are.
    private Dictionary<(Solid? Solid, Pose Images), SceneShape> _movingShapes = [];
    private Dictionary<StableId, MaterialLook> _looks = [];
    private LevelDocument? _document;
    private List<SceneObject> _ordered = [];
    private long _prefabs = -1;
    private long _revision = -1;
    private long _parts = -1;
    private long _motion = -1;

    /// <summary>Everything in the level, oldest first, including groups and layers.</summary>
    public IReadOnlyList<SceneObject> Objects => _ordered;

    /// <summary>Goes up whenever anything in the level changed.</summary>
    public int Version
    {
        get;
        private set;
    }

    /// <summary>Goes up when a machine has moved some of <see cref="Moving" /> and nothing else happened.</summary>
    public int Motions
    {
        get;
        private set;
    }

    /// <summary>Goes up whenever something is somewhere else or looks different, for whatever reason.</summary>
    public int Changes => Version + Motions;

    /// <summary>The objects that machines move while they run.</summary>
    /// <summary>An object that is moved by a run, and which movement it was shown with last.</summary>
    private sealed record Follower(SceneObject Item, MovingPart Part, Pose AtRest)
    {
        public long Version;
    }

    public IEnumerable<SceneObject> Moving => _moving.Select(one => one.Item);

    /// <summary>Says whether a material is drawn with an image. Set by whoever draws; without it, nothing is.</summary>
    public Func<string, bool>? HasImage
    {
        get;
        set;
    }

    /// <summary>What a class of entities has, see <see cref="MapController.FormOf" />.</summary>
    internal Func<string, EntityForm?> FormOf
    {
        get;
        init;
    } = _ => null;

    /// <summary>The level this is a copy of, or null before the first <see cref="Update" />.</summary>
    public LevelDocument? Document => _document;

    /// <summary>Whether something is still prepared in the background and looks as it did before.</summary>
    public bool IsWaiting => _waiting.Count > 0;

    /// <summary>Goes up when somebody set the colour of a material, and with another level.</summary>
    public int MaterialVersion
    {
        get;
        private set;
    }

    /// <summary>The files of materials changed, so everything may have another colour.</summary>
    public void NoticeMaterials()
    {
        MaterialVersion++;
        if (_moving.Count > 0)
        {
            (_movingShapes, _revision) = ([], -1); // One with an image is another shape.
        }
    }

    public SceneObject? Find(StableId id)
    {
        return _objects.GetValueOrDefault(id);
    }

    /// <summary>Brings the copy up to date. Cheap when nothing happened.</summary>
    /// <returns>Whether anything changed.</returns>
    public bool Update(LevelDocument document)
    {
        if (!ReferenceEquals(document, _document))
        {
            _objects.Clear();
            _ordered = [];
            _document = document;
            _revision = -1;
            _looks = [];
            _movingShapes = [];
            MaterialVersion++;
        }

        // The content of a prefab can change without a change in the level.
        var motion = document.Motion;
        if (document.ContentRevision == _revision && motion.PartsVersion == _parts && !_waiting.Exists(task => task.IsCompleted))
        {
            return Follow(motion);
        }

        _waiting.Clear();
        _moving.Clear();
        _movingShapes = motion.State == MotionState.Stopped ? [] : _movingShapes;
        (_parts, _motion) = (motion.PartsVersion, motion.Version);
        _revision = document.ContentRevision;
        if (document.Prefabs.Version != _prefabs)
        {
            _prefabs = document.Prefabs.Version;
            MaterialVersion++; // Prefabs bring the colours of their materials along.
        }

        Version++;
        _seen.Clear();
        var registry = document.Registry;
        var membership = false;
        var looks = new Dictionary<StableId, MaterialLook>();
        foreach (var entity in registry.Entities)
        {
            var id = registry.GetStableId(entity);
            if (id.IsNone)
            {
                continue;
            }

            // Saved with the level, but not an object in it.
            if (registry.TryGet<MaterialLook>(entity, out var look))
            {
                looks.Add(id, look);
                continue;
            }

            _seen.Add(id);
            if (!_objects.TryGetValue(id, out var item) || item.Entity != entity)
            {
                _objects[id] = item = new SceneObject { Id = id, Entity = entity };
                membership = true;
            }

            var (classBefore, versionBefore) = (item.Class, item.Version);
            var (pose, part) = (document.PoseOf(entity), motion.PartOf(entity));
            if (part != null)
            {
                _moving.Add(new Follower(item, part, pose) { Version = part.Version });
            }

            Show(item, document, part, pose, _waiting);
            if (item.Class != classBefore && item.Version == versionBefore)
            {
                item.Version++; // It has another colour.
            }

            item.Name = document.NameOf(entity);
            item.Piece = registry.TryGet<ByHand>(entity, out var by) ? by.Piece : default;
            item.Group = registry.TryGet<GroupMember>(entity, out var member) ? member.Group : registry.TryGet<Joint>(entity, out var joint) ? joint.Part : StableId.None;
            item.Layer = registry.TryGet<OnLayer>(entity, out var layer) ? layer.Layer : StableId.None;
            item.IsMarkedHidden = registry.Has<HiddenMarker>(entity);
        }

        if (looks.Count != _looks.Count || looks.Except(_looks).Any())
        {
            _looks = looks;
            MaterialVersion++;
        }

        if (_seen.Count != _objects.Count)
        {
            foreach (var id in _objects.Keys.Where(id => !_seen.Contains(id)).ToList())
            {
                _objects.Remove(id);
            }

            membership = true;
        }

        if (membership)
        {
            _ordered = [.. _objects.Values.OrderBy(item => item.Id)];
        }

        foreach (var item in _ordered)
        {
            Inherit(item);
        }

        return true;
    }

    /// <summary>Gives an object the shape and place it has in a level, which can also be another one than <see cref="Document" />.</summary>
    /// <param name="item">What is drawn.</param>
    /// <param name="document">The level its <see cref="SceneObject.Entity" /> is in.</param>
    /// <param name="part">What moves it, or null.</param>
    /// <param name="pose">Where it is at rest.</param>
    /// <param name="waiting">Gets the work that has to be done before it looks as it should.</param>
    internal void Show(SceneObject item, LevelDocument document, MovingPart? part, Pose pose, List<Task> waiting)
    {
        var (registry, entity) = (document.Registry, item.Entity);
        var now = part?.Motion.Moved(pose) ?? pose;
        item.Class = registry.TryGet<EntityClass>(entity, out var role) ? role.ClassName : null;
        var form = item.Class == null ? null : FormOf(item.Class);
        item.IsUnseen = form?.IsUnseen == true;
        if (document.ContentOf(entity) is { } content)
        {
            var kind = document.KindOf(entity);
            var shape = _shapes.GetValue(content, inside => ShapeOf(inside, kind));
            if (!shape.IsCompleted)
            {
                waiting.Add(shape);
            }

            item.UpdateCopy(shape.IsCompleted ? shape.Result : null, now, kind);
            return;
        }

        var solid = registry.TryGet<SolidShape>(entity, out var own) ? own.Solid : null;
        if (part != null)
        {
            item.UpdateMoving(ShapeOf(solid, pose), solid, now, document.KindOf(entity));
        }
        else
        {
            item.Update(document.KindOf(entity), solid, pose, triangulator, form?.HasDirection == true);
        }
    }

    private bool Follow(LevelMotion motion)
    {
        if (motion.Version == _motion)
        {
            return false;
        }

        _motion = motion.Version;
        Motions++;
        foreach (var follower in _moving)
        {
            // Of thousands of loose things most lie still.
            if (follower.Version != follower.Part.Version)
            {
                follower.Version = follower.Part.Version;
                follower.Item.MoveTo(follower.Part.Motion.Moved(follower.AtRest));
            }
        }

        return true;
    }

    // An image lies on a block as it does where the block is at rest, so that nothing jumps when the machine starts.
    private SceneShape ShapeOf(Solid? solid, Pose atRest)
    {
        var images = solid != null && HasImage != null && solid.Faces.Select(face => face.Material).Distinct().Any(HasImage) ? atRest : Pose.Identity;
        if (!_movingShapes.TryGetValue((solid, images), out var shape))
        {
            var role = solid == null ? new EntityClass("", PropertyMap.Empty) : (EntityClass?)null;
            _movingShapes.Add((solid, images), shape = SceneShape.Of([new LevelPiece(StableId.None, "", solid, Pose.Identity, images) { Role = role }], triangulator));
        }

        return shape;
    }

    private Task<SceneShape> ShapeOf(PrefabContent content, LevelObjectKind kind)
    {
        // Boxes are quick. What has other shapes in it takes much longer.
        const int many = 200;
        return kind is LevelObjectKind.Living or LevelObjectKind.Piece && content.Pieces.Length > many && content.Pieces.Any(piece => piece.Box == null) ? Task.Run(() => SceneShape.Of(content, triangulator)) : Task.FromResult(SceneShape.Of(content, triangulator));
    }

    /// <summary>The box around objects; a group stands for what is in it.</summary>
    public LevelBounds? BoundsOf(IEnumerable<StableId> ids)
    {
        var wanted = ids.ToHashSet();
        if (wanted.Count == 0)
        {
            return null;
        }

        return _ordered.Where(item => item.HasGeometry && IsIn(item, wanted))
            .Aggregate((LevelBounds?)null, (box, item) => LevelBounds.Union(box, item.Bounds));
    }

    /// <summary>The box around everything that is not hidden, or null when there is nothing.</summary>
    public LevelBounds? VisibleBounds()
    {
        return _ordered.Where(item => item is { HasGeometry: true, IsHidden: false })
            .Aggregate((LevelBounds?)null, (box, item) => LevelBounds.Union(box, item.Bounds));
    }

    /// <summary>Whether the object is one of these or in a group or layer that is.</summary>
    public bool IsIn(SceneObject item, HashSet<StableId> ids)
    {
        return OwnerOf(item, ids) != null;
    }

    /// <summary>Which of these an object belongs to: itself, its layer or a group around it. Null for none.</summary>
    public StableId? OwnerOf(SceneObject item, HashSet<StableId> ids)
    {
        if (ids.Contains(item.Id))
        {
            return item.Id;
        }

        if (!item.Layer.IsNone && ids.Contains(item.Layer))
        {
            return item.Layer;
        }

        var current = item;
        for (var depth = 0; depth < 64 && !current.Group.IsNone; depth++)
        {
            if (ids.Contains(current.Group))
            {
                return current.Group;
            }

            if (Find(current.Group) is not { } group)
            {
                return null;
            }

            current = group;
        }

        return null;
    }

    // What an object takes over from the groups and layers around it. The limit is for two users who put two groups
    // into each other at the same time.
    private void Inherit(SceneObject item)
    {
        var hidden = false;
        var current = item;
        for (var depth = 0; depth < 64; depth++)
        {
            hidden |= current.IsMarkedHidden || (!current.Layer.IsNone && Find(current.Layer) is { IsMarkedHidden: true });
            if (current.Group.IsNone || Find(current.Group) is not { } group || group == item)
            {
                break;
            }

            current = group;
        }

        item.Root = current.Id;
        if (hidden != item.IsHidden)
        {
            item.IsHidden = hidden;
            item.Version++;
        }
    }
}
