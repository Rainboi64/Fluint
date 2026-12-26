//
// LevelDocument.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Measuring;

namespace Fluint.Layer.Levels;

/// <summary>
///     One open level: its objects and the sessions of everybody who is editing it.
/// </summary>
/// <remarks>
///     <para>
///         <b>Data, not a service.</b> A document holds everything that must survive when the modules that work on
///         it are replaced while the program runs: objects, undo history, selections. It is a plain class in
///         <c>Fluint.Layer</c>, and nothing in it refers to a type or method of a module. Any number of documents
///         can be open. Get one from <see cref="ILevelDocuments" />.
///     </para>
///     <para>
///         <b>Reading and writing.</b> Read through the members here or directly from <see cref="Registry" />.
///         Change it only through <see cref="ILevelEditor" />. A direct write to the registry would be visible and
///         saved, but it would belong to nobody's undo history.
///     </para>
///     <para>Use it from one thread. For background work take <c>Registry.TakeSnapshot()</c>.</para>
/// </remarks>
public sealed class LevelDocument
{
    private readonly List<LevelSession> _sessions = [];

    static LevelDocument()
    {
        // So that names in files can be turned back into the component types of this assembly.
        ComponentTypes.RegisterAssembly(typeof(LevelDocument).Assembly);
    }

    /// <param name="peerId">See <see cref="Ecs.Registry(ulong)" />. Leave it at 0 except in tests.</param>
    public LevelDocument(ulong peerId = 0)
    {
        Registry = new Registry(peerId);
        Growths = new LevelGrowths(this);
        Values = new LevelValues(this);
        Repeats = new LevelRepeats(this);

        // The registry belongs to this document alone, so both are collected together.
        Registry.ChangeEmitted += (in Change _) => Revision++;
    }

    /// <summary>The objects. Entities with components from <c>LevelComponents.cs</c>.</summary>
    public Registry Registry
    {
        get;
    }

    /// <summary>
    ///     The file this document was read from or last saved to, as a path in the project such as
    ///     <c>levels/house.level</c>, or null.
    /// </summary>
    public string? Path
    {
        get;
        set;
    }

    /// <summary>
    ///     Whether this is a prefab and not a level. The ending of the file says so. A new document has none yet, so whoever
    ///     starts one as a prefab sets this; saving it under a name then puts it where prefabs are.
    /// </summary>
    public bool IsPrefab
    {
        get => Path != null ? LevelFiles.IsPrefab(Path) : field;
        set;
    }

    /// <summary>
    ///     What was in that file then, as a short text. <see cref="ILevelDocuments" /> compares it, so that a save does not
    ///     replace what another program wrote since.
    /// </summary>
    public string? FileFingerprint
    {
        get;
        set;
    }

    /// <summary>Goes up with every change. Compare it with a remembered value to know whether to redraw.</summary>
    public long Revision
    {
        get;
        private set;
    }

    /// <summary>
    ///     What the copies in this level contain, as last read from the files of their prefabs. It is not part of the level:
    ///     never saved, never undone. <see cref="IPrefabs.Update" /> keeps it up to date.
    /// </summary>
    public LevelPrefabs Prefabs
    {
        get;
    } = new();

    /// <summary>What the living objects in this level have grown into. Like <see cref="Prefabs" />, it is not part of the level.</summary>
    public LevelGrowths Growths
    {
        get;
    }

    /// <summary>What the repeats in this level show. Like <see cref="Prefabs" />, it is not part of the level.</summary>
    public LevelRepeats Repeats
    {
        get;
    }

    /// <summary>The values that scripts share in this level, and what they are now.</summary>
    public LevelValues Values
    {
        get;
    }

    /// <summary>
    ///     Goes up with every change, and also when a prefab changed that is used here or something has grown. Whoever draws compares this;
    ///     <see cref="Revision" /> is about the level itself.
    /// </summary>
    public long ContentRevision => Revision + Prefabs.Version + Growths.Version;

    /// <summary>
    ///     Where everything is that moves while the level runs. Not part of the level either, and also not of <see cref="ContentRevision" />, because
    ///     it changes all the time and only where things are.
    /// </summary>
    public LevelMotion Motion
    {
        get;
    } = new();

