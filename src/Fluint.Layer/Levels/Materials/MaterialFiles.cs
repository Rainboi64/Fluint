//
// MaterialFiles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Layer.Levels.Materials;

/// <summary>Where the materials of a project are, and which name leads to which file.</summary>
/// <remarks>
///     Faces hold a name, not a path: <c>wood</c> is <c>materials/wood.material</c>, and <c>roof/tiles</c> is
///     <c>materials/roof/tiles.material</c>. So levels from before there were such files stay as they are. A name without a file
///     is fine and looks as it always did; the same goes for a name that cannot be the name of a file.
/// </remarks>
public static class MaterialFiles
{
    public const string Folder = "materials";

    public const string Extension = ".material";

    /// <summary>The file for the name on a face. There need not be one.</summary>
    public static string PathFor(string name)
    {
        return $"{Folder}/{name}{Extension}";
    }

    /// <summary>The name that faces use for a file, or null when it is not a file of a material, or not in the folder for them.</summary>
    public static string? NameOf(string path)
    {
        return IsMaterial(path) && path.StartsWith(Folder + "/", StringComparison.Ordinal) && path.Length > Folder.Length + 1 + Extension.Length
            ? path[(Folder.Length + 1)..^Extension.Length]
            : null;
    }

    public static bool IsMaterial(string path)
    {
        return path.EndsWith(Extension, StringComparison.Ordinal);
    }

    /// <summary>The files of all materials, sorted by path.</summary>
    public static IEnumerable<FileEntry> In(IVirtualFileSystem project, string folder = Folder)
    {
        return project.List(folder).SelectMany(entry => entry.IsFolder ? In(project, entry.Path) : NameOf(entry.Path) != null ? [entry] : Enumerable.Empty<FileEntry>());
    }

    /// <summary>The names on the faces of a level, also inside the copies of prefabs.</summary>
    public static IReadOnlySet<string> NamesIn(LevelDocument document)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var source in document.Prefabs.Contents.Values.Select(content => content.Source).OfType<LevelDocument>().Prepend(document))
        {
            foreach (var row in source.Registry.View<SolidShape>())
            {
                foreach (var face in row.Item1.Solid.Faces)
                {
                    names.Add(face.Material);
                }
            }
        }

        foreach (var source in document.Prefabs.Contents.Values.Select(content => content.Source).OfType<LevelDocument>().Prepend(document))
        {
            foreach (var row in source.Registry.View<Grown>())
            {
                names.UnionWith(source.Growths.Of(source.IdOf(row.Entity)).Pieces.Where(piece => piece.Prefab.Length == 0).Select(piece => piece.Material));
            }

            foreach (var row in source.Registry.View<PieceMaterial>())
            {
                names.Add(row.Item1.Material);
            }
        }

        return names;
    }
}
