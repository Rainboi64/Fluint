//
// ScriptEdits.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Operations;

/// <summary>What the operations share.</summary>
internal static class ScriptEdits
{
    public static ILevelScripts Need(ILevelScripts? scripts)
    {
        return scripts ?? throw new LevelEditException("not_loaded", $"This needs {nameof(ILevelScripts)}, which no loaded module provides.");
    }

    public static void CheckKind(LevelDocument document, Entity entity)
    {
        switch (document.KindOf(entity))
        {
            case LevelObjectKind.Piece:
                throw LevelPrefabs.RefuseInside(document, entity);
            case LevelObjectKind.Solid or LevelObjectKind.Entity or LevelObjectKind.Group or LevelObjectKind.Repeat or LevelObjectKind.Copy or LevelObjectKind.Living or LevelObjectKind.Surface:
                return;
            default:
                throw new LevelEditException("no_place", $"{document.NameOf(entity)} is nowhere in the level, so it can have no script.", "Name a block, an entity, a group, a copy, a surface or something living.");
        }
    }

    /// <summary>The place of a script in the list of an object.</summary>
    public static int Find(LevelDocument document, Entity entity, string path, int? number)
    {
        document.Registry.TryGet<ObjectScripts>(entity, out var scripts);
        var places = Enumerable.Range(0, scripts.Items.Length).Where(i => scripts.Items[i].Path == path).ToList();
        var name = document.NameOf(entity);
        if (places.Count == 0)
        {
            throw new LevelEditException("no_script", $"{name} does not have the script {path}.",
                scripts.Items.IsEmpty ? "It has none. add_script gives it one." : $"It has {string.Join(", ", scripts.Items.Select(script => script.Path).Distinct())}.");
        }

        if (number == null && places.Count > 1)
        {
            throw new LevelEditException("which_script", $"{name} has {path} {places.Count} times.", $"Say which one with number, from 1 to {places.Count}.");
        }

        return number is null or >= 1 && (number ?? 1) <= places.Count ? places[(number ?? 1) - 1]
            : throw new LevelEditException("no_script", $"{name} has {path} only {places.Count} times.", null);
    }

    /// <summary>Settings with the objects that they name kept by their ids, so that another name for one breaks nothing.</summary>
    /// <exception cref="LevelEditException">There is no such object.</exception>
    public static PropertyMap Pointed(IEditContext context, PropertyMap set, Func<string, bool> pointsAt)
    {
        return set.Where(setting => pointsAt(setting.Key)).ToList().Aggregate(set, (map, setting) =>
        {
            if (PointedItem.Read(setting.Value) is not { } item || (!item.Id.IsNone && context.Document.Registry.TryGetEntity(item.Id, out _)))
            {
                return map; // The check says what is wrong with it.
            }

            var entity = context.Find(item.Name);
            return map.With(setting.Key, new PointedItem(context.Document.IdOf(entity), context.Document.NameOf(entity)).Write());
        });
    }

    public static Func<string, bool> PointsIn(ILevelScripts scripts, string path)
    {
        return name => scripts.SettingsIn(path).Any(variable => variable.Name == name && variable.Type == ScriptTypes.Block.Name);
    }

    public static PropertyMap Change(PropertyMap before, PropertyMap set, IReadOnlyList<string> unset)
    {
        return set.Aggregate(unset.Aggregate(before, (map, name) => map.Without(name)), (map, setting) => map.With(setting.Key, setting.Value));
    }
}