    /// <summary>The <see cref="Revision" /> that is in the project file.</summary>
    public long SavedRevision
    {
        get;
        set;
    }

    public bool IsModified => Revision != SavedRevision;

    /// <summary>
    ///     Who else is here from other programs and what they may do, or null while the level is not shared. Set by the
    ///     multiplayer module.
    /// </summary>
    public LevelSharing? Sharing
    {
        get;
        set;
    }

    /// <summary>Whether this was made by <see cref="Copy" />. <see cref="ILevelEditor" /> then refuses operations that also change something outside of the level.</summary>
    public bool IsCopy
    {
        get;
        internal init;
    }

    /// <summary>
    ///     The level as it is now, once more: to try something out, or to read it on another thread while this one goes on. Nothing leads back
    ///     from it. It has no users and is not shared, its machines are at rest, and it is not in the list of open levels.
    /// </summary>
    /// <remarks>
    ///     What copies of prefabs contain and what has grown is not read or grown again, both levels show the same objects.
    ///     An object has the same id in both; what is made in one of them has an id that the other does not know.
    /// </remarks>
    public LevelDocument Copy()
    {
        var copying = new LevelCopying(this);
        copying.Continue(TimeSpan.MaxValue);
        return copying.Finish();
    }

    /// <summary>A <see cref="Copy" /> for something that takes long: another thread may read it while the level goes on changing.</summary>
    public LevelDocument CopyToRead()
    {
        BePreparedToBeRead();
        return Copy();
    }

    /// <summary>A <see cref="CopyToRead" /> in slices, for whoever is not in a hurry and must not make a picture late, however large the level is.</summary>
    public LevelCopying BeginCopyToRead()
    {
        BePreparedToBeRead();
        return new LevelCopying(this);
    }

    // Both levels have the same contents, which are put together when somebody asks for the first time.
    private void BePreparedToBeRead()
    {
        foreach (var content in Prefabs.Contents.Values)
        {
            _ = content.Pieces;
            _ = content.Problems;
        }
    }

    /// <summary>Everybody who is editing in this program.</summary>
    public IReadOnlyList<LevelSession> Sessions => _sessions;

    /// <summary>Adds a user: a person, a console or an agent, with their own selection, grid and undo history.</summary>
    public LevelSession OpenSession(string user, LevelUserKind kind = LevelUserKind.Person)
    {
        var session = new LevelSession(this, user, kind);
        _sessions.Add(session);
        return session;
    }

