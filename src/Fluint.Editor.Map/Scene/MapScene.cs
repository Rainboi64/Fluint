//
// MapScene.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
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
    private readonly ConditionalWeakTable<PrefabContent, SceneShape> _shapes = [];
    // Large things that are repeated are cut into triangles on another thread. Until then they look as they did.
    private readonly List<Task> _waiting = [];
    // What repeats show beside the first: one item for each place, all with the same shape.
    private readonly Dictionary<StableId, Repeated> _repeats = [];
    private Dictionary<StableId, MaterialLook> _looks = [];
    private LevelDocument? _document;
    private List<SceneObject> _ordered = [];
    private long _prefabs = -1;
    private long _revision = -1;

    /// <summary>Everything in the level, oldest first, including groups and layers.</summary>
    public IReadOnlyList<SceneObject> Objects => _ordered;

    /// <summary>Goes up whenever anything in the level changed.</summary>
    public int Version
    {
        get;
        private set;
    }

    /// <summary>
    ///     What the repeats of the level show beside the first, which is among the <see cref="Objects" />. Each has the <see cref="SceneObject.Id" /> of
    ///     its repeat, so a click on it selects that.
    /// </summary>
    public IReadOnlyList<SceneObject> Repeats
    {
        get;
        private set;
    } = [];

    /// <summary>Everything that can be drawn: <see cref="Objects" /> and <see cref="Repeats" />.</summary>
    public IEnumerable<SceneObject> Shown => Repeats.Count == 0 ? _ordered : _ordered.Concat(Repeats);

    /// <summary>What was made for a repeat.</summary>
    private sealed record Repeated(RepeatContent Content, Task<SceneShape> Shape, SceneObject[] Items);

    /// <summary>All ground of the level.</summary>
    public IReadOnlyList<SceneObject> Grounds
    {
        get;
        private set;
    } = [];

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
            _repeats.Clear();
            MaterialVersion++;
        }

        // The content of a prefab can change without a change in the level.
        if (document.ContentRevision == _revision && !_waiting.Exists(task => task.IsCompleted))
        {
            return false;
        }

        _waiting.Clear();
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

            if (document.IsSetting(entity))
            {
                continue;
            }

            _seen.Add(id);
            if (!_objects.TryGetValue(id, out var item) || item.Entity != entity)
            {
                _objects[id] = item = new SceneObject { Id = id, Entity = entity };
                membership = true;
            }

            var (classBefore, versionBefore) = (item.Class, item.Version);
            Show(item, document, document.PoseOf(entity));
            if (item.Class != classBefore && item.Version == versionBefore)
            {
                item.Version++; // It has another colour.
            }

            item.Name = document.NameOf(entity);
            item.Group = registry.TryGet<GroupMember>(entity, out var member) ? member.Group : StableId.None;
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

        Grounds = _ordered.FindAll(item => item.Ground != null);

        UpdateRepeats(document);
        return true;
    }

    /// <summary>Gives an object the shape and place it has in a level, which can also be another one than <see cref="Document" />.</summary>
    /// <param name="item">What is drawn.</param>
    /// <param name="document">The level its <see cref="SceneObject.Entity" /> is in.</param>
    /// <param name="pose">Where it is.</param>
    internal void Show(SceneObject item, LevelDocument document, Pose pose)
    {
        var (registry, entity) = (document.Registry, item.Entity);
        item.Class = registry.TryGet<EntityClass>(entity, out var role) ? role.ClassName : null;
        var form = item.Class == null ? null : FormOf(item.Class);
        item.IsUnseen = form?.IsUnseen == true;
        if (registry.TryGet<Ground>(entity, out var ground))
        {
            item.UpdateGround(ground, pose);
            return;
        }

        if (registry.Has<Repeat>(entity) && document.KindOf(entity) == LevelObjectKind.Repeat)
        {
            item.UpdateCopy(SceneShape.Nothing, pose, LevelObjectKind.Repeat); // What it shows has items of its own.
            return;
        }

        if (document.ContentOf(entity) is { } content)
        {
            // Not GetValue with a function: that would be a new object for everything in the level, also for what is no copy.
            if (!_shapes.TryGetValue(content, out var shape))
            {
                _shapes.Add(content, shape = SceneShape.Of(content, triangulator));
            }

            item.UpdateCopy(shape, pose, LevelObjectKind.Copy);
            return;
        }

        var solid = registry.TryGet<SolidShape>(entity, out var own) ? own.Solid : null;
        item.Update(document.KindOf(entity), solid, pose, triangulator, form?.HasDirection == true);
    }

    /// <summary>The others of a repeat in another document, such as one with a draft in it.</summary>
    internal IEnumerable<SceneObject> OthersOf(LevelDocument document, Entity repeat, int most, List<Task> waiting)
    {
        if (document.Repeats.Of(repeat) is not { Places.Length: > 0 } content)
        {
            yield break;
        }

        var shape = ShapeOf(content.Shape);
        if (!shape.IsCompleted)
        {
            waiting.Add(shape);
            yield break;
        }

        foreach (var place in content.Places.Take(most))
        {
            var item = new SceneObject { Id = document.IdOf(repeat), Entity = repeat };
            item.UpdateRepeated(shape.Result, place);
            yield return item;
        }
    }

    private void UpdateRepeats(LevelDocument document)
    {
        List<SceneObject>? all = null;
        foreach (var of in _ordered)
        {
            if (of.Kind != LevelObjectKind.Repeat || document.Repeats.Of(of.Entity) is not { Places.Length: > 0 } content)
            {
                continue;
            }

            var known = _repeats.GetValueOrDefault(of.Id);
            if (known == null || known.Content != content || !known.Shape.IsCompleted)
            {
                // With other numbers only the places are others.
                var shape = known != null && known.Content.Shape == content.Shape ? known.Shape : ShapeOf(content.Shape);
                var items = known?.Items ?? [];
                if (items.Length != content.Places.Length)
                {
                    var before = items;
                    items = new SceneObject[content.Places.Length];
                    for (var i = 0; i < items.Length; i++)
                    {
                        items[i] = i < before.Length ? before[i] : new SceneObject { Id = of.Id, Entity = of.Entity };
                    }
                }

                _repeats[of.Id] = known = new Repeated(content, shape, items);
            }

            if (!known.Shape.IsCompleted)
            {
                _waiting.Add(known.Shape);
            }

            all ??= [];
            for (var i = 0; i < known.Items.Length; i++)
            {
                var item = known.Items[i];
                item.UpdateRepeated(known.Shape.IsCompleted ? known.Shape.Result : item.Shape ?? SceneShape.Nothing, content.Places[i]);
                (item.Name, item.Group, item.Layer, item.Root) = (of.Name, of.Group, of.Layer, of.Root);
                if (item.IsHidden != of.IsHidden)
                {
                    item.IsHidden = of.IsHidden;
                    item.Version++;
                }

                all.Add(item);
            }
        }

        if (_repeats.Count > 0)
        {
            foreach (var gone in _repeats.Keys.Where(id => Find(id)?.Kind != LevelObjectKind.Repeat).ToList())
            {
                _repeats.Remove(gone);
            }
        }

        Repeats = all ?? (IReadOnlyList<SceneObject>)[];
    }

    // Boxes are quick. What has other shapes in it takes much longer.
    private static bool IsSlow(ImmutableArray<LevelPiece> pieces)
    {
        const int many = 200;
        return pieces.Length > many && pieces.Any(piece => piece.Box == null);
    }

    private Task<SceneShape> ShapeOf(ImmutableArray<LevelPiece> pieces)
    {
        LevelPiece[] seen = [.. pieces.Where(piece => !piece.IsHidden)];
        return IsSlow(pieces) ? Task.Run(() => SceneShape.Of(seen, triangulator)) : Task.FromResult(SceneShape.Of(seen, triangulator));
    }

    /// <summary>The box around objects; a group stands for what is in it.</summary>
    public LevelBounds? BoundsOf(IEnumerable<StableId> ids)
    {
        var wanted = ids.ToHashSet();
        if (wanted.Count == 0)
        {
            return null;
        }

        return Shown.Where(item => item.HasGeometry && IsIn(item, wanted))
            .Aggregate((LevelBounds?)null, (box, item) => LevelBounds.Union(box, item.Bounds));
    }

    /// <summary>The box around everything that is not hidden, or null when there is nothing.</summary>
    public LevelBounds? VisibleBounds()
    {
        return Shown.Where(item => item is { HasGeometry: true, IsHidden: false })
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
