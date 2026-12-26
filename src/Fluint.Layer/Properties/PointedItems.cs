//
// PointedItems.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Layer.Properties;

/// <summary>Finds out in the open levels and prefabs what the boxes of a script point at, so that whoever draws a script can say what it is and has.</summary>
/// <remarks>While a level plays, the play stage finds them itself: there each copy of a prefab has its own.</remarks>
public static class PointedItems
{
    /// <summary>What a box of the kind <see cref="ScriptKinds.Item" /> points at, or null when that is in nothing that is open.</summary>
    public static LevelItem? Of(LevelWorkspace workspace, ScriptBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        if (box.Kind != ScriptKinds.Item)
        {
            return null;
        }

        var name = NameIn(box);
        if (StableId.TryParse(TextIn(box, "id"), out var id) && !id.IsNone)
        {
            foreach (var document in Around(workspace))
            {
                if (document.Registry.TryGetEntity(id, out var entity) && document.Registry.Has<ObjectName>(entity))
                {
                    return new LevelItem(document, entity);
                }
            }
        }

        return name.Length == 0 ? null : Around(workspace).SelectMany(document => document.FindByName(name).Select(entity => new LevelItem(document, entity))).FirstOrDefault();
    }

    /// <summary>What a box was called that points at something, when somebody pointed at it.</summary>
    public static string NameIn(ScriptBox box)
    {
        return TextIn(box, "name");
    }

    /// <summary>The first object that a script is on, or null.</summary>
    public static LevelItem? OwnerOf(LevelWorkspace workspace, string path)
    {
        foreach (var document in Around(workspace))
        {
            foreach (var entity in document.Objects())
            {
                if (document.Registry.TryGet<ObjectScripts>(entity, out var scripts) && scripts.Items.Any(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase)))
                {
                    return new LevelItem(document, entity);
                }
            }
        }

        return null;
    }

    /// <summary>The inputs of a box that points at an object of a level or prefab.</summary>
    public static PropertyMap InputsFor(LevelDocument document, Entity entity)
    {
        ArgumentNullException.ThrowIfNull(document);
        return PropertyMap.Empty.WithText("id", document.IdOf(entity).ToString()).WithText("name", document.NameOf(entity));
    }

    private static string TextIn(ScriptBox box, string input)
    {
        return box.Set[input] is { } json && ScriptTypes.Read(ScriptTypes.Text, json) is string text ? text : "";
    }

    // The one that is shown comes first, then the others that are open, and last what is inside of the copies in them.
    private static IEnumerable<LevelDocument> Around(LevelWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        var seen = new HashSet<LevelDocument>(ReferenceEqualityComparer.Instance);
        var next = new Queue<LevelDocument>((workspace.Current is { } current ? workspace.Documents.Prepend(current) : workspace.Documents).ToList());
        while (next.TryDequeue(out var document))
        {
            if (!seen.Add(document))
            {
                continue;
            }

            yield return document;
            foreach (var entity in document.Objects().Where(document.Registry.Has<PrefabLink>))
            {
                if (document.ContentOf(entity)?.Source is { } inside)
                {
                    next.Enqueue(inside);
                }
            }
        }
    }
}
