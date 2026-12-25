//
// MakePrefab.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Turns objects into a prefab.</summary>
public sealed record MakePrefabRequest
{
    [Description("Names or ids of objects or groups; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("The new prefab: \"door\" makes prefabs/door.prefab. A path with a folder also works.")]
    public required string Prefab
    {
        get;
        init;
    }

    [Description("The name of the copy that takes the place of the objects. When left out, that of the object or group, or one made from the prefab's name.")]
    public string? Name
    {
        get;
        init;
    }

    [Description("The point of the prefab that is put where a copy is placed, in metres in this level. The middle of the underside when left out.")]
    public Vector3? Origin
    {
        get;
        init;
    }
}

public sealed class MakePrefab(ILevelDocuments documents, IPrefabs prefabs) : LevelOperation<MakePrefabRequest>
{
    public override string Name => "make_prefab";

    public override string Description =>
        "Saves objects as a prefab, a file of its own, and puts a linked copy of it in their place. Place more with place_copy. Undo brings the objects back and leaves the file.";

    public override bool ReachesOutside => true;

    protected override void Execute(MakePrefabRequest request, IEditContext context)
    {
        if (string.IsNullOrWhiteSpace(request.Prefab))
        {
            throw new LevelEditException("invalid_name", "The name of the prefab is empty.", "For example \"door\".");
        }

        // The file has only a part of the level in it, but it is the same question.
        var document = context.Document;
        document.Sharing?.RequireSave();
        var path = LevelFiles.PrefabPathFor(request.Prefab);
        var found = context.FindAll(request.Objects);
        if (found.FirstOrDefault(entity => document.KindOf(entity) == LevelObjectKind.Layer) is { IsNull: false } layer)
        {
            throw new LevelEditException("not_groupable", $"{document.NameOf(layer)} is a layer and cannot be in a prefab.", "Name the objects on it.");
        }

        var inside = found.SelectMany(document.AllMembersOf).ToHashSet();
        var chosen = found.Where(entity => !inside.Contains(entity)).ToList();
        context.RefusePieces(chosen);
        // A copy is one thing already, so it needs no group around its parts. Only the group knows when they fall as one piece.
        var group = chosen is [var only] && document.KindOf(only) == LevelObjectKind.Group ? only : (Entity?)null;
        var isPiece = group is { } whole && HoldsTogether(document, whole);
        var all = chosen.SelectMany(entity => document.AllMembersOf(entity).Prepend(entity)).Where(entity => isPiece || entity != group).ToList();
        if (all.Find(entity => document.KindOf(entity) == LevelObjectKind.Surface) is { IsNull: false } surface)
        {
            throw new LevelEditException("not_groupable", $"{document.NameOf(surface)} is a surface and cannot be in a prefab, because its grid belongs to this level.", "Leave it out.");
        }

        var bounds = all.Aggregate((LevelBounds?)null, (box, entity) => LevelBounds.Union(box, document.BoundsOf(entity)))
                     ?? throw new LevelEditException("empty_group", $"There is nothing in {string.Join(", ", request.Objects)}.");
        var origin = request.Origin ?? bounds.Center with { Y = bounds.Min.Y };

        var prefab = Copied(document, all, group, origin);
        if (path == document.Path)
        {
            throw new LevelEditException("prefab_cycle", $"\"{path}\" would contain itself.", "Use another name.");
        }

        prefabs.CheckUsable(prefab, path);

        // Asked again after the edit, but then the file would be there already.
        if (document.Sharing is { } sharing
            && sharing.HoldOver(document, chosen.Concat(inside).Select(document.IdOf), hold => hold.Session == context.Session) is { } hold)
        {
            throw sharing.Held(document, hold);
        }

        var (outer, on) = (chosen.Select(document.GroupOf).Distinct().ToList(), chosen.Select(document.LayerOf).Distinct().ToList());
        var name = chosen.Count == 1 ? document.NameOf(chosen[0]) : null;
        var isLoose = chosen.TrueForAll(document.Registry.Has<Loose>);
        foreach (var entity in chosen)
        {
            context.Delete(entity);
        }

        var copy = context.Create(request.Name ?? name, LevelFiles.PrefabNameOf(path));
        context.Set(copy, Pose.At(origin));
        context.Set(copy, new PrefabLink(path));
        if (isLoose)
        {
            context.Set(copy, new Loose()); // A copy is one thing, so it cannot fall apart.
        }

        if (outer is [{ } around])
        {
            context.Set(copy, new GroupMember(document.IdOf(around)));
        }

        if (on is [{ } common])
        {
            context.Set(copy, new OnLayer(document.IdOf(common)));
        }

        // Last, because taking back this edit does not take back a file.
        Save(prefab, path);
        prefabs.Update(document);
        if (document.Sharing is { IsActive: true })
        {
            context.Warn($"\"{path}\" is only in your project. Everybody else in this level sees a block in its place until they have the file too.");
        }
    }

