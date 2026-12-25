//
// LevelPrefabs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>
///     The prefabs that a level uses, as they were last read. Kept with the document and not in a module, so that a module can
///     be replaced; written by <see cref="IPrefabs" /> only.
/// </summary>
public sealed class LevelPrefabs
{
    /// <summary>A copy may be this many times smaller or larger than its prefab. Beyond that the numbers say nothing any more.</summary>
    public const float SmallestFactor = 1e-3f, LargestFactor = 1e3f;

    // Somebody who shares a level can send a new impossible size with every change.
    private const int MostPlaceholders = 1000;

    private readonly Dictionary<(string, string), PrefabContent> _placeholders = [];

    /// <summary>By path: the prefabs that are used, and those used inside of them.</summary>
    public IReadOnlyDictionary<string, PrefabContent> Contents
    {
        get;
        private set;
    } = new Dictionary<string, PrefabContent>();

    /// <summary>Copies that are not shown because the level would have too many objects, with the reason.</summary>
    public IReadOnlyDictionary<StableId, string> Excess
    {
        get;
        private set;
    } = new Dictionary<StableId, string>();

    /// <summary>Goes up when what copies look like may have changed.</summary>
    public long Version
    {
        get;
        private set;
    }

    /// <summary>The revision of the project's files when they were last looked at.</summary>
    public long SeenProject
    {
        get;
        set;
    } = -1;

    /// <summary>The revision of the document when its copies were last looked at.</summary>
    public long SeenDocument
    {
        get;
        set;
    } = -1;

    public void Replace(IReadOnlyDictionary<string, PrefabContent> contents, IReadOnlyDictionary<StableId, string> excess)
    {
        (Contents, Excess) = (contents, excess);
        Version++;
        _placeholders.Clear();
    }

    internal void TakeOver(LevelPrefabs other, long seenDocument)
    {
        Replace(other.Contents, other.Excess);
        (SeenProject, SeenDocument) = (other.SeenProject, seenDocument);
    }

    /// <summary>What to tell somebody who wants to change a part of a copy.</summary>
    /// <param name="document">The level.</param>
    /// <param name="copy">The copy.</param>
    /// <param name="part">What they named, or null when it was the copy itself.</param>
    public static LevelEditException RefuseInside(LevelDocument document, Entity copy, string? part = null)
    {
        var name = document.NameOf(copy);
        if (document.Registry.TryGet<Grown>(copy, out var grown))
        {
            return new LevelEditException("inside_living", part != null
                    ? $"\"{part}\" is a piece of {name}, which has grown from \"{grown.Script}\". It cannot be used by itself."
                    : $"{name} has grown from \"{grown.Script}\", so its pieces are no objects that this could work on.",
                $"Use change_piece to change one piece and set_growth to grow {name} differently. make_plain turns it into normal objects.");
        }

        if (document.Registry.Has<Repeat>(copy))
        {
            return new LevelEditException("inside_repeat", part != null
                    ? $"\"{part}\" is one of the others in the repeat {name}. It is no object of its own and follows the first."
                    : $"{name} is a repeat. Only the first in it can be changed.",
                $"Change what is in {name}, and all others follow. set_repeat changes how many there are and where. make_plain turns it into normal objects.");
        }

        if (document.Registry.Has<ByHand>(copy))
        {
            return new LevelEditException("inside_living", $"{name} is a piece of a living object, so this cannot be done with it.",
                "Use change_piece to change it, or make_plain to turn the whole into normal objects.");
        }

        var path = document.Registry.TryGet<PrefabLink>(copy, out var link) ? link.Path : "";
        return new LevelEditException("inside_copy", part != null
                ? $"\"{part}\" is inside {name}, which is a copy of \"{path}\". It cannot be used by itself."
                : $"{name} is a copy of \"{path}\". What is inside it cannot be changed here.",
            $"Open \"{path}\" to change all copies of it, or use detach_copy to turn {name} into normal objects.");
    }

    public static bool IsUsable(Vector3 factor)
    {
        return new[] { factor.X, factor.Y, factor.Z }.All(number => Math.Abs(number) is >= SmallestFactor and <= LargestFactor);
    }

    internal PrefabContent ContentOf(StableId copy, PrefabLink link)
    {
        if (Excess.TryGetValue(copy, out var reason))
        {
            return PlaceholderFor(link, reason);
        }

        if (!Contents.TryGetValue(link.Path ?? "", out var content))
        {
            return PlaceholderFor(link, $"\"{link.Path}\" has not been read.");
        }

        // Only a file from outside can say something like this.
        return content.Problem != null || IsUsable(link.Factor)
            ? content.InSize(link.Factor)
            : PlaceholderFor(link, FormattableString.Invariant(
                $"A copy of \"{link.Path}\" has the size [{link.Factor.X}, {link.Factor.Y}, {link.Factor.Z}], which cannot be shown."));
    }

    /// <summary>The colour that a prefab gives a material. With several, the first by path decides, so it is always the same.</summary>
    public MaterialColor? ColorSetFor(string material)
    {
        return Contents.Count == 0 ? null
            : Contents.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value.Source?.OwnColorOf(material))
                .FirstOrDefault(color => color != null);
    }

    // Always the same object, so that views see that nothing changed.
    private PrefabContent PlaceholderFor(PrefabLink link, string problem)
    {
        var key = (link.Path ?? "", problem);
        if (!_placeholders.TryGetValue(key, out var content))
        {
            if (_placeholders.Count >= MostPlaceholders)
            {
                _placeholders.Clear();
            }

            _placeholders.Add(key, content = new PrefabContent(link.Path ?? "", "", [], problem));
        }

        return content;
    }
}
