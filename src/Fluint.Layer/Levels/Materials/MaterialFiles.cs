//
// MaterialFiles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Layer.Levels.Materials;

/// <summary>Where the materials of a project are, and which name leads to which file.</summary>
/// <remarks>
///     Faces hold a name, not a path: <c>wood</c> is <c>materials/wood.material</c>, and <c>roof/tiles</c> is
///     <c>materials/roof/tiles.material</c>. So levels from before there were such files stay as they are. A name without a file
///     is fine and looks as it always did; the same goes for a name that cannot be the name of a file.
///     <para>
///         A script in the same folder is a material as well: <c>materials/rust.script</c> is <c>rust</c>. When there is also a
///         <c>materials/rust.material</c>, both are the same material: the script says what it looks like, the other file has the
///         settings of the script and the other parts.
///     </para>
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

    /// <summary>The script that is this material by itself. There need not be one.</summary>
    public static string ScriptFor(string name)
    {
        return $"{Folder}/{name}{ScriptFiles.Extension}";
    }

    /// <summary>The name that faces use for a file, or null when it is neither a file of a material nor a script, or not in the folder for them.</summary>
    public static string? NameOf(string path)
    {
        var ending = IsMaterial(path) ? Extension : path.EndsWith(ScriptFiles.Extension, StringComparison.Ordinal) ? ScriptFiles.Extension : null;
        return ending != null && path.StartsWith(Folder + "/", StringComparison.Ordinal) && path.Length > Folder.Length + 1 + ending.Length
            ? path[(Folder.Length + 1)..^ending.Length]
            : null;
    }

    /// <summary>Whether it is a file with values, and not a script.</summary>
    public static bool IsMaterial(string path)
    {
        return path.EndsWith(Extension, StringComparison.Ordinal);
    }

    /// <summary>The files of all materials, sorted by path. One material can have two: see above.</summary>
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