    // Whether a loose group has several members that fall because of its mark, and together.
    private static bool HoldsTogether(LevelDocument document, Entity group)
    {
        return document.Registry.TryGet<Loose>(group, out var mark) && !mark.Apart && document.MembersOf(group).Count(member => document.MarkFor(member, mark) != null) > 1;
    }

    private void Save(LevelDocument prefab, string path)
    {
        try
        {
            documents.Save(prefab, path);
        }
        catch (LevelEditException exception) when (exception.Code == "file_exists")
        {
            throw new LevelEditException(exception.Code, exception.Message,
                $"Use another name. To place a copy of it use place_copy; to change it, open \"{path}\".");
        }
    }

    private LevelDocument Copied(LevelDocument document, List<Entity> objects, Entity? group, Vector3 origin)
    {
        var prefab = documents.Create();
        var ids = objects.Select(document.IdOf).ToHashSet();
        var names = objects.ToDictionary(entity => entity, document.NameOf);
        if (group is { } around)
        {
            // door.frame in the group door is frame in the prefab, because in a copy it is door-1/frame.
            var prefix = document.NameOf(around) + ".";
            var shorter = names.ToDictionary(pair => pair.Key,
                pair => pair.Value.StartsWith(prefix, StringComparison.Ordinal) && pair.Value.Length > prefix.Length ? pair.Value[prefix.Length..] : pair.Value);
            names = shorter.Values.Distinct().Count() == shorter.Count ? shorter : names;
        }

        foreach (var entity in objects)
        {
            var id = document.IdOf(entity);
            prefab.Registry.Create(id);
            foreach (var component in document.Registry.GetComponents(entity))
            {
                if (Changed(entity, component.Value) is { } value)
                {
                    prefab.Registry.Apply(Change.ComponentAdded(id, component.TypeName, value));
                }
            }
        }

        // When the group is not in the file, the mark would be lost with it.
        if (group is { } loose && !objects.Contains(loose) && document.Registry.TryGet<Loose>(loose, out var mark))
        {
            foreach (var entity in objects.Where(entity => document.GroupOf(entity) == loose))
            {
                if (document.MarkFor(entity, mark) is { } own && prefab.Registry.TryGetEntity(document.IdOf(entity), out var member))
                {
                    prefab.Registry.Set(member, own);
                }
            }
        }

        KeepWhatIsOutside();
        foreach (var material in objects.Select(entity => document.TryGetSolid(entity, out var solid) ? solid : null).OfType<Solid>()
                     .SelectMany(solid => solid.Faces).Select(face => face.Material).Distinct().Order(StringComparer.Ordinal))
        {
            if (document.ColorSetFor(material) is { } color)
            {
                // The id of the one here, so that doing this again after an undo writes the same file.
                var look = document.MaterialEntry(material) is { } entry ? prefab.Registry.Create(document.IdOf(entry)) : prefab.Registry.Create();
                prefab.Registry.Set(look, new MaterialLook(material, color.ToString()));
            }
        }

        return prefab;

        // In the prefab the rest of the level is not there, so it is the same as if that had been deleted.
        void KeepWhatIsOutside()
        {
            foreach (var entity in objects)
            {
                if (document.Registry.TryGet<GrownOn>(entity, out var on) && on.Things.Any(id => !ids.Contains(id) && document.Registry.TryGetEntity(id, out _))
                    && prefab.Registry.TryGetEntity(document.IdOf(entity), out var copy))
                {
                    document.Registry.TryGet<GrownOnGone>(entity, out var gone);
                    prefab.Registry.Set(copy, new GrownOnGone([.. gone.Things.Where(one => !document.Registry.TryGetEntity(one.Id, out _)),
                        .. on.Things.Where(id => !ids.Contains(id)).Select(id => document.Registry.TryGetEntity(id, out var below) ? document.Growths.Keep(entity, id, document.NameOf(below)) : null)
                            .OfType<GoneThing>()]));
                }
            }
        }

        object? Changed(Entity entity, object component)
        {
            return component switch
            {
                OnLayer => null,
                GroupMember member => ids.Contains(member.Group) ? member : null,
                ObjectName => new ObjectName(names[entity]),
                Pose pose => At(pose),
                SolidShape shape => new SolidShape(shape.Solid.KeepTextures(document.PoseOf(entity), At(document.PoseOf(entity)))),
                _ => component
            };
        }

        Pose At(Pose pose)
        {
            return pose with { Position = pose.Position - origin };
        }
    }
}