    /// <summary>Forgets a user's session and its undo history. What they changed stays.</summary>
    public bool CloseSession(LevelSession session)
    {
        return _sessions.Remove(session);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Every object, oldest first (objects made in one sitting are in creation order).</summary>
    public IReadOnlyList<Entity> Objects()
    {
        return Everything().Where(entity => !IsSetting(entity)).ToList();
    }

    /// <summary>Whether this is saved with the level but no object in it: the colour of a material, a shared value with its grid and its cells, or the air.</summary>
    public bool IsSetting(Entity entity)
    {
        return Registry.Has<MaterialLook>(entity) || Registry.Has<SharedCells>(entity) || Registry.Has<SharedValue>(entity) || Registry.Has<SharedGrid>(entity) || Registry.Has<Air>(entity);
    }

    /// <summary>The objects and what else is saved with the level, see <see cref="IsSetting" />.</summary>
    public IReadOnlyList<Entity> Everything()
    {
        var objects = new List<(StableId Id, Entity Entity)>();
        foreach (var entity in Registry.Entities)
        {
            var id = Registry.GetStableId(entity);
            if (!id.IsNone)
            {
                objects.Add((id, entity));
            }
        }

        objects.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        return objects.ConvertAll(static pair => pair.Entity);
    }

    public StableId IdOf(Entity entity)
    {
        return Registry.GetStableId(entity);
    }

    /// <summary>The object's name, or its id when it has none.</summary>
    public string NameOf(Entity entity)
    {
        return Registry.TryGet<ObjectName>(entity, out var name) ? name.Value
            : Registry.TryGet<MaterialLook>(entity, out var look) ? $"material {look.Material}"
            : Registry.TryGet<SharedValue>(entity, out var value) ? $"value {value.Name}"
            : Registry.TryGet<SharedGrid>(entity, out var grid) ? $"grid {grid.Name}"
            : Registry.TryGet<SharedCells>(entity, out var cells) ? $"cells of {cells.Value}"
            : Registry.Has<Air>(entity) ? "air"
            : IdOf(entity).ToString();
    }

    /// <summary>Whether it takes up no room in the level: a joint, a guide or a dimension. No box is drawn around it, and no game gets it.</summary>
    public bool IsHelper(Entity entity)
    {
        return Registry.Has<Joint>(entity) || Registry.Has<Guide>(entity) || Registry.Has<Dimension>(entity);
    }

    public LevelObjectKind KindOf(Entity entity)
    {
        return Registry.Has<ByHand>(entity) ? LevelObjectKind.Piece
            : Registry.Has<Grown>(entity) ? LevelObjectKind.Living
            : Registry.Has<PrefabLink>(entity) ? LevelObjectKind.Copy
            : Registry.Has<SolidShape>(entity) ? LevelObjectKind.Solid
            : Registry.Has<HeightSurface>(entity) ? LevelObjectKind.Surface // Also when it has a class, like a block.
            : Registry.Has<GroupMarker>(entity) ? Registry.Has<Repeat>(entity) ? LevelObjectKind.Repeat : LevelObjectKind.Group
            : Registry.Has<LayerMarker>(entity) ? LevelObjectKind.Layer
            : Registry.Has<Joint>(entity) ? LevelObjectKind.Joint
            : Registry.Has<Guide>(entity) ? LevelObjectKind.Guide
            : Registry.Has<Dimension>(entity) ? LevelObjectKind.Dimension
            : Registry.Has<EntityClass>(entity) ? LevelObjectKind.Entity
            : Registry.Has<MaterialLook>(entity) ? LevelObjectKind.Material
            : IsSetting(entity) ? LevelObjectKind.Value
            : LevelObjectKind.Other;
    }

    /// <summary>The entity that says what air the level has, or null when it has none.</summary>
    public Entity? AirEntry()
    {
        var newest = default(Entity?);
        foreach (var row in Registry.View<Air>())
        {
            // Two users can have made one at the same moment.
            newest = newest is not { } known || IdOf(row.Entity).CompareTo(IdOf(known)) > 0 ? row.Entity : known;
        }

        return newest;
    }

    /// <summary>The air as it is now: while the level plays, a script can have changed it.</summary>
    public Air? AirNow => AirEntry() is { } entry && TryGetNow<Air>(entry, out var air) ? air : null;

    /// <summary>A component as it is now: while the level plays, a script can have changed it. When it does not play, it is the one in the level.</summary>
    public bool TryGetNow<T>(Entity entity, out T part) where T : struct
    {
        if (Motion.IsChanged(entity, typeof(T), out var changed))
        {
            part = changed is T own ? own : default;
            return changed != null;
        }

        return Registry.TryGet(entity, out part);
    }

    /// <summary>The air of the level, or null when it has none.</summary>
    public Air? Air => AirEntry() is { } entry && Registry.TryGet<Air>(entry, out var air) ? air : null;

    /// <summary>The entity that says how a material looks, or null when nobody has set that.</summary>
    public Entity? MaterialEntry(string material)
    {
        // The newest, should two users have set the same material at the same moment.
        return Everything().Where(entity => Registry.TryGet<MaterialLook>(entity, out var look) && look.Material == material)
            .Select(entity => (Entity?)entity).LastOrDefault();
    }

    /// <summary>The colour somebody set for a material, in this level or else in a prefab that is used in it, or null.</summary>
    public MaterialColor? ColorSetFor(string material)
    {
        return OwnColorOf(material) ?? Prefabs.ColorSetFor(material);
    }

    internal MaterialColor? OwnColorOf(string material)
    {
        return MaterialEntry(material) is { } entry && Registry.TryGet<MaterialLook>(entry, out var look)
                                                    && MaterialColor.TryParse(look.Color, out var color)
            ? color
            : null;
    }

    public Pose PoseOf(Entity entity)
    {
        return Registry.TryGet<Pose>(entity, out var pose) ? pose
            : Registry.Has<ByHand>(entity) && Growths.TryGetPiece(entity, out var thing, out var piece) ? Growths.PlaceOf(thing, piece)
            : Pose.Identity;
    }

    public bool TryGetSolid(Entity entity, out Solid solid)
    {
        var found = Registry.TryGet<SolidShape>(entity, out var shape);
        solid = shape.Solid;
        return found;
    }

    /// <summary>
    ///     What is in the prefab that this object is a copy of, in its size, what a living object has grown into, or what a repeat
    ///     shows beside the first. Null when it is none of them.
    /// </summary>
    public PrefabContent? ContentOf(Entity entity)
    {
        return Registry.Has<Grown>(entity) || Registry.Has<ByHand>(entity) ? Growths.ContentOf(entity)
            : Registry.TryGet<PrefabLink>(entity, out var link) ? Prefabs.ContentOf(IdOf(entity), link)
            : Registry.Has<GroupMarker>(entity) ? Repeats.Of(entity)?.Content : null;
    }

    /// <summary>
    ///     The solids and points an object consists of, in world space. A solid or an entity is one piece, a copy of a prefab
    ///     has all that is in the prefab, and groups and layers have none. Whoever draws, measures or exports asks this and
    ///     needs to know nothing about prefabs.
    /// </summary>
    /// <param name="entity">The object.</param>
    /// <param name="withHidden">Also what is hidden inside the prefab. Whether the object itself is hidden does not matter.</param>
    public IEnumerable<LevelPiece> PiecesOf(Entity entity, bool withHidden = false)
    {
        if (ContentOf(entity) is { } content)
        {
            var (name, pose) = (NameOf(entity), PoseOf(entity));
            return content.Pieces.Where(piece => withHidden || !piece.IsHidden).Select(piece => piece.In(name, pose));
        }

        var hasRole = Registry.TryGet<EntityClass>(entity, out var role);
        if (!TryGetSolid(entity, out var solid) && !hasRole)
        {
            return [];
        }

        var own = PoseOf(entity);
        return [new LevelPiece(IdOf(entity), NameOf(entity), solid, own, own) { Role = hasRole ? role : null }];
    }

    /// <summary>The copies whose prefab cannot be shown, or not all of it, and the living objects that could not grow, with the reason.</summary>
    public IReadOnlyList<(Entity Copy, string Problem)> PrefabProblems()
    {
        var found = new List<(Entity Copy, string Problem)>();
        foreach (var row in Registry.View<PrefabLink>())
        {
            var (entity, id) = (row.Entity, IdOf(row.Entity));
            found.AddRange(Prefabs.ContentOf(id, row.Item1).Problems.Select(problem => (entity, problem)));
        }

        foreach (var row in Registry.View<Grown>())
        {
            var entity = row.Entity;
            found.AddRange(Growths.ContentOf(entity)!.Problems.Select(problem => (entity, problem)));
        }

        foreach (var row in Registry.View<Repeat>())
        {
            var entity = row.Entity;
            if (Repeats.Of(entity)?.Problem is { } problem)
            {
                found.Add((entity, problem));
            }
        }

        return [.. found.OrderBy(item => IdOf(item.Copy))];
    }

    /// <summary>The objects with this name. Normally one; two users can create the same name at the same moment.</summary>
    public IReadOnlyList<Entity> FindByName(string name)
    {
        return Objects().Where(entity => Registry.TryGet<ObjectName>(entity, out var own) && own.Value == name).ToList();
    }

    /// <summary>The group the object is in, or null. A joint is in the part it moves, whatever that is.</summary>
    public Entity? GroupOf(Entity entity)
    {
        if (Registry.TryGet<Joint>(entity, out var joint))
        {
            return Registry.TryGetEntity(joint.Part, out var part) && part != entity ? part : null;
        }

        return Registry.TryGet<GroupMember>(entity, out var member)
               && Registry.TryGetEntity(member.Group, out var group) && group != entity
            ? group
            : null;
    }

    public Entity? LayerOf(Entity entity)
    {
        return Registry.TryGet<OnLayer>(entity, out var link) && Registry.TryGetEntity(link.Layer, out var layer)
            ? layer
            : null;
    }

    /// <summary>What is directly inside a group.</summary>
    public IReadOnlyList<Entity> MembersOf(Entity group)
    {
        return Objects().Where(entity => GroupOf(entity) == group).ToList();
    }

    /// <summary>Everything inside a group, also through groups in the group. Does not include the group.</summary>
    public IReadOnlyList<Entity> AllMembersOf(Entity group)
    {
        var byGroup = Objects().Where(entity => GroupOf(entity) != null).ToLookup(entity => GroupOf(entity)!.Value);
        var found = new List<Entity>();
        var seen = new HashSet<Entity> { group };
        var waiting = new Queue<Entity>();
        waiting.Enqueue(group);
        while (waiting.TryDequeue(out var current))
        {
            foreach (var member in byGroup[current])
            {
                if (seen.Add(member)) // Two users can put two groups into each other; do not run in circles.
                {
                    found.Add(member);
                    waiting.Enqueue(member);
                }
            }
        }

        return found;
    }

    /// <summary>Whether the object, a group around it or its layer is hidden.</summary>
    public bool IsHidden(Entity entity)
    {
        var seen = new HashSet<Entity>();
        for (Entity? current = entity; current is { } item && seen.Add(item); current = GroupOf(item))
        {
            if (Registry.Has<HiddenMarker>(item) || (LayerOf(item) is { } layer && Registry.Has<HiddenMarker>(layer)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     The box around the object in world space. A group's box is around its members, a repeat's around all of them, a copy's around what is in
    ///     the prefab, an entity's is a point,
    ///     and a layer or an empty group has none.
    /// </summary>
    public LevelBounds? BoundsOf(Entity entity)
    {
        if (Registry.Has<Grown>(entity) || Registry.Has<ByHand>(entity))
        {
            // Around what was changed by hand too, which can be far away from the rest.
            var own = PiecesOf(entity).Select(piece => piece.Bounds()).Aggregate((LevelBounds?)null, LevelBounds.Union);
            var all = Registry.Has<ByHand>(entity) ? own : MembersOf(entity).Select(BoundsOf).Aggregate(own, LevelBounds.Union);
            return all ?? (Registry.Has<Grown>(entity) ? new LevelBounds(PoseOf(entity).Position, PoseOf(entity).Position) : null);
        }

        if (Registry.Has<HeightSurface>(entity))
        {
            return Values.SurfaceOf(entity)?.Bounds;
        }

        if (!Registry.Has<PrefabLink>(entity) && TryGetSolid(entity, out var solid))
        {
            var pose = PoseOf(entity);
            return LevelBounds.Around(solid.Vertices.Select(vertex => pose.ToWorld(vertex.Position).ToVector3()));
        }

        if (Registry.Has<PrefabLink>(entity))
        {
            return PiecesOf(entity).Select(piece => piece.Bounds()).Aggregate((LevelBounds?)null, LevelBounds.Union)
                   ?? new LevelBounds(PoseOf(entity).Position, PoseOf(entity).Position);
        }

        if (Registry.Has<GroupMarker>(entity))
        {
            return AllMembersOf(entity).Where(member => !IsHelper(member)).Select(OwnBounds).Aggregate(Repeats.Of(entity)?.Bounds, LevelBounds.Union);
        }

        return Registry.TryGet<Pose>(entity, out var point)
            ? new LevelBounds(point.Position, point.Position)
            : null;
    }

    /// <summary>The box around the whole level, or null when it is empty.</summary>
    public LevelBounds? Bounds()
    {
        return Objects().Where(entity => !IsHelper(entity)).Select(OwnBounds).Aggregate((LevelBounds?)null, LevelBounds.Union);
    }

    // Without what is in a group, which is looked at by itself.
    private LevelBounds? OwnBounds(Entity entity)
    {
        return Registry.Has<GroupMarker>(entity) ? Repeats.Of(entity)?.Bounds : BoundsOf(entity);
    }
}
