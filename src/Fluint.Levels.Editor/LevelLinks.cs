//
// LevelLinks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Levels.Editor;

/// <summary>Looks into every level and prefab of the project.</summary>
/// <param name="workspace">The open levels.</param>
/// <param name="project">The files of the others.</param>
/// <param name="documents">Reads levels in the form of older versions.</param>
public sealed class LevelLinks(LevelWorkspace workspace, IVirtualFileSystem? project = null, ILevelDocuments? documents = null) : ILevelLinks
{
    public IReadOnlyList<LevelUser> UsersOf(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path.StartsWith('.'))
        {
            return []; // What is in the trash is missed by nobody any more.
        }

        var isFolder = project?.Find(path) is { IsFolder: true };
        var materials = isFolder ? MaterialFiles.In(project!, path).Select(file => MaterialFiles.NameOf(file.Path)!).ToHashSet()
            : MaterialFiles.NameOf(path) is { } name ? [name] : [];
        if (!isFolder && !LevelFiles.IsPrefab(path) && !ScriptFiles.IsScript(path) && !OldFlowFiles.IsFlow(path) && materials.Count == 0)
        {
            return [];
        }

        var users = workspace.Documents.Where(document => Uses(document, path, isFolder, materials)).Select(document => new LevelUser(document.Path, document)).ToList();
        foreach (var file in Files())
        {
            if (users.All(user => user.Path != file) && IsUsedIn(file, path, isFolder, materials))
            {
                users.Add(new LevelUser(file, workspace.Documents.Find(document => document.Path == file)));
            }
        }

        return users;
    }

    private IEnumerable<string> Files()
    {
        // Levels from older versions have materials, but no prefabs yet.
        return project == null ? [] : LevelFiles.Everywhere(project).Concat(LevelFiles.In(project).Where(file => LevelFiles.IsOld(file.Path))).Select(file => file.Path);
    }

    private bool IsUsedIn(string file, string path, bool isFolder, HashSet<string> materials)
    {
        var bytes = project!.Read(file);
        try
        {
            var document = !LevelFiles.IsOld(file) ? LevelReader.Read(file, bytes) : documents?.Open(file);
            return document != null && Uses(document, path, isFolder, materials);
        }
        catch (LevelEditException)
        {
            var text = Encoding.UTF8.GetString(bytes);
            return text.Contains(path, StringComparison.Ordinal) || materials.Any(material => text.Contains($"\"{material}\"", StringComparison.Ordinal));
        }
    }

    private static bool Uses(LevelDocument document, string path, bool isFolder, HashSet<string> materials)
    {
        foreach (var row in document.Registry.View<PrefabLink>())
        {
            if (row.Item1.Path is { } link && (link == path || (isFolder && link.StartsWith(path + "/", StringComparison.Ordinal))))
            {
                return true;
            }
        }

        foreach (var row in document.Registry.View<Grown>())
        {
            if (row.Item1.Script == path || (isFolder && row.Item1.Script.StartsWith(path + "/", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        foreach (var row in document.Registry.View<ObjectScripts>())
        {
            if (row.Item1.Items.Any(script => script.Path == path || (isFolder && script.Path.StartsWith(path + "/", StringComparison.Ordinal))))
            {
                return true;
            }
        }

        if (materials.Count > 0)
        {
            foreach (var row in document.Registry.View<PieceMaterial>())
            {
                if (materials.Contains(row.Item1.Material))
                {
                    return true;
                }
            }

            foreach (var row in document.Registry.View<SolidShape>())
            {
                if (row.Item1.Solid.Faces.Any(face => materials.Contains(face.Material)))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
